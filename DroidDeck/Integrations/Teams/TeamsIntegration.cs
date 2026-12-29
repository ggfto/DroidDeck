using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Integrations
{
    public sealed record TeamsMeetingState(
        bool InMeeting,
        bool Muted,
        bool CameraOn,
        bool HandRaised,
        bool RecordingOn,
        bool BackgroundBlurred,
        bool Sharing);

    /// <summary>
    /// Integracao nativa com a Third-Party App API do Microsoft Teams (WebSocket local em
    /// ws://127.0.0.1:8124). Na primeira conexao sem token, o proprio Teams exibe o aviso
    /// "Permitir" e devolve um tokenRefresh que e salvo cifrado em teams.json.
    /// </summary>
    public class TeamsIntegration : AccountIntegration
    {
        public const string Event = "ReceiveTeamsState";
        public const int DefaultPort = 8124;

        private JsonWebSocket? _socket;
        private volatile bool _connected;
        private volatile TeamsMeetingState _meeting = new(false, false, false, false, false, false, false);
        private string? _error;
        private CancellationTokenSource? _reconnect;
        private int _requestId;

        public TeamsIntegration(ILogger<TeamsIntegration> logger, IHubContext<DeckHub> hub, StreamDeckConfigService config)
            : base(logger, hub, config) { }

        public override string Name => "teams";
        public override string Title => "Microsoft Teams";
        public override string StateEvent => Event;

        private bool Enabled => Get("enabled") == "true" || !string.IsNullOrEmpty(Get("token"));
        private int Port => int.TryParse(Get("port"), out var p) && p > 0 && p <= 65535 ? p : DefaultPort;

        public TeamsMeetingState Meeting => _meeting;

        /// Disparado quando entra (true) ou sai (false) de uma reuniao no Teams.
        public event Action<bool>? MeetingChanged;

        public override IntegrationStatus GetStatus() => new()
        {
            Connected = _connected,
            Configured = Enabled,
            Account = _connected
                ? (_meeting.InMeeting ? L.T("Em reunião") : L.T("Pronto"))
                : null,
            Message = _connected ? null : _error,
            Fields = new()
            {
                ["port"] = Port.ToString(),
            },
        };

        public override object GetState() => new
        {
            connected = _connected,
            inMeeting = _meeting.InMeeting,
            muted = _meeting.Muted,
            cameraOn = _meeting.CameraOn,
            handRaised = _meeting.HandRaised,
            recordingOn = _meeting.RecordingOn,
            backgroundBlurred = _meeting.BackgroundBlurred,
            sharing = _meeting.Sharing,
        };

        public override async Task<IntegrationStatus> ConfigureAsync(Dictionary<string, string> fields)
        {
            var rawPort = (fields.GetValueOrDefault("port") ?? "").Trim();
            var port = int.TryParse(rawPort, out var p) && p > 0 && p <= 65535 ? p : DefaultPort;
            var token = (fields.GetValueOrDefault("token") ?? "").Trim();
            Set(
                ("enabled", "true"),
                ("port", port.ToString()),
                ("token", token.Length > 0 ? token : Get("token")));
            Restart();
            for (var i = 0; i < 40 && !_connected && _error == null; i++) await Task.Delay(250);
            return GetStatus();
        }

        public override Task LogoutAsync()
        {
            Clear();
            _meeting = new(false, false, false, false, false, false, false);
            Restart();
            return Task.CompletedTask;
        }

        private void Restart()
        {
            _error = null;
            _reconnect?.Cancel();
            _socket?.Abort();
        }

        /// <summary>Monta a URI do WebSocket da API local do Microsoft Teams.</summary>
        public static Uri BuildUri(int port, string? token)
        {
            var url = $"ws://127.0.0.1:{port}/?protocol-version=2.0.0&manufacturer=DroidDeck&device=PC&app=DroidDeck&app-version=1.0.0";
            if (!string.IsNullOrWhiteSpace(token))
                url += "&token=" + Uri.EscapeDataString(token.Trim());
            return new Uri(url);
        }

        /// <summary>Interpreta uma mensagem meetingUpdate/tokenRefresh enviada pelo Teams.</summary>
        public static (TeamsMeetingState? State, string? RefreshedToken) ParseMessage(JsonNode? node)
        {
            if (node is not JsonObject obj) return (null, null);
            var refreshed = obj["tokenRefresh"]?.GetValue<string>();
            if (obj["meetingUpdate"] is JsonObject upd && upd["meetingState"] is JsonObject st)
            {
                static bool Bool(JsonObject o, string k) => o[k]?.GetValue<bool>() == true;
                var state = new TeamsMeetingState(
                    InMeeting: Bool(st, "isInMeeting"),
                    Muted: Bool(st, "isMuted"),
                    CameraOn: Bool(st, "isCameraOn"),
                    HandRaised: Bool(st, "isHandRaised"),
                    RecordingOn: Bool(st, "isRecordingOn"),
                    BackgroundBlurred: Bool(st, "isBackgroundBlurred"),
                    Sharing: Bool(st, "isSharing"));
                return (state, refreshed);
            }
            return (null, refreshed);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var delay = TimeSpan.FromSeconds(5);
            while (!stoppingToken.IsCancellationRequested)
            {
                _reconnect = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                if (!Enabled)
                {
                    await Wait(TimeSpan.FromDays(1), _reconnect.Token);
                    continue;
                }
                try
                {
                    await RunAsync(_reconnect.Token);
                    delay = TimeSpan.FromSeconds(5);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    if (!_reconnect.IsCancellationRequested)
                    {
                        _error = ex is WebSocketException or TimeoutException
                            ? L.T("Não foi possível falar com o Microsoft Teams. Ative a API de terceiros em Configurações → Privacidade no Teams.")
                            : ex.Message;
                        Logger.LogInformation("Teams: {Error}", ex.Message);
                    }
                }
                if (_connected)
                {
                    var wasInMeeting = _meeting.InMeeting;
                    _connected = false;
                    _meeting = new(false, false, false, false, false, false, false);
                    if (wasInMeeting) MeetingChanged?.Invoke(false);
                    await BroadcastAsync();
                }
                if (!_reconnect.IsCancellationRequested)
                {
                    await Wait(delay, _reconnect.Token);
                    delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
                }
            }
        }

        private async Task RunAsync(CancellationToken ct)
        {
            using var ws = new JsonWebSocket(n => n["requestId"]?.ToString());
            await ws.ConnectAsync(BuildUri(Port, Get("token")), ct);
            _socket = ws;
            _connected = true;
            _error = null;
            await BroadcastAsync();

            // Pede o estado inicial (tambem dispara o prompt de pareamento no Teams se ainda nao houver token).
            await SendActionAsync(ws, "query-state", "query-state", null, ct);

            await ws.RunAsync(msg =>
            {
                var (state, refreshed) = ParseMessage(msg);
                if (!string.IsNullOrWhiteSpace(refreshed))
                    Set(("token", refreshed));
                if (state != null && state != _meeting)
                {
                    var prevInMeeting = _meeting.InMeeting;
                    _meeting = state;
                    if (prevInMeeting != state.InMeeting)
                        MeetingChanged?.Invoke(state.InMeeting);
                    _ = BroadcastAsync();
                }
            }, ct);
        }

        /// <summary>Dispara uma acao da API local do Microsoft Teams.</summary>
        public async Task SendCommandAsync(string action, string? reaction = null)
        {
            var ws = _socket;
            if (!_connected || ws == null || !ws.IsOpen)
                throw new LocalizedException("O Microsoft Teams não está conectado. Configure em Integrações → Microsoft Teams.");

            var service = action switch
            {
                "toggle-mute" => "toggle-mute",
                "toggle-video" => "toggle-video",
                "toggle-hand" => "raise-hand",
                "toggle-background-blur" => "background-blur",
                "leave-call" => "call",
                "react" => "call",
                _ => "call",
            };
            await SendActionAsync(ws, service, action, reaction, CancellationToken.None);
        }

        private async Task SendActionAsync(JsonWebSocket ws, string service, string action, string? reaction, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _requestId);
            var payload = new JsonObject
            {
                ["apiVersion"] = "1.0.0",
                ["service"] = service,
                ["action"] = action,
                ["manufacturer"] = "DroidDeck",
                ["device"] = "PC",
                ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ["requestId"] = id,
            };
            if (!string.IsNullOrWhiteSpace(reaction))
            {
                payload["parameters"] = new JsonObject { ["type"] = reaction };
            }
            await ws.SendAsync(payload, ct);
        }
    }
}
