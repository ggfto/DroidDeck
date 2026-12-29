using DroidDeck.Auth;
using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Gerenciamento de dispositivos pareados (chaves individuais + revogacao) e status do HTTPS local.
    /// Listagem, criacao manual, renomeacao, revogacao e rotacao da chave mestra so funcionam a partir
    /// do proprio PC (loopback real). Apenas /api/pairing/claim aceita clientes remotos ja autenticados
    /// pela chave do QR para trocar pela propria chave individual.
    /// </summary>
    [ApiController]
    public class DevicesController : ControllerBase
    {
        public sealed record ClaimRequest(string? Name, string? Platform);
        public sealed record RenameRequest(string Name);

        private bool IsLocalPc() =>
            ActionPolicy.IsLocal(HttpContext.Connection) &&
            ActionPolicy.IsLoopbackHost(HttpContext.Request.Host);

        private IActionResult LocalOnly() => StatusCode(403, new
        {
            error = L.T("Dispositivos pareados só podem ser gerenciados no configurador do PC (http://localhost:4787)."),
        });

        /// <summary>
        /// Chamado pelo celular ou navegador logo apos ler o QR: troca a chave de pareamento por uma
        /// chave exclusiva daquele aparelho e devolve tambem porta HTTPS + fingerprint para pinning.
        /// </summary>
        [HttpPost("api/pairing/claim")]
        public IActionResult Claim([FromBody] ClaimRequest? body)
        {
            var httpsPort = PairingInfo.HttpsPort;
            var fp = httpsPort > 0 ? LocalTlsCertProvider.GetFingerprintSha256() : null;

            // Se o cliente ja usa uma chave individual, nao cria registro duplicado no PC:
            // apenas confirma a conexao e devolve porta HTTPS + fingerprint.
            var existingId = User?.FindFirst("device_id")?.Value;
            if (!string.IsNullOrEmpty(existingId))
            {
                return Ok(new
                {
                    id = existingId,
                    alreadyClaimed = true,
                    httpsPort = fp != null ? httpsPort : 0,
                    certFingerprint = fp,
                });
            }

            var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var device = PairedDeviceStore.Create(body?.Name, body?.Platform, remoteIp);
            return Ok(new
            {
                id = device.Id,
                name = device.Name,
                platform = device.Platform,
                key = device.Key,
                httpsPort = fp != null ? httpsPort : 0,
                certFingerprint = fp,
            });
        }

        [HttpGet("api/devices")]
        public IActionResult List()
        {
            if (!IsLocalPc()) return LocalOnly();
            var httpsPort = PairingInfo.HttpsPort;
            var fp = httpsPort > 0 ? LocalTlsCertProvider.GetFormattedFingerprint() : null;
            return Ok(new
            {
                devices = PairedDeviceStore.List(),
                httpsEnabled = fp != null,
                httpsPort = fp != null ? httpsPort : 0,
                certFingerprint = fp,
            });
        }

        [HttpPost("api/devices")]
        public IActionResult Create([FromBody] ClaimRequest? body)
        {
            if (!IsLocalPc()) return LocalOnly();
            var device = PairedDeviceStore.Create(body?.Name, body?.Platform ?? "manual", "127.0.0.1");
            return Ok(new
            {
                id = device.Id,
                name = device.Name,
                platform = device.Platform,
                key = device.Key,
                createdAt = device.CreatedAt,
            });
        }

        [HttpPut("api/devices/{id}")]
        public IActionResult Rename(string id, [FromBody] RenameRequest? body)
        {
            if (!IsLocalPc()) return LocalOnly();
            if (body == null || string.IsNullOrWhiteSpace(body.Name))
                return BadRequest(new { error = L.T("Informe um nome para o dispositivo.") });
            if (!PairedDeviceStore.Rename(id, body.Name))
                return NotFound(new { error = L.T("Dispositivo não encontrado.") });
            return Ok(new { ok = true });
        }

        [HttpDelete("api/devices/{id}")]
        public IActionResult Revoke(string id)
        {
            if (!IsLocalPc()) return LocalOnly();
            if (!PairedDeviceStore.Revoke(id))
                return NotFound(new { error = L.T("Dispositivo não encontrado.") });
            return Ok(new { ok = true });
        }

        /// <summary>
        /// Gera nova chave mestra: invalida QRs antigos e aparelhos legados (sem chave propria),
        /// mantendo os dispositivos ja pareados com chave individual funcionando normalmente.
        /// </summary>
        [HttpPost("api/devices/rotate-master")]
        public IActionResult RotateMaster()
        {
            if (!IsLocalPc()) return LocalOnly();
            var next = ApiKeyProvider.RotateMasterKey();
            return Ok(new { ok = true, key = next });
        }
    }
}
