using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Auth;
using DroidDeck.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Câmera do celular como webcam: o celular publica quadros JPEG (POST frame,
    /// com a chave de pareamento) e quem consome lê o stream MJPEG — no OBS, como
    /// fonte de navegador apontada para /api/webcam/page. Leitura só local (ou com
    /// ?access_token=), porque a fonte de navegador não manda header nenhum.
    /// </summary>
    [Route("api/webcam")]
    [ApiController]
    public class WebcamStreamController : ControllerBase
    {
        private const int MaxFrameBytes = 2 * 1024 * 1024;

        private readonly WebcamStreamService _stream;

        public WebcamStreamController(WebcamStreamService stream) => _stream = stream;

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

        private bool AllowedToWatch()
        {
            if (ActionPolicy.IsLocal(HttpContext.Connection) &&
                ActionPolicy.IsLoopbackHost(HttpContext.Request.Host))
                return true;
            var token = HttpContext.Request.Query["access_token"].ToString();
            return token.Length > 0 && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(ApiKeyProvider.GetKey()));
        }

        private IActionResult Denied() => StatusCode(403, new { error = "Só com a chave de pareamento." });

        [HttpGet("latest.jpg")]
        [AllowAnonymous]
        public IActionResult Latest()
        {
            if (!AllowedToWatch()) return Denied();
            var (frame, _, at) = _stream.Latest;
            if (frame == null) return NotFound();
            Response.Headers["Last-Modified"] = at.ToString("R");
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
                while (!ct.IsCancellationRequested)
                {
                    if (_stream.TryGetSince(version, out var frame, out version))
                    {
                        var head = Encoding.ASCII.GetBytes(
                            $"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {frame.Length}\r\n\r\n");
                        await Response.Body.WriteAsync(head, ct);
                        await Response.Body.WriteAsync(frame, ct);
                        await Response.Body.WriteAsync(new byte[] { 13, 10 }, ct);
                        await Response.Body.FlushAsync(ct);
                    }
                    else
                    {
                        await Task.Delay(80, ct);
                    }
                }
            }
            catch (OperationCanceledException) { /* o consumidor fechou */ }
        }

        /// <summary>Página pronta para a fonte de navegador do OBS (e o navegador, direto).</summary>
        [HttpGet("page")]
        [AllowAnonymous]
        public IActionResult Page()
        {
            if (!AllowedToWatch()) return Denied();
            const string html = "<!doctype html><meta charset=\"utf-8\">" +
                "<style>html,body{margin:0;height:100%;background:#000}" +
                "img{width:100%;height:100%;object-fit:contain}</style>" +
                "<img src=\"/api/webcam/stream.mjpg\" alt=\"\">";
            return Content(html, "text/html");
        }
    }
}
