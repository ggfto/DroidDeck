using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Chave dos gateways do botão "Uso de IA" (LiteLLM/FreeLLMAPI). A chave fica cifrada só
    /// neste PC (ver <see cref="AiUsageService.SaveGatewayKey"/>) e nenhuma rota devolve o
    /// valor de volta: o GET só diz se há chave salva. Cadastrar e apagar, só pelo
    /// configurador do próprio PC.
    /// </summary>
    [ApiController]
    [Route("api/ai-usage")]
    public class AiUsageController : ControllerBase
    {
        private readonly AiUsageService _ai;

        public AiUsageController(AiUsageService ai) => _ai = ai;

        public class KeyRequest
        {
            public string Provider { get; set; } = "";
            public string? Key { get; set; }
        }

        [HttpGet("key")]
        public IActionResult KeyStatus(string provider)
        {
            if (!IsLocalRequest) return OnlyOnPc();
            return Ok(new { configured = _ai.HasGatewayKey(provider) });
        }

        [HttpPost("key")]
        public IActionResult SaveKey([FromBody] KeyRequest request)
        {
            if (!IsLocalRequest) return OnlyOnPc();
            if (request.Provider is not (AiUsageService.LiteLlm or AiUsageService.FreeLlmApi))
                return BadRequest(new { error = L.T("Ferramenta não suportada.") });
            _ai.SaveGatewayKey(request.Provider, request.Key);
            return Ok(new { configured = _ai.HasGatewayKey(request.Provider) });
        }

        private bool IsLocalRequest => ActionPolicy.IsLocal(HttpContext.Connection);

        private IActionResult OnlyOnPc() =>
            StatusCode(403, new { error = L.T("A chave do gateway só pode ser cadastrada no configurador do PC (http://localhost:4787).") });
    }
}
