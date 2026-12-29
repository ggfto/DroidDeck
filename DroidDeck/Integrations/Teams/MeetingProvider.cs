using System;
using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Lib;
using DroidDeck.Services;

namespace DroidDeck.Integrations
{
    /// <summary>
    /// Acao "meeting": controle de reunioes para Microsoft Teams (API nativa com estado ao vivo),
    /// Zoom e Google Meet (atalhos nativos na janela do app).
    /// </summary>
    public class MeetingProvider : IStatefulActionProvider
    {
        public const string TypeName = "meeting";

        private readonly TeamsIntegration _teams;
        private readonly IAppActivator _activator;

        public MeetingProvider(TeamsIntegration teams, IAppActivator activator)
        {
            _teams = teams;
            _activator = activator;
        }

        public string Type => TypeName;
        public string StateEvent => TeamsIntegration.Event;
        public object GetState() => _teams.GetState();

        public ActionSchema Describe() => new()
        {
            Type = TypeName,
            Title = "Reuniões (Teams / Zoom / Meet)",
            Icon = "videocam",
            Category = "Reuniões",
            Stateful = true,
            Settings = "teams",
            StateEvent = StateEvent,
            Description = "Microfone, câmera, levantar a mão e sair no Microsoft Teams (com estado ao vivo), Zoom ou Google Meet.",
            Fields =
            {
                ActionField.Select("app", "Aplicativo",
                    ("teams", "Microsoft Teams (com estado)"),
                    ("zoom", "Zoom"),
                    ("meet", "Google Meet")),
                ActionField.Select("operation", "O que fazer",
                    ("toggle_mute", "Microfone (mutar / desmutar)"),
                    ("toggle_video", "Câmera (ligar / desligar)"),
                    ("toggle_hand", "Levantar / abaixar a mão"),
                    ("toggle_blur", "Desfocar fundo (Teams)"),
                    ("leave", "Sair da chamada"),
                    ("react", "Reação (Teams)")),
                ActionField.Select("reaction", "Reação",
                    ("like", "Curtir"),
                    ("love", "Coração"),
                    ("applause", "Aplausos"),
                    ("laugh", "Risada"),
                    ("wow", "Surpresa"))
                    .When("operation", "react"),
            },
        };

        public async Task ExecuteAsync(ActionContext ctx)
        {
            var app = ctx.Get("app", "teams").Trim().ToLowerInvariant();
            var op = ctx.Operation("toggle_mute").Trim().ToLowerInvariant();

            if (app == "teams")
            {
                var action = op switch
                {
                    "toggle_mute" => "toggle-mute",
                    "toggle_video" => "toggle-video",
                    "toggle_hand" => "toggle-hand",
                    "toggle_blur" => "toggle-background-blur",
                    "leave" => "leave-call",
                    "react" => "react",
                    _ => throw new LocalizedException("Operação de reunião desconhecida."),
                };
                var reaction = op == "react" ? ctx.Get("reaction", "like") : null;
                await _teams.SendCommandAsync(action, reaction);
                return;
            }

            if (app == "zoom")
            {
                var keys = ZoomShortcutFor(op);
                _activator.ActivateWindow("Zoom");
                await Task.Delay(80);
                _activator.SendKeys(keys);
                return;
            }

            if (app == "meet")
            {
                var keys = MeetShortcutFor(op);
                _activator.ActivateWindow("Meet");
                await Task.Delay(80);
                _activator.SendKeys(keys);
                return;
            }

            throw new LocalizedException("Aplicativo de reunião desconhecido.");
        }

        public static string ZoomShortcutFor(string op) => op switch
        {
            "toggle_mute" => "%a",
            "toggle_video" => "%v",
            "toggle_hand" => "%y",
            "leave" => "%q",
            _ => throw new LocalizedException("Esta ação só está disponível no Microsoft Teams."),
        };

        public static string MeetShortcutFor(string op) => op switch
        {
            "toggle_mute" => "^d",
            "toggle_video" => "^e",
            "toggle_hand" => "^%h",
            "leave" => "^w",
            _ => throw new LocalizedException("Esta ação só está disponível no Microsoft Teams."),
        };
    }
}
