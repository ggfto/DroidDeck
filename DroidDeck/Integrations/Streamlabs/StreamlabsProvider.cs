using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Lib;

namespace DroidDeck.Integrations
{
    /// <summary>
    /// Acao "streamlabs": cenas, transmissao, gravacao, replay buffer, mudo de audio e visibilidade de fontes.
    /// </summary>
    public class StreamlabsProvider : IStatefulActionProvider
    {
        public const string TypeName = "streamlabs";

        private readonly StreamlabsIntegration _slobs;

        public StreamlabsProvider(StreamlabsIntegration slobs) => _slobs = slobs;

        public string Type => TypeName;
        public string StateEvent => StreamlabsIntegration.Event;
        public object GetState() => _slobs.GetState();

        public ActionSchema Describe() => new()
        {
            Type = TypeName,
            Title = "Streamlabs Desktop",
            Icon = "videocam",
            Category = "Streamlabs Desktop",
            Stateful = true,
            Settings = "streamlabs",
            StateEvent = StateEvent,
            Description = "Cenas, transmissão, gravação, replay buffer e fontes de áudio do Streamlabs Desktop com estado ao vivo.",
            Fields =
            {
                ActionField.Select("operation", "O que fazer",
                    ("scene", "Trocar de cena"),
                    ("toggle_stream", "Transmitir (alternar)"),
                    ("toggle_record", "Gravar (alternar)"),
                    ("toggle_replay", "Replay buffer (alternar)"),
                    ("save_replay", "Salvar replay"),
                    ("toggle_mute", "Mutar fonte de áudio (alternar)"),
                    ("toggle_source", "Mostrar / ocultar fonte na cena ativa")),
                ActionField.Dynamic("scene", "Cena", "/api/integrations/streamlabs/options/scenes",
                    "Nome da cena no Streamlabs Desktop.", allowCustom: true)
                    .When("operation", "scene"),
                ActionField.Dynamic("source", "Fonte", "/api/integrations/streamlabs/options/sources",
                    "Nome da fonte de áudio ou item da cena.", allowCustom: true)
                    .When("operation", "toggle_mute", "toggle_source"),
            },
        };

        public Task ExecuteAsync(ActionContext ctx) => ctx.Operation("scene") switch
        {
            "scene" => _slobs.SwitchSceneAsync(RequireParam(ctx, "scene", "Escolha uma cena do Streamlabs Desktop.")),
            "toggle_stream" => _slobs.ToggleStreamAsync(),
            "toggle_record" => _slobs.ToggleRecordAsync(),
            "toggle_replay" => _slobs.ToggleReplayBufferAsync(),
            "save_replay" => _slobs.SaveReplayAsync(),
            "toggle_mute" => _slobs.ToggleMuteSourceAsync(RequireParam(ctx, "source", "Escolha uma fonte do Streamlabs Desktop.")),
            "toggle_source" => _slobs.ToggleSceneItemVisibilityAsync(RequireParam(ctx, "source", "Escolha uma fonte do Streamlabs Desktop.")),
            _ => throw new LocalizedException("Operação do Streamlabs desconhecida."),
        };

        private static string RequireParam(ActionContext ctx, string key, string message)
        {
            var value = ctx.Get(key).Trim();
            if (value.Length == 0) throw new LocalizedException(message);
            return value;
        }
    }
}
