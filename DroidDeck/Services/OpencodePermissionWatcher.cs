using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Services
{
    /// <summary>
    /// Ponte nativa para o OpenCode v2.5+: descobre o servidor local pelo arquivo
    /// `~/.local/state/opencode/service.json` (url + password), acompanha o barramento SSE
    /// (`GET /api/event`) e encaminha pedidos de permissão (`permission.asked`) e perguntas
    /// interativas (`form.created`) para o <see cref="AiPermissionBroker"/>.
    ///
    /// Quando o usuário responde no celular, envia a decisão direto para a API v2.5+
    /// (`POST /api/session/{sessionID}/permission/{requestID}/reply` com `{decision}` ou
    /// `POST /api/session/{sessionID}/form/{formID}/reply` com `{answer}`). Se o usuário
    /// responder direto no terminal do OpenCode (`permission.replied` / `form.replied` /
    /// `form.cancelled`), fecha o diálogo no celular automaticamente.
    ///
    /// Sem nenhum cliente conectado no DroidDeck, não intercepta nada — o terminal do OpenCode
    /// segue normalmente sem rejeições indevidas.
    /// </summary>
    public sealed class OpencodePermissionWatcher : BackgroundService
    {
        private const int MaxSummary = 1000;

        private readonly AiPermissionBroker _broker;
        private readonly IHttpClientFactory _http;
        private readonly ILogger<OpencodePermissionWatcher> _logger;
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new(StringComparer.Ordinal);

        public OpencodePermissionWatcher(
            AiPermissionBroker broker,
            IHttpClientFactory http,
            ILogger<OpencodePermissionWatcher> logger)
        {
            _broker = broker;
            _http = http;
            _logger = logger;
        }

        public record ServiceInfo(string Url, string Password);

        public record PermissionEvent(string Id, string SessionId, string Action, string Summary);

        public record FormField(string Key, string Title, string Type, IReadOnlyList<PermissionOption> Options);

        public record FormEvent(string Id, string SessionId, string Title, string Summary, FormField? PrimaryField);

        /// <summary>Caminho do service.json do OpenCode v2.5+ (~/.local/state/opencode/service.json).</summary>
        public static string ServiceJsonPath
        {
            get
            {
                var explicitHome = Environment.GetEnvironmentVariable("OPENCODE_STATE_HOME");
                if (!string.IsNullOrWhiteSpace(explicitHome))
                    return Path.Combine(explicitHome, "service.json");
                var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
                var stateBase = !string.IsNullOrWhiteSpace(xdg)
                    ? xdg
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
                return Path.Combine(stateBase, "opencode", "service.json");
            }
        }

        public static ServiceInfo? ReadServiceInfo(string? path = null)
        {
            var file = path ?? ServiceJsonPath;
            if (!File.Exists(file)) return null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                var pwd = root.TryGetProperty("password", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                if (string.IsNullOrWhiteSpace(url)) return null;
                return new ServiceInfo(url.Trim().TrimEnd('/'), pwd ?? "");
            }
            catch
            {
                return null;
            }
        }

        public static AuthenticationHeaderValue? BuildAuthHeader(string password)
        {
            if (string.IsNullOrEmpty(password)) return null;
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes("opencode:" + password));
            return new AuthenticationHeaderValue("Basic", token);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var svc = ReadServiceInfo();
                if (svc == null)
                {
                    await DelaySafe(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                try
                {
                    await ListenLoopAsync(svc, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("OpenCode SSE desconectado ({Error}); reconectando em breve.", ex.Message);
                }
                await DelaySafe(TimeSpan.FromSeconds(4), stoppingToken);
            }
        }

        private async Task ListenLoopAsync(ServiceInfo svc, CancellationToken ct)
        {
            using var client = _http.CreateClient();
            client.Timeout = Timeout.InfiniteTimeSpan;
            var auth = BuildAuthHeader(svc.Password);

            using var req = new HttpRequestMessage(HttpMethod.Get, svc.Url + "/api/event");
            if (auth != null) req.Headers.Authorization = auth;
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode) return;

            // Pega pendências que já existiam antes da conexão SSE.
            _ = FetchInitialPendingAsync(svc, ct);

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var dataBuf = new StringBuilder();
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null) break;

                if (line.Length == 0)
                {
                    if (dataBuf.Length > 0)
                    {
                        var payload = dataBuf.ToString();
                        dataBuf.Clear();
                        HandleSsePayload(svc, payload, ct);
                    }
                    continue;
                }

                if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (dataBuf.Length > 0) dataBuf.Append('\n');
                    dataBuf.Append(line.AsSpan(5).TrimStart());
                }
            }
        }

        private async Task FetchInitialPendingAsync(ServiceInfo svc, CancellationToken ct)
        {
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(5);
                var auth = BuildAuthHeader(svc.Password);

                using (var req = new HttpRequestMessage(HttpMethod.Get, svc.Url + "/api/permission/request"))
                {
                    if (auth != null) req.Headers.Authorization = auth;
                    using var resp = await client.SendAsync(req, ct);
                    if (resp.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                        if (doc.RootElement.TryGetProperty("data", out var list) && list.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in list.EnumerateArray())
                                if (ParsePermissionRequest(item) is { } perm)
                                    DispatchPermission(svc, perm, ct);
                        }
                    }
                }

                using (var req = new HttpRequestMessage(HttpMethod.Get, svc.Url + "/api/form"))
                {
                    if (auth != null) req.Headers.Authorization = auth;
                    using var resp = await client.SendAsync(req, ct);
                    if (resp.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                        if (doc.RootElement.TryGetProperty("data", out var list) && list.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in list.EnumerateArray())
                                if (ParseForm(item) is { } form)
                                    DispatchForm(svc, form, ct);
                        }
                    }
                }
            }
            catch { }
        }

        internal void HandleSsePayload(ServiceInfo svc, string json, CancellationToken ct)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
                    return;
                var type = typeEl.GetString() ?? "";
                if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                    return;

                switch (type)
                {
                    case "permission.asked":
                        if (ParsePermissionRequest(data) is { } perm)
                            DispatchPermission(svc, perm, ct);
                        break;

                    case "permission.replied":
                        var permId = Str(data, "requestID") ?? Str(data, "id");
                        if (!string.IsNullOrEmpty(permId)) CancelActive("perm:" + permId);
                        break;

                    case "form.created":
                        var formNode = data.TryGetProperty("form", out var f) && f.ValueKind == JsonValueKind.Object ? f : data;
                        if (ParseForm(formNode) is { } form)
                            DispatchForm(svc, form, ct);
                        break;

                    case "form.replied":
                    case "form.cancelled":
                        var formId = Str(data, "id") ?? Str(data, "formID");
                        if (!string.IsNullOrEmpty(formId)) CancelActive("form:" + formId);
                        break;
                }
            }
            catch { }
        }

        private void DispatchPermission(ServiceInfo svc, PermissionEvent perm, CancellationToken ct)
        {
            // Se ninguém está com o DroidDeck aberto, não intercepta (evita negar tudo sem celular conectado).
            if (!_broker.HasConnectedClients) return;

            var key = "perm:" + perm.Id;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (!_active.TryAdd(key, cts))
            {
                cts.Dispose();
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var decision = await _broker.WaitAsync("opencode", perm.Action, perm.Summary, ct: cts.Token, requireClient: false);
                    if (decision == AiPermissionBroker.Cancelled || cts.IsCancellationRequested) return;
                    var reply = MapPermissionDecision(decision);
                    await ReplyPermissionAsync(svc, perm.SessionId, perm.Id, reply, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("Falha ao responder permissão do OpenCode ({Id}): {Error}", perm.Id, ex.Message);
                }
                finally
                {
                    if (_active.TryRemove(key, out var mine)) mine.Dispose();
                }
            }, CancellationToken.None);
        }

        private void DispatchForm(ServiceInfo svc, FormEvent form, CancellationToken ct)
        {
            if (!_broker.HasConnectedClients) return;
            // Só encaminha formulários com campo de escolha/boolean (compatível com diálogo de botões no celular).
            if (form.PrimaryField == null || form.PrimaryField.Options.Count == 0) return;

            var key = "form:" + form.Id;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (!_active.TryAdd(key, cts))
            {
                cts.Dispose();
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var decision = await _broker.WaitAsync(
                        "opencode",
                        form.Title,
                        form.Summary,
                        options: form.PrimaryField.Options,
                        ct: cts.Token,
                        requireClient: false);
                    if (decision == AiPermissionBroker.Cancelled || cts.IsCancellationRequested) return;

                    if (decision == AiPermissionBroker.Deny)
                    {
                        await CancelFormAsync(svc, form.SessionId, form.Id, ct);
                        return;
                    }

                    object answerValue = form.PrimaryField.Type switch
                    {
                        "boolean" => string.Equals(decision, "true", StringComparison.OrdinalIgnoreCase),
                        "multiselect" => new[] { decision },
                        _ => decision,
                    };
                    await ReplyFormAsync(svc, form.SessionId, form.Id, form.PrimaryField.Key, answerValue, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("Falha ao responder formulário do OpenCode ({Id}): {Error}", form.Id, ex.Message);
                }
                finally
                {
                    if (_active.TryRemove(key, out var mine)) mine.Dispose();
                }
            }, CancellationToken.None);
        }

        private void CancelActive(string key)
        {
            if (_active.TryRemove(key, out var cts))
            {
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            }
        }

        public static string MapPermissionDecision(string decision) => decision switch
        {
            AiPermissionBroker.Allow => "once",
            AiPermissionBroker.Always => "always",
            _ => "reject",
        };

        private async Task ReplyPermissionAsync(ServiceInfo svc, string sessionId, string requestId, string decision, CancellationToken ct)
        {
            using var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            var auth = BuildAuthHeader(svc.Password);
            var body = JsonSerializer.Serialize(new { decision });
            var url = $"{svc.Url}/api/session/{Uri.EscapeDataString(sessionId)}/permission/{Uri.EscapeDataString(requestId)}/reply";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            if (auth != null) req.Headers.Authorization = auth;
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                _logger.LogWarning("OpenCode recusou reply de permissão ({Status}) em {Url}", (int)resp.StatusCode, url);
        }

        private async Task ReplyFormAsync(ServiceInfo svc, string sessionId, string formId, string fieldKey, object value, CancellationToken ct)
        {
            using var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            var auth = BuildAuthHeader(svc.Password);
            var answer = new Dictionary<string, object> { [fieldKey] = value };
            var body = JsonSerializer.Serialize(new { answer });
            var url = $"{svc.Url}/api/session/{Uri.EscapeDataString(sessionId)}/form/{Uri.EscapeDataString(formId)}/reply";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            if (auth != null) req.Headers.Authorization = auth;
            using var resp = await client.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                _logger.LogWarning("OpenCode recusou reply de formulário ({Status}) em {Url}", (int)resp.StatusCode, url);
        }

        private async Task CancelFormAsync(ServiceInfo svc, string sessionId, string formId, CancellationToken ct)
        {
            using var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            var auth = BuildAuthHeader(svc.Password);
            var url = $"{svc.Url}/api/session/{Uri.EscapeDataString(sessionId)}/form/{Uri.EscapeDataString(formId)}";
            using var req = new HttpRequestMessage(HttpMethod.Delete, url);
            if (auth != null) req.Headers.Authorization = auth;
            using var _ = await client.SendAsync(req, ct);
        }

        // ---- Parsers puros (testáveis sem rede) ----

        public static PermissionEvent? ParsePermissionRequest(JsonElement el)
        {
            var id = Str(el, "id") ?? Str(el, "requestID");
            var sessionId = Str(el, "sessionID") ?? Str(el, "sessionId");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(sessionId)) return null;

            var action = Str(el, "action") ?? Str(el, "permission") ?? "tool";
            var summary = DescribePermission(el, action);
            return new PermissionEvent(id, sessionId, action, summary);
        }

        private static string DescribePermission(JsonElement el, string action)
        {
            var candidates = new List<string?>();
            candidates.Add(Str(el, "message"));
            candidates.Add(Str(el, "title"));
            if (el.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
            {
                candidates.Add(Str(meta, "command"));
                candidates.Add(Str(meta, "title"));
                candidates.Add(Str(meta, "description"));
            }
            foreach (var listProp in new[] { "resources", "patterns" })
            {
                if (el.TryGetProperty(listProp, out var res) && res.ValueKind == JsonValueKind.Array)
                {
                    var items = res.EnumerateArray()
                        .Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString())
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .ToList();
                    if (items.Count > 0) candidates.Add(string.Join(", ", items));
                }
            }
            candidates.Add(Str(el, "description"));
            foreach (var c in candidates)
            {
                if (!string.IsNullOrWhiteSpace(c))
                    return c.Trim().Length > MaxSummary ? c.Trim()[..MaxSummary] : c.Trim();
            }
            return action;
        }

        public static FormEvent? ParseForm(JsonElement el)
        {
            var id = Str(el, "id") ?? Str(el, "formID");
            var sessionId = Str(el, "sessionID") ?? Str(el, "sessionId");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(sessionId)) return null;

            var title = Str(el, "title") ?? "Pergunta";
            FormField? primary = null;
            if (el.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fields.EnumerateArray())
                {
                    if (f.ValueKind != JsonValueKind.Object) continue;
                    if (f.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True) continue;
                    var key = Str(f, "key");
                    var fType = Str(f, "type") ?? "string";
                    if (string.IsNullOrWhiteSpace(key)) continue;

                    var opts = new List<PermissionOption>();
                    if (fType == "boolean")
                    {
                        opts.Add(new PermissionOption("true", "Sim"));
                        opts.Add(new PermissionOption("false", "Não"));
                    }
                    else if (f.TryGetProperty("options", out var optArr) && optArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var o in optArr.EnumerateArray())
                        {
                            if (o.ValueKind != JsonValueKind.Object) continue;
                            var val = Str(o, "value");
                            var lbl = Str(o, "label") ?? val;
                            if (!string.IsNullOrWhiteSpace(val) && !string.IsNullOrWhiteSpace(lbl))
                                opts.Add(new PermissionOption(val, lbl));
                        }
                    }

                    if (opts.Count > 0)
                    {
                        var fTitle = Str(f, "title") ?? title;
                        var fDesc = Str(f, "description");
                        primary = new FormField(key, fTitle, fType, opts);
                        var summary = !string.IsNullOrWhiteSpace(fDesc) ? fDesc : fTitle;
                        return new FormEvent(id, sessionId, title, summary.Length > MaxSummary ? summary[..MaxSummary] : summary, primary);
                    }
                }
            }
            return new FormEvent(id, sessionId, title, title, primary);
        }

        private static string? Str(JsonElement el, string prop) =>
            el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static async Task DelaySafe(TimeSpan delay, CancellationToken ct)
        {
            try { await Task.Delay(delay, ct); } catch (OperationCanceledException) { }
        }
    }
}
