using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DroidDeck.Lib;

namespace DroidDeck.Actions.Providers
{
    /// <summary>
    /// Acao "monitor": brilho por monitor (preset ou ajuste +/-) e troca de entrada de video
    /// (HDMI, DisplayPort, USB-C, DVI, VGA) via DDC/CI (dxva2.dll). Nao executa codigo arbitrario.
    /// </summary>
    public class MonitorProvider : IActionProvider
    {
        public const string TypeName = "monitor";

        public string Type => TypeName;

        public ActionSchema Describe() => new()
        {
            Type = TypeName,
            Title = "Monitor (DDC/CI)",
            Icon = "monitor",
            Category = "Sistema",
            Description = "Controla o brilho e a entrada de vídeo (HDMI, DisplayPort, USB-C) dos monitores pelo DDC/CI.",
            Fields =
            {
                ActionField.Select("operation", "O que fazer",
                    ("setBrightness", "Definir brilho"),
                    ("adjustBrightness", "Ajustar brilho (+ / -)"),
                    ("setInput", "Trocar entrada de vídeo")),
                new ActionField
                {
                    Key = "monitor",
                    Label = "Monitor",
                    Kind = FieldKind.Select,
                    Default = "all",
                    OptionsSource = "/api/actions/monitor/list",
                    Help = "Monitor externo precisa do DDC/CI ativado no menu OSD.",
                },
                ActionField.Number("brightness", "Brilho", 70, 0, 100, "%")
                    .When("operation", "setBrightness"),
                ActionField.Number("delta", "Variação", 10, -50, 50, "%")
                    .When("operation", "adjustBrightness"),
                ActionField.Select("input", "Entrada de vídeo",
                    ("hdmi1", "HDMI 1"),
                    ("hdmi2", "HDMI 2"),
                    ("dp1", "DisplayPort 1"),
                    ("dp2", "DisplayPort 2"),
                    ("usbc", "USB-C"),
                    ("dvi1", "DVI"),
                    ("vga1", "VGA"),
                    ("custom", "Código VCP personalizado"))
                    .When("operation", "setInput"),
                ActionField.Text("customCode", "Código VCP (hex ou decimal)", "0x11",
                    "Consulte o manual do monitor para o código VCP 0x60 da entrada desejada.")
                    .When("operation", "setInput")
                    .When("input", "custom"),
            },
        };

        public static List<FieldOption> ListOptions()
        {
            var list = new List<FieldOption> { new("all", L.T("Todos os monitores")) };
            foreach (var m in MonitorBrightness.List())
                list.Add(new FieldOption(m.Index.ToString(), m.Name));
            return list;
        }

        public Task ExecuteAsync(ActionContext c)
        {
            var idx = MonitorBrightness.ParseMonitorIndex(c.Get("monitor"));
            switch (c.Operation("setbrightness"))
            {
                case "setbrightness":
                    if (!MonitorBrightness.Set(c.Int("brightness", 70), idx))
                        throw new LocalizedException("Nenhum monitor aceitou o brilho (ative o DDC/CI no menu do monitor).");
                    break;
                case "adjustbrightness":
                    if (MonitorBrightness.Adjust(c.Int("delta", 10), idx) == null)
                        throw new LocalizedException("Nenhum monitor aceitou o brilho (ative o DDC/CI no menu do monitor).");
                    break;
                case "setinput":
                    var raw = c.Get("input", "hdmi1");
                    var codeStr = raw.Equals("custom", System.StringComparison.OrdinalIgnoreCase)
                        ? c.Get("customCode")
                        : raw;
                    if (!MonitorBrightness.TryParseInputCode(codeStr, out var code))
                        throw new LocalizedException("Código de entrada de vídeo inválido.");
                    if (!MonitorBrightness.SetInputSource(code, idx))
                        throw new LocalizedException("Nenhum monitor aceitou a troca de entrada (ative o DDC/CI no menu do monitor).");
                    break;
                default:
                    throw new LocalizedException("Operação de monitor desconhecida.");
            }
            return Task.CompletedTask;
        }
    }
}
