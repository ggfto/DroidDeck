using System;
using System.Collections.Generic;
using DroidDeck.Lib.Input;
using Microsoft.AspNetCore.Mvc;

namespace DroidDeck.Controllers
{
    /// <summary>
    /// Entrada vinda do celular: movimento/clique do botão trackpad e o texto
    /// do ditado por voz, digitado no app em foco. Exige a chave de pareamento
    /// (como o resto da API); criar o botão continua sendo coisa do configurador
    /// do PC, porque esses tipos estão na lista de privilegiados.
    /// </summary>
    [Route("api/input")]
    [ApiController]
    public class InputController : ControllerBase
    {
        public record MoveRequest(int Dx, int Dy);
        public record ClickRequest(string? Button);
        public record TypeRequest(string? Text);

        [HttpPost("move")]
        public IActionResult Move([FromBody] MoveRequest req)
        {
            MouseInput.MoveRelative(req.Dx, req.Dy);
            return Ok();
        }

        [HttpPost("click")]
        public IActionResult Click([FromBody] ClickRequest req)
        {
            MouseInput.Click(string.Equals(req.Button, "right", StringComparison.OrdinalIgnoreCase));
            return Ok();
        }

        [HttpPost("type")]
        public IActionResult Type([FromBody] TypeRequest req)
        {
            var text = req.Text ?? "";
            if (text.Length > 5000) return BadRequest(new { error = "Texto grande demais." });
            if (text.Length == 0) return Ok();
            var strokes = new List<KeyStroke>(text.Length);
            foreach (var c in text)
            {
                strokes.Add(c switch
                {
                    '\n' => KeyStroke.ForKey(KeyModifiers.None, 0x0D),
                    '\t' => KeyStroke.ForKey(KeyModifiers.None, 0x09),
                    _ => KeyStroke.ForChar(KeyModifiers.None, c),
                });
            }
            KeyboardInput.Send(strokes);
            return Ok();
        }
    }
}
