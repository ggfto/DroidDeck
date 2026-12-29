using System;
using System.Linq;
using System.Threading.Tasks;
using DroidDeck.Lib;
using DroidDeck.Models;
using DroidDeck.Services;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Controle remoto de entrada via HTTP (autenticado pela API key — funciona com chaves
    /// individuais por dispositivo). Permite que Home Assistant, Streamer.bot ou scripts externos
    /// disparem botoes salvos por coordenada/rotulo ou atualizem variaveis $(nome).
    /// </summary>
    [Route("api/remote")]
    [ApiController]
    public class RemoteControlController : ControllerBase
    {
        public sealed record VariableUpdateRequest(string? Op, string? Value, double? Step);

        private readonly StreamDeckConfigService _config;
        private readonly ActionExecutorService _executor;
        private readonly ButtonToggleService _toggles;
        private readonly ButtonStepService _steps;
        private readonly VariableService _variables;

        public RemoteControlController(
            StreamDeckConfigService config,
            ActionExecutorService executor,
            ButtonToggleService toggles,
            ButtonStepService steps,
            VariableService variables)
        {
            _config = config;
            _executor = executor;
            _toggles = toggles;
            _steps = steps;
            _variables = variables;
        }

        /// <summary>Dispara um botao salvo pela posicao (linha/coluna) em um perfil (id ou nome).</summary>
        [HttpPost("press/{profile}/{row:int}/{col:int}")]
        public async Task<IActionResult> PressAt(string profile, int row, int col, [FromQuery] string? gesture = null)
        {
            var p = FindProfile(profile);
            if (p == null) return NotFound(new { error = L.T("Perfil não encontrado.") });
            var btn = p.Buttons?.FirstOrDefault(b => b.Row == row && b.Column == col);
            if (btn == null) return NotFound(new { error = L.T("Botão não encontrado.") });
            await ExecuteButtonAsync(btn, gesture);
            return Ok(new { ok = true, profileId = p.Id, buttonId = btn.Id });
        }

        /// <summary>Dispara um botao salvo pelo id ou pelo rotulo exato em um perfil (id ou nome).</summary>
        [HttpPost("button/{profile}/{button}")]
        public async Task<IActionResult> PressNamed(string profile, string button, [FromQuery] string? gesture = null)
        {
            var p = FindProfile(profile);
            if (p == null) return NotFound(new { error = L.T("Perfil não encontrado.") });
            var btn = p.Buttons?.FirstOrDefault(b =>
                string.Equals(b.Id, button, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(b.Label?.Trim(), button.Trim(), StringComparison.OrdinalIgnoreCase));
            if (btn == null) return NotFound(new { error = L.T("Botão não encontrado.") });
            await ExecuteButtonAsync(btn, gesture);
            return Ok(new { ok = true, profileId = p.Id, buttonId = btn.Id });
        }

        [HttpGet("variables")]
        public IActionResult ListVariables() => Ok(_variables.GetState());

        [HttpPost("variable/{name}")]
        public IActionResult UpdateVariable(string name, [FromBody] VariableUpdateRequest? body)
        {
            var op = (body?.Op ?? "set").Trim().ToLowerInvariant();
            string result = op switch
            {
                "set" => _variables.Set(name, body?.Value ?? ""),
                "increment" => _variables.Increment(name, body?.Step ?? 1),
                "decrement" => _variables.Increment(name, -(body?.Step ?? 1)),
                "toggle" => _variables.Toggle(name),
                "append" => _variables.Append(name, body?.Value ?? ""),
                "delete" => _variables.Delete(name) ? "" : "",
                _ => throw new LocalizedException("Operação de variável desconhecida."),
            };
            return Ok(new { ok = true, name = VariableService.NormalizeName(name), value = result });
        }

        private DeckProfile? FindProfile(string idOrName)
        {
            var byId = _config.GetProfile(idOrName);
            if (byId != null) return byId;
            return _config.GetProfiles().FirstOrDefault(p =>
                string.Equals(p.Name?.Trim(), idOrName.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private async Task ExecuteButtonAsync(DeckButton button, string? gesture)
        {
            var tap = string.IsNullOrEmpty(gesture) || gesture.Equals("tap", StringComparison.OrdinalIgnoreCase);
            DeckAction? action;
            if (tap && button.Steps != null && button.Steps.Count > 0)
                action = _steps.Press(button);
            else if (tap && button.Toggle)
                action = _toggles.Press(button);
            else
                action = button.ActionFor(gesture);

            if (action != null)
                await _executor.ExecuteActionAsync(action, button.Id);
        }
    }
}
