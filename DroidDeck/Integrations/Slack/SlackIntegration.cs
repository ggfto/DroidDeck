using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using DroidDeck.Lib;
using DroidDeck.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Integrations
{
    /// <summary>
    /// Integracao com o Slack usando User OAuth Token (xoxp-...). Permite definir/limpar status,
    /// pausar notificacoes (Nao perturbe) e alternar presenca (ativo/ausente) com um toque.
    /// </summary>
    public class SlackIntegration : AccountIntegration
    {
        public const string Event = "ReceiveSlackState";
        private const string ApiBase = "https://slack.com/api/";

        private readonly IHttpClientFactory _http;
        private volatile bool _connected;
        private string? _account;
        private string? _error;
        private string? _statusText;
        private string? _statusEmoji;
        private bool _dndActive;
        private string _presence = "auto";

        public SlackIntegration(ILogger<SlackIntegration> logger, IHubContext<DeckHub> hub,
            StreamDeckConfigService config, IHttpClientFactory http) : base(logger, hub, config)
        {
            _http = http;
        }

        public override string Name => "slack";
        public override string Title => "Slack";
        public override string StateEvent => Event;

        private string? Token => Get("token");

        public override IntegrationStatus GetStatus() => new()
        {
            Connected = _connected,
            Configured = Token != null,
            Account = _account,
            Message = _connected ? null : _error,
            Fields = new(),
        };

        public override object GetState() => new
        {
            connected = _connected,
            account = _account,
            statusText = _statusText,
            statusEmoji = _statusEmoji,
            dnd = _dndActive,
            presence = _presence,
        };

        public override async Task<IntegrationStatus> ConfigureAsync(Dictionary<string, string> fields)
        {
            var token = (fields.GetValueOrDefault("token") ?? "").Trim();
            var effective = token.Length > 0 ? token : Token;
            if (string.IsNullOrWhiteSpace(effective))
                throw new LocalizedException("Cole o User OAuth Token do Slack (começa com xoxp-).");

            Set(("token", effective));
            _error = null;
            await VerifyAsync(CancellationToken.None);
            await BroadcastAsync();
            return GetStatus();
        }

        public override Task LogoutAsync()
        {
            Clear();
            _connected = false;
            _account = null;
            _statusText = null;
            _statusEmoji = null;
            _dndActive = false;
            _error = null;
            _ = BroadcastAsync();
            return Task.CompletedTask;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (Token != null)
            {
                try { await VerifyAsync(stoppingToken); await BroadcastAsync(); } catch { }
            }
            while (!stoppingToken.IsCancellationRequested)
            {
                await Wait(TimeSpan.FromMinutes(2), stoppingToken);
                if (Token != null && DeckHub.ConnectedCount > 0)
                {
                    try { await VerifyAsync(stoppingToken); await BroadcastAsync(); } catch { }
                }
            }
        }

        private async Task VerifyAsync(CancellationToken ct)
        {
            using var doc = await PostApiAsync("auth.test", null, ct);
            if (doc.RootElement.TryGetProperty("ok", out var ok) && ok.GetBoolean())
            {
                var user = doc.RootElement.TryGetProperty("user", out var u) ? u.GetString() : null;
                var team = doc.RootElement.TryGetProperty("team", out var t) ? t.GetString() : null;
                _account = !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(team) ? $"{user} ({team})" : (user ?? team ?? "Slack");
                _connected = true;
                _error = null;
            }
            else
            {
                var err = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "invalid_auth";
                _connected = false;
                _error = L.T("O Slack recusou o token ({error}).", ("error", err ?? "invalid_auth"));
            }
        }

        public async Task SetStatusAsync(string text, string emoji, int durationMinutes)
        {
            EnsureConfigured();
            var exp = durationMinutes > 0
                ? DateTimeOffset.UtcNow.AddMinutes(durationMinutes).ToUnixTimeSeconds()
                : 0;
            var payload = new
            {
                profile = new
                {
                    status_text = text ?? "",
                    status_emoji = emoji ?? "",
                    status_expiration = exp,
                },
            };
            using var doc = await PostApiAsync("users.profile.set", payload, CancellationToken.None);
            EnsureOk(doc);
            _statusText = string.IsNullOrWhiteSpace(text) ? null : text;
            _statusEmoji = string.IsNullOrWhiteSpace(emoji) ? null : emoji;
            await BroadcastAsync();
        }

        public Task ClearStatusAsync() => SetStatusAsync("", "", 0);

        public async Task SetSnoozeAsync(int minutes)
        {
            EnsureConfigured();
            var mins = Math.Clamp(minutes, 1, 1440);
            using var doc = await PostApiAsync($"dnd.setSnooze?num_minutes={mins}", null, CancellationToken.None);
            EnsureOk(doc);
            _dndActive = true;
            await BroadcastAsync();
        }

        public async Task EndSnoozeAsync()
        {
            EnsureConfigured();
            using var doc = await PostApiAsync("dnd.endSnooze", null, CancellationToken.None);
            EnsureOk(doc);
            _dndActive = false;
            await BroadcastAsync();
        }

        public async Task SetPresenceAsync(string presence)
        {
            EnsureConfigured();
            var mode = string.Equals(presence, "away", StringComparison.OrdinalIgnoreCase) ? "away" : "auto";
            using var doc = await PostApiAsync("users.setPresence", new { presence = mode }, CancellationToken.None);
            EnsureOk(doc);
            _presence = mode;
            await BroadcastAsync();
        }

        private void EnsureConfigured()
        {
            if (string.IsNullOrWhiteSpace(Token))
                throw new LocalizedException("O Slack não está conectado. Configure em Integrações → Slack.");
        }

        private static void EnsureOk(JsonDocument doc)
        {
            if (doc.RootElement.TryGetProperty("ok", out var ok) && ok.GetBoolean()) return;
            var err = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : "unknown_error";
            throw new LocalizedException("O Slack recusou o pedido ({error}).", ("error", err ?? "unknown_error"));
        }

        private async Task<JsonDocument> PostApiAsync(string endpoint, object? body, CancellationToken ct)
        {
            var client = _http.CreateClient();
            using var req = new HttpRequestMessage(HttpMethod.Post, ApiBase + endpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            if (body != null)
                req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            using var resp = await client.SendAsync(req, ct);
            var json = await resp.Content.ReadAsStringAsync(ct);
            return JsonDocument.Parse(json);
        }
    }
}
