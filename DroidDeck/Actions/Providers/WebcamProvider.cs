using System;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using DroidDeck.Services;
using Microsoft.AspNetCore.SignalR;

namespace DroidDeck.Actions.Providers
{
    /// <summary>
    /// Controle da câmera do celular (webcam): permite pausar/retomar o vídeo exibindo
    /// apenas a logo do DroidDeck (filtro de privacidade), tanto pelo próprio botão da
    /// câmera quanto por qualquer outro botão do deck.
    /// </summary>
    public sealed class WebcamProvider : IStatefulActionProvider, IDisposable
    {
        private readonly WebcamStreamService _stream;
        private readonly IHubContext<DeckHub> _hub;

        public WebcamProvider(WebcamStreamService stream, IHubContext<DeckHub> hub)
        {
            _stream = stream;
            _hub = hub;
            _stream.PrivacyChanged += OnPrivacyChanged;
        }

        public string Type => "webcam";
        public string StateEvent => "ReceiveWebcamState";

        public object GetState() => new
        {
            privacy = _stream.PrivacyMode,
        };

        public ActionSchema Describe() => new()
        {
            Type = Type,
            Title = "Câmera do celular",
            Icon = "videocam",
            Category = "Mídia",
            Stateful = true,
            Fields =
            {
                ActionField.Select("operation", "Ação",
                    ("togglePrivacy", "Pausar / retomar câmera (privacidade)"),
                    ("privacyOn", "Pausar câmera (mostrar logo)"),
                    ("privacyOff", "Retomar câmera")),
            },
        };

        public Task ExecuteAsync(ActionContext c)
        {
            switch (c.Operation("toggleprivacy"))
            {
                case "privacyon":
                    _stream.SetPrivacy(true);
                    break;
                case "privacyoff":
                    _stream.SetPrivacy(false);
                    break;
                default:
                    _stream.TogglePrivacy();
                    break;
            }
            return Task.CompletedTask;
        }

        private void OnPrivacyChanged(bool enabled)
        {
            _ = _hub.Clients.All.SendAsync(StateEvent, GetState());
        }

        public void Dispose()
        {
            _stream.PrivacyChanged -= OnPrivacyChanged;
        }
    }
}
