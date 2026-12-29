using System.Globalization;
using System.Threading.Tasks;
using DroidDeck.Lib;
using DroidDeck.Services;

namespace DroidDeck.Actions.Providers
{
    /// <summary>
    /// Acao "variable": cria, soma, alterna ou apaga variaveis customizadas utilizaveis em
    /// rotulos e parametros de outros botoes via $(nome).
    /// </summary>
    public class VariableProvider : IStatefulActionProvider
    {
        public const string TypeName = "variable";

        private readonly VariableService _variables;

        public VariableProvider(VariableService variables) => _variables = variables;

        public string Type => TypeName;
        public string StateEvent => VariableService.Event;
        public object GetState() => _variables.GetState();

        public ActionSchema Describe() => new()
        {
            Type = TypeName,
            Title = "Variável",
            Icon = "tune",
            Category = "Sistema",
            Stateful = true,
            StateEvent = StateEvent,
            Description = "Define, incrementa ou alterna uma variável personalizada usável em qualquer botão com $(nome).",
            Fields =
            {
                ActionField.Select("operation", "O que fazer",
                    ("set", "Definir valor"),
                    ("increment", "Somar (+)"),
                    ("decrement", "Subtrair (-)"),
                    ("toggle", "Alternar (verdadeiro / falso)"),
                    ("append", "Acrescentar texto"),
                    ("delete", "Apagar variável")),
                ActionField.Text("name", "Nome da variável", "placar",
                    "Use $(nome) no rótulo ou nos parâmetros de outros botões.", required: true),
                ActionField.Text("value", "Valor", "0")
                    .When("operation", "set", "append"),
                ActionField.Number("step", "Passo", 1, -100000, 100000)
                    .When("operation", "increment", "decrement"),
            },
        };

        public Task ExecuteAsync(ActionContext c)
        {
            var name = c.Get("name");
            switch (c.Operation("set"))
            {
                case "set":
                    _variables.Set(name, c.Get("value"));
                    break;
                case "increment":
                    _variables.Increment(name, ParseStep(c, 1));
                    break;
                case "decrement":
                    _variables.Increment(name, -ParseStep(c, 1));
                    break;
                case "toggle":
                    _variables.Toggle(name);
                    break;
                case "append":
                    _variables.Append(name, c.Get("value"));
                    break;
                case "delete":
                    _variables.Delete(name);
                    break;
                default:
                    throw new LocalizedException("Operação de variável desconhecida.");
            }
            return Task.CompletedTask;
        }

        private static double ParseStep(ActionContext c, double fallback)
        {
            var raw = c.Get("step");
            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        }
    }
}
