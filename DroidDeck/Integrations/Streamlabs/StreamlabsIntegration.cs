using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Integrations
{
    public sealed record StreamlabsScene(string Id, string Name);
    public sealed record StreamlabsAudioSource(string SourceId, string Name, bool Muted);

    /// <summary>
    /// Integracao com o Streamlabs Desktop pela API JSON-RPC local (Configuracoes -> Controle Remoto).
    /// Conecta via WebSocket em ws://{host}:{port}/api/websocket, autentica com o token da API,
    /// assina eventos de cena/transmissao/gravacao/audio e publica o estado ao vivo pelo SignalR.
    /// </summary>
    public class StreamlabsIntegration : AccountIntegration
    {
        public const string Event = "ReceiveStreamlabsState";
        public const string DefaultHost = "127.0.0.1:59650";
        private static readonly TimeSpan RpcTimeout = TimeSpan.FromSeconds(5);

        private readonly object _stateLock = new();
        private JsonWebSocket? _socket;
        private volatile bool _connected;
        private string? _error;
        private CancellationTokenSource? _reconnect;
        private int _nextId;

        private string? _currentSceneId;
        private string? _currentSceneName;
        private bool _streaming;
        private bool _recording;
        private bool _replayBuffer;
        private List<StreamlabsScene> _scenes = new();
        private List<StreamlabsAudioSource> _audioSources = new();

        public StreamlabsIntegration(ILogger<StreamlabsIntegration> logger, IHubContext<DeckHub> hub, StreamDeckConfigService config)
            : base(logger, hub, config) { }

        public override string Name => "streamlabs";
        public override string Title => "Streamlabs Desktop";
        public override string StateEvent => Event;

        private string? Host => Get("host");
        private string? Token => Get("token");

        public override IntegrationStatus GetStatus() => new()
        {
            Connected = _connected,
            Configured = Host != null && Token != null,
            Account = _connected ? (_currentSceneName ?? Host) : null,
            Message = _connected ? null : _error,
            Fields = new() { ["host"] = Host ?? DefaultHost },
        };

        public override object GetState()
        {
            lock (_stateLock)
            {
                if (!_connected) return new { connected = false };
                return new
                {
                    connected = true,
                    currentSceneId = _currentSceneId,
                    currentScene = _currentSceneName,
                    streaming = _streaming,
                    recording = _recording,
                    replayBuffer = _replayBuffer,
                    scenes = _scenes.Select(s => new { id = s.Id, name = s.Name }).ToList(),
                    audioSources = _audioSources.Select(a => new { id = a.SourceId, name = a.Name, muted = a.Muted }).ToList(),
                };
            }
        }

        public static Uri BuildWebSocketUri(string? rawHost)
        {
            var s = (rawHost ?? "").Trim();
            if (s.Length == 0) s = DefaultHost;
            if (s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(s, UriKind.Absolute, out var explicitUri))
                    return explicitUri;
                throw new LocalizedException("Endereço do Streamlabs inválido. Ex.: 127.0.0.1:59650");
            }
            var parts = s.Split(':', 2);
            var host = parts[0].Trim();
            var port = parts.Length == 2 && int.TryParse(parts[1].Trim(), out var p) && p > 0 && p <= 65535 ? p : 59650;
            if (string.IsNullOrWhiteSpace(host))
                throw new LocalizedException("Endereço do Streamlabs inválido. Ex.: 127.0.0.1:59650");
            return new Uri($"ws://{host}:{port}/api/websocket");
        }

        public override async Task<IntegrationStatus> ConfigureAsync(Dictionary<string, string> fields)
        {
            var host = (fields.GetValueOrDefault("host") ?? "").Trim();
            if (host.Length == 0) host = DefaultHost;
            _ = BuildWebSocketUri(host);
            var token = (fields.GetValueOrDefault("token") ?? "").Trim();
            var effectiveToken = token.Length > 0 ? token : Get("token");
            if (string.IsNullOrWhiteSpace(effectiveToken))
                throw new LocalizedException("Informe o token da API do Streamlabs Desktop.");
            Set(("host", host), ("token", effectiveToken));
            Restart();
            for (var i = 0; i < 40 && !_connected && _error == null; i++) await Task.Delay(250);
            return GetStatus();
        }

        public override Task LogoutAsync()
        {
            Clear();
            Restart();
            return Task.CompletedTask;
        }

        private void Restart()
        {
            _error = null;
            _reconnect?.Cancel();
            _socket?.Abort();
        }

        public override Task<List<FieldOption>> OptionsAsync(string list, IQueryCollection query)
        {
            lock (_stateLock)
            {
                return Task.FromResult(list switch
                {
                    "scenes" => _scenes.Select(s => new FieldOption(s.Name, s.Name)).ToList(),
                    "sources" => _audioSources.Select(a => new FieldOption(a.Name, a.Name)).ToList(),
                    _ => new List<FieldOption>(),
                });
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var delay = TimeSpan.FromSeconds(5);
            while (!stoppingToken.IsCancellationRequested)
            {
                _reconnect = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                if (Host == null || Token == null)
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
                            ? L.T("Não foi possível conectar ao Streamlabs Desktop. Abra o app e ative o Controle Remoto.")
                            : ex.Message;
                        Logger.LogInformation("Streamlabs: {Error}", ex.Message);
                    }
                }
                if (_connected)
                {
                    _connected = false;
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
            using var ws = new JsonWebSocket(n => n["id"]?.ToString());
            await ws.ConnectAsync(BuildWebSocketUri(Host), ct);
            _socket = ws;

            var readerTask = ws.RunAsync(HandleEvent, ct);
            try
            {
                var authRes = await RpcAsync(ws, "TcpServerService", "auth", new JsonArray(Token!), ct);
                if (authRes["error"] != null)
                    throw new LocalizedException("Token do Streamlabs Desktop recusado.");

                await RefreshSnapshotAsync(ws, ct);

                // Assina mudancas em tempo real.
                await TrySubscribeAsync(ws, "ScenesService", "sceneSwitched", ct);
                await TrySubscribeAsync(ws, "StreamingService", "streamingStatusChange", ct);
                await TrySubscribeAsync(ws, "StreamingService", "recordingStatusChange", ct);
                await TrySubscribeAsync(ws, "StreamingService", "replayBufferStatusChange", ct);
                await TrySubscribeAsync(ws, "AudioService", "sourceUpdated", ct);

                _connected = true;
                _error = null;
                await BroadcastAsync();

                await readerTask;
            }
            catch
            {
                ws.Abort();
                throw;
            }
        }

        private async Task RefreshSnapshotAsync(JsonWebSocket ws, CancellationToken ct)
        {
            var scenesNode = await RpcAsync(ws, "ScenesService", "getScenes", new JsonArray(), ct);
            var activeSceneNode = await RpcAsync(ws, "ScenesService", "activeSceneId", new JsonArray(), ct);
            var streamModelNode = await RpcAsync(ws, "StreamingService", "getModel", new JsonArray(), ct);
            var audioNode = await RpcAsync(ws, "AudioService", "getSources", new JsonArray(), ct);

            lock (_stateLock)
            {
                _scenes = ParseScenes(scenesNode["result"]);
                _currentSceneId = activeSceneNode["result"]?.GetValue<string>();
                _currentSceneName = _scenes.FirstOrDefault(s => s.Id == _currentSceneId)?.Name;

                if (streamModelNode["result"] is JsonObject sm)
                {
                    _streaming = string.Equals(sm["streamingStatus"]?.GetValue<string>(), "live", StringComparison.OrdinalIgnoreCase);
                    _recording = string.Equals(sm["recordingStatus"]?.GetValue<string>(), "recording", StringComparison.OrdinalIgnoreCase);
                    var rb = sm["replayBufferStatus"]?.GetValue<string>();
                    _replayBuffer = string.Equals(rb, "running", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(rb, "saving", StringComparison.OrdinalIgnoreCase);
                }

                _audioSources = ParseAudioSources(audioNode["result"]);
            }
        }

        public static List<StreamlabsScene> ParseScenes(JsonNode? node)
        {
            var list = new List<StreamlabsScene>();
            if (node is not JsonArray arr) return list;
            foreach (var item in arr)
            {
                if (item is not JsonObject o) continue;
                var id = o["id"]?.GetValue<string>();
                var name = o["name"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                    list.Add(new StreamlabsScene(id, name));
            }
            return list;
        }

        public static List<StreamlabsAudioSource> ParseAudioSources(JsonNode? node)
        {
            var list = new List<StreamlabsAudioSource>();
            if (node is not JsonArray arr) return list;
            foreach (var item in arr)
            {
                if (item is not JsonObject o) continue;
                var id = o["sourceId"]?.GetValue<string>() ?? o["id"]?.GetValue<string>();
                var name = o["name"]?.GetValue<string>();
                var muted = o["muted"]?.GetValue<bool>() == true;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(name))
                    list.Add(new StreamlabsAudioSource(id, name, muted));
            }
            return list;
        }

        private void HandleEvent(JsonNode msg)
        {
            if (msg is not JsonObject o || o["result"] is not JsonObject res) return;
            var resourceId = res["resourceId"]?.GetValue<string>() ?? "";
            var data = res["data"];
            var changed = false;

            lock (_stateLock)
            {
                if (resourceId.EndsWith(".sceneSwitched", StringComparison.OrdinalIgnoreCase) && data is JsonObject sc)
                {
                    _currentSceneId = sc["id"]?.GetValue<string>() ?? _currentSceneId;
                    _currentSceneName = sc["name"]?.GetValue<string>() ?? _scenes.FirstOrDefault(x => x.Id == _currentSceneId)?.Name;
                    changed = true;
                }
                else if (resourceId.EndsWith(".streamingStatusChange", StringComparison.OrdinalIgnoreCase))
                {
                    var st = data?.GetValue<string>();
                    _streaming = string.Equals(st, "live", StringComparison.OrdinalIgnoreCase);
                    changed = true;
                }
                else if (resourceId.EndsWith(".recordingStatusChange", StringComparison.OrdinalIgnoreCase))
                {
                    var st = data?.GetValue<string>();
                    _recording = string.Equals(st, "recording", StringComparison.OrdinalIgnoreCase);
                    changed = true;
                }
                else if (resourceId.EndsWith(".replayBufferStatusChange", StringComparison.OrdinalIgnoreCase))
                {
                    var st = data?.GetValue<string>();
                    _replayBuffer = string.Equals(st, "running", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(st, "saving", StringComparison.OrdinalIgnoreCase);
                    changed = true;
                }
                else if (resourceId.EndsWith(".sourceUpdated", StringComparison.OrdinalIgnoreCase) && data is JsonObject src)
                {
                    var id = src["sourceId"]?.GetValue<string>() ?? src["id"]?.GetValue<string>();
                    var name = src["name"]?.GetValue<string>();
                    var muted = src["muted"]?.GetValue<bool>() == true;
                    if (!string.IsNullOrEmpty(id))
                    {
                        var idx = _audioSources.FindIndex(a => a.SourceId == id);
                        var updated = new StreamlabsAudioSource(id, name ?? (idx >= 0 ? _audioSources[idx].Name : id), muted);
                        if (idx >= 0) _audioSources[idx] = updated;
                        else _audioSources.Add(updated);
                        changed = true;
                    }
                }
            }

            if (changed) _ = BroadcastAsync();
        }

        private async Task TrySubscribeAsync(JsonWebSocket ws, string resource, string method, CancellationToken ct)
        {
            try { await RpcAsync(ws, resource, method, new JsonArray(), ct); } catch { }
        }

        private JsonWebSocket RequireConnected()
        {
            var ws = _socket;
            if (!_connected || ws == null || !ws.IsOpen)
                throw new LocalizedException("O Streamlabs Desktop não está conectado. Configure em Integrações → Streamlabs Desktop.");
            return ws;
        }

        private async Task<JsonNode> RpcAsync(JsonWebSocket ws, string resource, string method, JsonArray args, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _nextId);
            var req = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["method"] = method,
                ["params"] = new JsonObject
                {
                    ["resource"] = resource,
                    ["args"] = args,
                },
            };
            return await ws.RequestAsync(id.ToString(), req, RpcTimeout, ct);
        }

        public async Task SwitchSceneAsync(string sceneNameOrId)
        {
            var ws = RequireConnected();
            string? targetId;
            lock (_stateLock)
            {
                targetId = _scenes.FirstOrDefault(s =>
                    string.Equals(s.Id, sceneNameOrId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(s.Name, sceneNameOrId, StringComparison.OrdinalIgnoreCase))?.Id;
            }
            if (string.IsNullOrEmpty(targetId))
                throw new LocalizedException("Cena não encontrada no Streamlabs Desktop.");
            await RpcAsync(ws, "ScenesService", "makeSceneActive", new JsonArray(targetId), CancellationToken.None);
        }

        public async Task ToggleStreamAsync() =>
            await RpcAsync(RequireConnected(), "StreamingService", "toggleStreaming", new JsonArray(), CancellationToken.None);

        public async Task ToggleRecordAsync() =>
            await RpcAsync(RequireConnected(), "StreamingService", "toggleRecording", new JsonArray(), CancellationToken.None);

        public async Task ToggleReplayBufferAsync()
        {
            var ws = RequireConnected();
            var running = _replayBuffer;
            await RpcAsync(ws, "StreamingService", running ? "stopReplayBuffer" : "startReplayBuffer", new JsonArray(), CancellationToken.None);
        }

        public async Task SaveReplayAsync() =>
            await RpcAsync(RequireConnected(), "StreamingService", "saveReplay", new JsonArray(), CancellationToken.None);

        public async Task ToggleMuteSourceAsync(string sourceNameOrId)
        {
            var ws = RequireConnected();
            StreamlabsAudioSource? found;
            lock (_stateLock)
            {
                found = _audioSources.FirstOrDefault(a =>
                    string.Equals(a.SourceId, sourceNameOrId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a.Name, sourceNameOrId, StringComparison.OrdinalIgnoreCase));
            }
            if (found == null)
                throw new LocalizedException("Fonte de áudio não encontrada no Streamlabs Desktop.");
            await RpcAsync(ws, "AudioService", "setMuted", new JsonArray(found.SourceId, !found.Muted), CancellationToken.None);
        }

        public async Task ToggleSceneItemVisibilityAsync(string itemName)
        {
            var ws = RequireConnected();
            var activeNode = await RpcAsync(ws, "ScenesService", "activeScene", new JsonArray(), CancellationToken.None);
            var nodes = activeNode["result"]?["nodes"] as JsonArray;
            JsonObject? match = null;
            if (nodes != null)
            {
                foreach (var n in nodes)
                {
                    if (n is JsonObject o && string.Equals(o["name"]?.GetValue<string>(), itemName, StringComparison.OrdinalIgnoreCase))
                    {
                        match = o;
                        break;
                    }
                }
            }
            var resourceId = match?["resourceId"]?.GetValue<string>();
            if (string.IsNullOrEmpty(resourceId))
                throw new LocalizedException("Fonte não encontrada na cena ativa do Streamlabs Desktop.");
            var currentlyVisible = match!["visible"]?.GetValue<bool>() != false;
            await RpcAsync(ws, resourceId, "setVisibility", new JsonArray(!currentlyVisible), CancellationToken.None);
        }
    }
}
