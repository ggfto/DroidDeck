using System;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Auth;
using DroidDeck.Lib.Webcam;
using DroidDeck.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Câmera do celular como webcam: o celular publica quadros JPEG via WebSocket binário
    /// (GET /api/webcam/ws — 24-30 FPS, baixa latência, Wi-Fi e cabo USB) ou via HTTP
    /// (POST /api/webcam/frame). O PC alimenta a Shared Memory das câmeras virtuais nativas
    /// e também serve MJPEG em /api/webcam/stream.mjpg e /api/webcam/page.
    /// </summary>
    [Route("api/webcam")]
    [ApiController]
    public class WebcamStreamController : ControllerBase
    {
        private const int MaxFrameBytes = 2 * 1024 * 1024;

        private readonly WebcamStreamService _stream;
        private readonly VirtualCameraManager? _virtualCam;

        public WebcamStreamController(WebcamStreamService stream, VirtualCameraManager? virtualCam = null)
        {
            _stream = stream;
            _virtualCam = virtualCam;
        }

        [HttpPost("frame")]
        public async Task<IActionResult> Frame(CancellationToken ct)
        {
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await Request.Body.ReadAsync(buffer.AsMemory(), ct)) > 0)
            {
                if (ms.Length + read > MaxFrameBytes) return BadRequest(new { error = "Quadro grande demais." });
                ms.Write(buffer, 0, read);
            }
            if (ms.Length == 0) return BadRequest(new { error = "Quadro vazio." });
            _stream.Publish(ms.ToArray());
            return Ok();
        }

        /// <summary>
        /// WebSocket binário de baixa latência para o celular enviar frames JPEG contínuos.
        /// Formato aceito por mensagem binária:
        /// - JPEG direto (0xFF 0xD8 ...), OU
        /// - Envelope de 4 bytes: 'D', 'D', 'W', flags + bytes JPEG.
        ///   flags bits 0..1: rotação (0=0°, 1=90°, 2=180°, 3=270°); bit 4 (0x10): espelho horizontal.
        /// </summary>
        [HttpGet("ws")]
        public async Task Socket(CancellationToken ct)
        {
            if (!HttpContext.WebSockets.IsWebSocketRequest)
            {
                HttpContext.Response.StatusCode = 400;
                return;
            }

            using var ws = await HttpContext.WebSockets.AcceptWebSocketAsync();
            var buffer = new byte[65536];
            using var ms = new MemoryStream(131072);

            try
            {
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    ms.SetLength(0);
                    ValueWebSocketReceiveResult result;
                    var oversized = false;
                    do
                    {
                        result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                            return;
                        }
                        if (result.MessageType == WebSocketMessageType.Binary)
                        {
                            if (ms.Length + result.Count > MaxFrameBytes)
                                oversized = true;
                            else if (!oversized)
                                ms.Write(buffer, 0, result.Count);
                        }
                    }
                    while (!result.EndOfMessage);

                    if (oversized || result.MessageType != WebSocketMessageType.Binary || ms.Length == 0)
                        continue;

                    var raw = ms.ToArray();
                    var (jpeg, rotation, mirror) = UnwrapFrame(raw);
                    if (jpeg.Length > 0)
                        _stream.Publish(jpeg, rotation, mirror);
                }
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
            finally
            {
                _stream.MarkDisconnected();
            }
        }

        /// <summary>Decodifica envelope opcional DDW+flags; JPEG cru passa direto sem rotação.</summary>
        public static (byte[] Jpeg, int RotationDegrees, bool Mirror) UnwrapFrame(byte[] payload)
        {
            if (payload.Length > 4 && payload[0] == (byte)'D' && payload[1] == (byte)'D' && payload[2] == (byte)'W')
            {
                var flags = payload[3];
                var rotation = (flags & 0x03) * 90;
                var mirror = (flags & 0x10) != 0;
                var jpeg = new byte[payload.Length - 4];
                Buffer.BlockCopy(payload, 4, jpeg, 0, jpeg.Length);
                return (jpeg, rotation, mirror);
            }
            return (payload, 0, false);
        }

        private bool AllowedToWatch()
        {
            if (ActionPolicy.IsLocal(HttpContext.Connection) &&
                ActionPolicy.IsLoopbackHost(HttpContext.Request.Host))
                return true;
            var token = HttpContext.Request.Query["access_token"].ToString();
            if (string.IsNullOrEmpty(token)) return false;
            var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            return ApiKeyProvider.Validate(token, remoteIp, out _);
        }

        private IActionResult Denied() => StatusCode(403, new { error = "Só com a chave de pareamento." });

        [HttpGet("status")]
        [AllowAnonymous]
        public IActionResult Status()
        {
            if (!AllowedToWatch()) return Denied();
            return Ok(_stream.GetStatus());
        }

        /// <summary>Alterna ou define o filtro de privacidade (pausa a câmera exibindo a logo do DroidDeck).</summary>
        [HttpPost("privacy")]
        public IActionResult Privacy([FromQuery] bool? enabled = null)
        {
            var next = enabled.HasValue ? _stream.SetPrivacy(enabled.Value) : _stream.TogglePrivacy();
            return Ok(new { privacy = next });
        }

        [HttpGet("virtual-camera")]
        [AllowAnonymous]
        public IActionResult VirtualCameraStatus()
        {
            if (!AllowedToWatch()) return Denied();
            if (_virtualCam == null) return Ok(new { supported = false, installed = false, active = false });
            return Ok(_virtualCam.GetStatus());
        }

        /// <summary>Instala e ativa a câmera virtual "DroidDeck Camera" (somente a partir do próprio PC).</summary>
        [HttpPost("virtual-camera/install")]
        public IActionResult InstallVirtualCamera([FromQuery] string? backend = null)
        {
            if (!ActionPolicy.IsLocal(HttpContext.Connection) || !ActionPolicy.IsLoopbackHost(HttpContext.Request.Host))
                return StatusCode(403, new { error = "Só no próprio PC." });
            if (_virtualCam == null) return StatusCode(501);
            var (ok, error) = _virtualCam.Install(backend);
            return ok ? Ok(_virtualCam.GetStatus()) : BadRequest(new { error, status = _virtualCam.GetStatus() });
        }

        /// <summary>Remove o registro da câmera virtual (somente a partir do próprio PC).</summary>
        [HttpPost("virtual-camera/uninstall")]
        public IActionResult UninstallVirtualCamera()
        {
            if (!ActionPolicy.IsLocal(HttpContext.Connection) || !ActionPolicy.IsLoopbackHost(HttpContext.Request.Host))
                return StatusCode(403, new { error = "Só no próprio PC." });
            if (_virtualCam == null) return StatusCode(501);
            var ok = _virtualCam.Uninstall();
            return ok ? Ok(_virtualCam.GetStatus()) : BadRequest(new { status = _virtualCam.GetStatus() });
        }

        [HttpGet("latest.jpg")]
        [AllowAnonymous]
        public IActionResult Latest()
        {
            if (!AllowedToWatch()) return Denied();
            var (frame, _, at) = _stream.Latest;
            if (frame == null)
            {
                var standby = _stream.GetStandbyJpeg();
                if (standby == null) return NotFound();
                return File(standby, "image/jpeg");
            }
            if (at != default) Response.Headers["Last-Modified"] = at.ToString("R");
            return File(frame, "image/jpeg");
        }

        [HttpGet("stream.mjpg")]
        [AllowAnonymous]
        public async Task Stream(CancellationToken ct)
        {
            if (!AllowedToWatch()) { Response.StatusCode = 403; return; }
            Response.ContentType = "multipart/x-mixed-replace; boundary=frame";
            Response.Headers["Cache-Control"] = "no-cache";
            var version = 0L;
            try
            {
                // Sem quadro ainda: entrega o standby imediatamente (mesmo visual da câmera virtual).
                if (_stream.Latest.Frame == null)
                {
                    var standby = _stream.GetStandbyJpeg();
                    if (standby != null)
                        await WriteMjpegFrameAsync(standby, ct);
                }

                while (!ct.IsCancellationRequested)
                {
                    var (frame, nextVersion) = await _stream.WaitNextFrameAsync(version, ct);
                    version = nextVersion;
                    await WriteMjpegFrameAsync(frame, ct);
                }
            }
            catch (OperationCanceledException) { /* o consumidor fechou */ }
        }

        private async Task WriteMjpegFrameAsync(byte[] frame, CancellationToken ct)
        {
            var head = Encoding.ASCII.GetBytes(
                $"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {frame.Length}\r\n\r\n");
            await Response.Body.WriteAsync(head, ct);
            await Response.Body.WriteAsync(frame, ct);
            await Response.Body.WriteAsync(new byte[] { 13, 10 }, ct);
            await Response.Body.FlushAsync(ct);
        }

        /// <summary>Página pronta para a fonte de navegador do OBS (e o navegador, direto).</summary>
        [HttpGet("page")]
        [AllowAnonymous]
        public IActionResult Page()
        {
            if (!AllowedToWatch()) return Denied();
            const string html = "<!doctype html><meta charset=\"utf-8\">" +
                "<style>html,body{margin:0;height:100%;background:#141820}" +
                "img{width:100%;height:100%;object-fit:contain}</style>" +
                "<img src=\"/api/webcam/stream.mjpg\" alt=\"\">";
            return Content(html, "text/html");
        }
    }
}
