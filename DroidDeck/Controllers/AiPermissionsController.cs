using System.Linq;
using System.Threading.Tasks;
using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Aprovações das ferramentas de IA (ver <see cref="AiPermissionBroker"/>): o
    /// hook/plugin rodando neste PC pede e espera ("request"), o celular responde
    /// ("{id}/respond") e qualquer cliente autorizado consulta o que está pendente.
    ///
    /// O pedido é só do próprio PC: quem chama é código local (hook do Claude Code,
    /// plugin do OpenCode) sem a chave de API — por isso o "request" é
    /// [AllowAnonymous] e se protege com o <see cref="ActionPolicy.IsLocal"/> do
    /// <see cref="PluginsController"/>. Responder e listar continuam atrás da chave
    /// global.
    /// </summary>
    [ApiController]
    [Route("api/ai-permissions")]
    public class AiPermissionsController : ControllerBase
    {
        private readonly AiPermissionBroker _broker;

        public AiPermissionsController(AiPermissionBroker broker) => _broker = broker;

        public class PermissionRequest
        {
            public string Provider { get; set; } = "";
            public string Tool { get; set; } = "";
            public string Summary { get; set; } = "";
            /// <summary>Quando true e não há cliente conectado no hub, devolve "no_client" em vez de negar.</summary>
            public bool FallbackOnNoClient { get; set; }
        }

        public class RespondRequest
        {
            /// <summary>"allow", "deny" ou "always".</summary>
            public string Decision { get; set; } = "";
        }

        /// <summary>
        /// Pede a aprovação e só responde com a decisão: o hook que chamou fica
        /// bloqueado até aqui até alguém responder ou o prazo do broker estourar.
        /// </summary>
        [HttpPost("request")]
        [AllowAnonymous]
        public async Task<IActionResult> Ask([FromBody] PermissionRequest? request)
        {
            if (!IsLocalRequest) return OnlyOnPc();
            if (request?.FallbackOnNoClient == true && !_broker.HasConnectedClients)
                return Ok(new { decision = "no_client" });
            var decision = await _broker.WaitAsync(
                request?.Provider ?? "", request?.Tool ?? "", request?.Summary ?? "");
            return Ok(new { decision });
        }

        /// <summary>
        /// Responde um pedido pelo id. Não é só-local: o celular aprova com a chave
        /// global, como qualquer outra ação do deck.
        /// </summary>
        [HttpPost("{id}/respond")]
        public IActionResult Respond(string id, [FromBody] RespondRequest? request)
        {
            return _broker.Resolve(id, request?.Decision ?? "")
                ? Ok(new { ok = true })
                : NotFound();
        }

        /// <summary>Pedidos esperando resposta agora (para a tela montar ao abrir).</summary>
        [HttpGet("pending")]
        public IActionResult Pending() => Ok(new
        {
            items = _broker.Pending.Select(p => new
            {
                id = p.Id,
                provider = p.Provider,
                tool = p.Tool,
                summary = p.Summary,
                createdAt = p.CreatedAt,
                options = p.Options?.Select(o => new { value = o.Value, label = o.Label }).ToList(),
            }).ToList(),
        });

        private bool IsLocalRequest =>
            ActionPolicy.IsLocal(HttpContext.Connection) && ActionPolicy.IsLoopbackHost(HttpContext.Request.Host);

        private ObjectResult OnlyOnPc() => StatusCode(StatusCodes.Status403Forbidden,
            new { error = L.T("As aprovações de IA só podem ser pedidas pelo próprio PC (http://localhost:4787).") });
    }
}
