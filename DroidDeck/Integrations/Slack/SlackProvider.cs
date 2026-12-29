using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Lib;

namespace DroidDeck.Integrations
{
    /// <summary>Acao "slack": status personalizado, pausar notificacoes (Nao perturbe) e presenca.</summary>
    public class SlackProvider : IStatefulActionProvider
    {
        public const string TypeName = "slack";

        private readonly SlackIntegration _slack;

        public SlackProvider(SlackIntegration slack) => _slack = slack;

        public string Type => TypeName;
        public string StateEvent => SlackIntegration.Event;
        public object GetState() => _slack.GetState();

        public ActionSchema Describe() => new()
        {
            Type = TypeName,
            Title = "Slack",
            Icon = "chat",
            Category = "Reuniões",
            Stateful = true,
            Settings = "slack",
            StateEvent = StateEvent,
            Description = "Define status, pausa notificações (Não perturbe) e troca presença no Slack em um toque.",
            Fields =
            {
                ActionField.Select("operation", "O que fazer",
                    ("setStatus", "Definir status"),
                    ("clearStatus", "Limpar status"),
                    ("snooze", "Pausar notificações (Não perturbe)"),
                    ("endSnooze", "Reativar notificações"),
                    ("setPresence", "Definir presença")),
                ActionField.Text("statusText", "Texto do status", "Em reunião")
                    .When("operation", "setStatus"),
                ActionField.Text("statusEmoji", "Emoji do status", ":calendar:",
                    "Código do emoji no Slack, ex.: :calendar:, :headphones:, :coffee:.")
                    .When("operation", "setStatus"),
                ActionField.Number("minutes", "Duração (0 = sem expirar)", 60, 0, 1440, "min")
                    .When("operation", "setStatus", "snooze"),
                ActionField.Select("presence", "Presença",
                    ("auto", "Ativo (automático)"),
                    ("away", "Ausente"))
                    .When("operation", "setPresence"),
            },
        };

        public Task ExecuteAsync(ActionContext ctx) => ctx.Operation("setstatus") switch
        {
            "setstatus" => _slack.SetStatusAsync(
                ctx.Get("statusText"),
                ctx.Get("statusEmoji"),
                ctx.Int("minutes", 0)),
            "clearstatus" => _slack.ClearStatusAsync(),
            "snooze" => _slack.SetSnoozeAsync(ctx.Int("minutes", 60)),
            "endsnooze" => _slack.EndSnoozeAsync(),
            "setpresence" => _slack.SetPresenceAsync(ctx.Get("presence", "auto")),
            _ => throw new LocalizedException("Operação do Slack desconhecida."),
        };
    }
}
