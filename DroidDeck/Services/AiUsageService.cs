using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using DroidDeck.Lib;

namespace DroidDeck.Services
{
    /// <summary>
    /// Uso de IA para o botão "Uso de IA": a porcentagem dos limites do plano (janela de 5 h e
    /// semana), os tokens de hoje e dos últimos 7 dias e o uso de gateways próprios
    /// (LiteLLM/FreeLLMAPI). Nada sai do PC além das consultas: as ferramentas locais são lidas do
    /// disco e os gateways são os endereços configurados no botão, com a chave só neste PC. Um
    /// botão pode empilhar várias ferramentas, uma seção por provedor (ver ProvidersOf).
    /// <list type="bullet">
    /// <item>Claude: limites pela mesma consulta que o /usage do Claude Code faz, com o login que ele
    /// salvou em ~/.claude/.credentials.json (só leitura: o login nunca é renovado daqui, para não
    /// derrubar o do Claude Code). Tokens pelos registros em ~/.claude/projects.</item>
    /// <item>Codex: limites e tokens pelos eventos token_count em ~/.codex/sessions.</item>
    /// <item>OpenCode: tokens pelo banco SQLite dele (~/.local/share/opencode/opencode.db, tabelas
    /// session_message/message conforme a versão). Não há limites de plano: o OpenCode é um
    /// cliente e quem limita é o provedor atrás dele.</item>
    /// <item>LiteLLM: gasto (USD) da chave pela consulta /key/info do gateway; o modo
    /// "uso" (padrão) mostra só o gasto e o "orçamento" mostra o gasto contra o teto.
    /// Sem tokens: o resumo da chave não conta tokens.</item>
    /// <item>FreeLLMAPI: tokens e requisições do mês pela consulta /v1/usage do gateway, contra
    /// o teto mensal das chaves quando houver.</item>
    /// </list>
    /// </summary>
    public class AiUsageService
    {
        public const string Claude = "claude";
        public const string Codex = "codex";
        public const string Opencode = "opencode";
        public const string Agy = "agy";
        public const string LiteLlm = "litellm";
        public const string FreeLlmApi = "freellmapi";

        private const string ClaudeUsageUrl = "https://api.anthropic.com/api/oauth/usage";
        // A Anthropic devolve 429 com facilidade (o próprio Claude Code também consulta):
        // pergunta no máximo a cada 5 min e, recusado, espera cada vez mais (até 30 min).
        private static readonly TimeSpan PlanCache = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan Keep = TimeSpan.FromDays(8);

        private readonly IHttpClientFactory _http;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private readonly SemaphoreSlim _agyLock = new(1, 1);
        private (DateTime at, Plan plan)? _claudePlan;
        private DateTime _claudeRetryAt = DateTime.MinValue;
        private TimeSpan _claudeBackoff = TimeSpan.Zero;
        private L.Text? _claudeError;
        private (DateTime at, AgyPlans plans)? _agyPlans;
        private DateTime _agyRetryAt = DateTime.MinValue;
        private L.Text? _agyError;
        private readonly LogScanner _claudeLogs = new(ParseClaudeLine, "\"usage\"");
        private readonly LogScanner _codexLogs = new(ParseCodexLine, "\"token_count\"");
        private readonly LogScanner _agyLogs = new(ParseAgyLine, "\"PLANNER_RESPONSE\"", "transcript.jsonl");

        public AiUsageService(IHttpClientFactory http) => _http = http;

        /// <summary>Uma janela de limite: quanto já foi usado (0–100) e quando zera.</summary>
        public record Window(double Percent, DateTimeOffset? ResetsAt);

        public record Plan(Window? Session, Window? Week);

        /// <summary>Cotas do Antigravity (agy usage --json): Gemini e modelos Claude/GPT.</summary>
        public record AgyPlans(Plan? Gemini, Plan? ThirdParty);

        public record Tokens(long Today, long Week);

        /// <summary>Orçamento do LiteLLM no período: gasto (USD), teto (se houver) e quando zera.</summary>
        public record Budget(double Spend, double? Max, DateTimeOffset? ResetsAt);

        /// <summary>
        /// Uso do mês no FreeLLMAPI: totais e a porcentagem contra o teto mensal das chaves
        /// (null quando alguma chave não tem teto — aí não há porcentagem que faça sentido).
        /// </summary>
        public record MonthUsage(long Tokens, long Requests, double? TokensPercent, double? RequestsPercent, DateTimeOffset? ResetsAt);

        /// <summary>Uma linha lida de um registro: quando, quantos tokens e o id (para não contar repetido).</summary>
        public record Entry(DateTimeOffset At, long Tokens, string? Id, Plan? Plan = null);

        public static string ClaudeDir =>
            Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } d
                ? d
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

        public static string CodexDir =>
            Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } d
                ? d
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

        /// <summary>Pasta do agy CLI (Google Antigravity): AGY_HOME ou ~/.gemini/antigravity-cli.</summary>
        public static string AgyDir =>
            Environment.GetEnvironmentVariable("AGY_HOME") is { Length: > 0 } d
                ? d
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity-cli");

        /// <summary>
        /// Banco do OpenCode: OPENCODE_DB manda no arquivo; senão XDG_DATA_HOME/opencode, com o
        /// padrão ~/.local/share nas duas pontas (inclusive no Windows).
        /// </summary>
        public static string OpencodeDbPath =>
            Environment.GetEnvironmentVariable("OPENCODE_DB") is { Length: > 0 } db
                ? db
                : Path.Combine(OpencodeDataHome(), "opencode.db");

        private static string OpencodeDataHome()
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            var data = xdg is { Length: > 0 } ? xdg
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
            return Path.Combine(data, "opencode");
        }

        // ---- Limites do plano ----

        public async Task<Plan> PlanAsync(string provider, string agyGroup = "gemini")
        {
            if (provider == Opencode)
                throw new LocalizedException("O OpenCode não tem limites de plano; mostre os tokens.");
            if (provider == Agy)
            {
                var plans = await AgyPlansAsync();
                var chosen = AgyGroupOf(agyGroup) == "third_party"
                    ? plans.ThirdParty ?? plans.Gemini
                    : plans.Gemini ?? plans.ThirdParty;
                return chosen ?? throw new LocalizedException("Não consegui ler os limites do Antigravity (agy usage).");
            }
            // LiteLLM/FreeLLMAPI não passam por aqui: o InfoService consulta o gateway direto.
            if (provider == LiteLlm)
                throw new LocalizedException("O LiteLLM mostra o orçamento do gateway.");
            if (provider == FreeLlmApi)
                throw new LocalizedException("O FreeLLMAPI mostra o uso do mês do gateway.");

            if (provider == Codex)
            {
                var plan = await Task.Run(() => _codexLogs.LatestPlan(Path.Combine(CodexDir, "sessions")));
                return plan ?? throw new LocalizedException("Sem registros do Codex neste PC.");
            }

            await _lock.WaitAsync();
            try
            {
                var now = DateTime.UtcNow;
                if (_claudePlan is { } c && now - c.at < PlanCache) return c.plan;
                if (now < _claudeRetryAt)
                    return _claudePlan?.plan ?? throw new LocalizedException(_claudeError!);
                try
                {
                    var plan = await FetchClaudePlanAsync();
                    _claudePlan = (now, plan);
                    _claudeBackoff = TimeSpan.Zero;
                    _claudeError = null;
                    return plan;
                }
                catch (PlanBusyException busy)
                {
                    // Recusado: segura o último valor e só tenta de novo depois da espera.
                    _claudeBackoff = busy.RetryAfter
                        ?? (_claudeBackoff == TimeSpan.Zero ? PlanCache : TimeSpan.FromTicks(Math.Min(_claudeBackoff.Ticks * 2, MaxBackoff.Ticks)));
                    _claudeRetryAt = now + _claudeBackoff;
                    _claudeError = busy.Text;
                    return _claudePlan?.plan ?? throw new LocalizedException(busy.Text);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
                {
                    // Login expirado, sem rede...: mostra o motivo, mas também não insiste a cada minuto.
                    _claudeBackoff = PlanCache;
                    _claudeRetryAt = now + PlanCache;
                    _claudeError = ex switch
                    {
                        LocalizedException le => le.Text,
                        InvalidOperationException => new L.Text(ex.Message),
                        _ => new L.Text("A Anthropic não respondeu."),
                    };
                    // Queda de rede passageira: o último valor ainda serve.
                    if (ex is not InvalidOperationException && _claudePlan is { } last) return last.plan;
                    throw new LocalizedException(_claudeError);
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        private async Task<Plan> FetchClaudePlanAsync()
        {
            var file = Path.Combine(ClaudeDir, ".credentials.json");
            if (!File.Exists(file))
                throw new LocalizedException("Entre no Claude Code neste PC para ver os limites.");

            string? token;
            long expires;
            using (var creds = JsonDocument.Parse(await File.ReadAllTextAsync(file)))
            {
                if (!creds.RootElement.TryGetProperty("claudeAiOauth", out var o))
                    throw new LocalizedException("Entre no Claude Code neste PC para ver os limites.");
                token = o.TryGetProperty("accessToken", out var t) ? t.GetString() : null;
                expires = o.TryGetProperty("expiresAt", out var e) && e.TryGetInt64(out var ms) ? ms : 0;
            }
            if (string.IsNullOrEmpty(token))
                throw new LocalizedException("Entre no Claude Code neste PC para ver os limites.");
            if (expires > 0 && DateTimeOffset.FromUnixTimeMilliseconds(expires) < DateTimeOffset.UtcNow)
                throw new LocalizedException("O login do Claude Code expirou. Abra o Claude Code para renovar.");

            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var req = new HttpRequestMessage(HttpMethod.Get, ClaudeUsageUrl);
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            req.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
            req.Headers.UserAgent.ParseAdd("DroidDeck");
            using var resp = await client.SendAsync(req);
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new LocalizedException("O login do Claude Code expirou. Abra o Claude Code para renovar.");
            if ((int)resp.StatusCode == 429 || (int)resp.StatusCode >= 500)
            {
                var wait = resp.Headers.RetryAfter?.Delta
                    ?? (resp.Headers.RetryAfter?.Date is { } d ? d - DateTimeOffset.UtcNow : null);
                throw new PlanBusyException(new L.Text("Anthropic pediu uma pausa; tento de novo logo."),
                    wait is { } w && w > TimeSpan.Zero ? (w < MaxBackoff ? w : MaxBackoff) : null);
            }
            if (!resp.IsSuccessStatusCode)
                throw new LocalizedException("A Anthropic não respondeu ({code}).", ("code", (int)resp.StatusCode));
            return ParseClaudePlan(await resp.Content.ReadAsStringAsync());
        }

        private sealed class PlanBusyException : LocalizedException
        {
            public TimeSpan? RetryAfter { get; }
            public PlanBusyException(L.Text text, TimeSpan? retryAfter) : base(text) => RetryAfter = retryAfter;
        }

        /// <summary>Resposta do /api/oauth/usage: five_hour e seven_day com utilization e resets_at.</summary>
        public static Plan ParseClaudePlan(string json)
        {
            using var doc = JsonDocument.Parse(json);
            Window? Read(string name)
            {
                if (!doc.RootElement.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
                if (!w.TryGetProperty("utilization", out var u) || u.ValueKind != JsonValueKind.Number) return null;
                DateTimeOffset? resets = w.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                    ? at : null;
                return new Window(u.GetDouble(), resets);
            }
            return new Plan(Read("five_hour"), Read("seven_day"));
        }

        // ---- Antigravity (agy usage --json) ----

        /// <summary>Grupo de cota do Antigravity: "gemini" (padrão), "third_party" (Claude/GPT) ou "both".</summary>
        public static string AgyGroupOf(string? group) => (group?.Trim().ToLowerInvariant()) switch
        {
            "third_party" or "claude_gpt" or "3p" => "third_party",
            "both" or "ambos" => "both",
            _ => "gemini",
        };

        /// <summary>Limites de 5 h e semana do Antigravity via `agy usage --json` (cache de 5 min).</summary>
        public async Task<AgyPlans> AgyPlansAsync()
        {
            await _agyLock.WaitAsync();
            try
            {
                var now = DateTime.UtcNow;
                if (_agyPlans is { } c && now - c.at < PlanCache) return c.plans;
                if (now < _agyRetryAt)
                    return _agyPlans?.plans ?? throw new LocalizedException(_agyError ?? new L.Text("Não consegui ler os limites do Antigravity (agy usage)."));
                try
                {
                    var json = await RunAgyUsageAsync();
                    var plans = ParseAgyUsage(json);
                    if (plans.Gemini == null && plans.ThirdParty == null)
                        throw new LocalizedException("Não consegui ler os limites do Antigravity (agy usage).");
                    _agyPlans = (now, plans);
                    _agyError = null;
                    return plans;
                }
                catch (LocalizedException ex)
                {
                    _agyRetryAt = now + TimeSpan.FromMinutes(1);
                    _agyError = ex.Text;
                    if (_agyPlans is { } last) return last.plans;
                    throw;
                }
            }
            finally
            {
                _agyLock.Release();
            }
        }

        private static string? FindAgyCli()
        {
            var explicitPath = Environment.GetEnvironmentVariable("AGY_CLI_PATH");
            if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
                return explicitPath;

            var exe = OperatingSystem.IsWindows() ? "agy.exe" : "agy";
            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var candidate = Path.Combine(dir.Trim(), exe);
                if (File.Exists(candidate)) return candidate;
            }

            if (OperatingSystem.IsWindows())
            {
                var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin", "agy.exe");
                if (File.Exists(local)) return local;
            }
            else
            {
                var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "agy");
                if (File.Exists(local)) return local;
            }
            return null;
        }

        private static async Task<string> RunAgyUsageAsync()
        {
            var exe = FindAgyCli() ?? throw new LocalizedException("Não encontrei o agy CLI neste PC.");
            var psi = new ProcessStartInfo(exe, "usage --json")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using var proc = Process.Start(psi) ?? throw new LocalizedException("Não encontrei o agy CLI neste PC.");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                throw new LocalizedException("Não consegui ler os limites do Antigravity (agy usage).");
            }
            var output = (await stdoutTask).Trim();
            _ = await stderrTask;
            if (proc.ExitCode != 0 || string.IsNullOrEmpty(output))
                throw new LocalizedException("Não consegui ler os limites do Antigravity (agy usage).");
            return output;
        }

        /// <summary>
        /// Interpreta a saída JSON de `agy usage --json`: cada grupo traz buckets com
        /// window ("5h" / "weekly"), remaining_fraction (0..1) e reset_time. Converte para
        /// percentual usado (0..100), igual ao Claude e ao Codex.
        /// </summary>
        public static AgyPlans ParseAgyUsage(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new AgyPlans(null, null);
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                JsonElement groups;
                if (root.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Object
                    && cmd.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                    && data.TryGetProperty("groups", out var g) && g.ValueKind == JsonValueKind.Array)
                {
                    groups = g;
                }
                else if (root.TryGetProperty("groups", out var direct) && direct.ValueKind == JsonValueKind.Array)
                {
                    groups = direct;
                }
                else
                {
                    return new AgyPlans(null, null);
                }

                Plan? gemini = null;
                Plan? thirdParty = null;

                foreach (var group in groups.EnumerateArray())
                {
                    if (group.ValueKind != JsonValueKind.Object) continue;
                    if (!group.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array) continue;

                    var groupName = group.TryGetProperty("name", out var gn) && gn.ValueKind == JsonValueKind.String
                        ? gn.GetString() ?? "" : "";
                    Window? session = null;
                    Window? week = null;
                    var hasGeminiId = false;
                    var hasThirdPartyId = false;

                    foreach (var b in buckets.EnumerateArray())
                    {
                        if (b.ValueKind != JsonValueKind.Object) continue;
                        if (!b.TryGetProperty("remaining_fraction", out var rf) || rf.ValueKind != JsonValueKind.Number) continue;
                        var used = Math.Clamp((1.0 - rf.GetDouble()) * 100.0, 0.0, 100.0);
                        DateTimeOffset? resets = b.TryGetProperty("reset_time", out var rt) && rt.ValueKind == JsonValueKind.String
                            && DateTimeOffset.TryParse(rt.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                            ? at : null;

                        var id = b.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String ? idEl.GetString() ?? "" : "";
                        var window = b.TryGetProperty("window", out var wEl) && wEl.ValueKind == JsonValueKind.String ? wEl.GetString() ?? "" : "";
                        if (id.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase)) hasGeminiId = true;
                        if (id.StartsWith("3p-", StringComparison.OrdinalIgnoreCase)) hasThirdPartyId = true;

                        if (window.Equals("5h", StringComparison.OrdinalIgnoreCase) || id.EndsWith("-5h", StringComparison.OrdinalIgnoreCase))
                            session = new Window(used, resets);
                        else if (window.Equals("weekly", StringComparison.OrdinalIgnoreCase) || id.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase))
                            week = new Window(used, resets);
                    }

                    if (session == null && week == null) continue;
                    var plan = new Plan(session, week);
                    if (hasGeminiId || groupName.Contains("gemini", StringComparison.OrdinalIgnoreCase))
                        gemini ??= plan;
                    else if (hasThirdPartyId || groupName.Contains("claude", StringComparison.OrdinalIgnoreCase) || groupName.Contains("gpt", StringComparison.OrdinalIgnoreCase))
                        thirdParty ??= plan;
                    else
                        thirdParty ??= plan;
                }

                return new AgyPlans(gemini, thirdParty);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                return new AgyPlans(null, null);
            }
        }

        // ---- Gateways próprios (LiteLLM e FreeLLMAPI) ----

        private readonly object _gatewayGate = new();

        private static string GatewayKeysPath => Path.Combine(AppPaths.LocalDir, "ai-usage-keys.json");

        private static string DisplayName(string provider) => provider == FreeLlmApi ? "FreeLLMAPI" : "LiteLLM";

        private static bool IsGateway(string provider) => provider == LiteLlm || provider == FreeLlmApi;

        /// <summary>Chave do gateway: a cadastrada neste PC (arquivo cifrado) ou a variável de ambiente.</summary>
        public string? GatewayKey(string provider)
        {
            lock (_gatewayGate)
            {
                var saved = LoadGatewayKeys();
                if (saved.TryGetValue(provider, out var k) && !string.IsNullOrWhiteSpace(k)) return k.Trim();
            }
            var env = provider == FreeLlmApi ? "FREELLMAPI_API_KEY" : "LITELLM_API_KEY";
            var fromEnv = Environment.GetEnvironmentVariable(env);
            return string.IsNullOrWhiteSpace(fromEnv) ? null : fromEnv.Trim();
        }

        public bool HasGatewayKey(string provider) => IsGateway(provider) && GatewayKey(provider) != null;

        /// <summary>Salva (ou apaga, com chave vazia) a chave do gateway — só o PC guarda isso, cifrado.</summary>
        public void SaveGatewayKey(string provider, string? key)
        {
            if (!IsGateway(provider)) return;
            lock (_gatewayGate)
            {
                var saved = LoadGatewayKeys();
                if (string.IsNullOrWhiteSpace(key)) saved.Remove(provider);
                else saved[provider] = key.Trim();
                SecretFile.WriteAllText(GatewayKeysPath, JsonSerializer.Serialize(saved));
            }
        }

        private Dictionary<string, string> LoadGatewayKeys()
        {
            // Chamado sempre com _gatewayGate segurando a trava.
            try
            {
                if (!File.Exists(GatewayKeysPath)) return new Dictionary<string, string>();
                return JsonSerializer.Deserialize<Dictionary<string, string>>(SecretFile.ReadAllText(GatewayKeysPath))
                    ?? new Dictionary<string, string>();
            }
            catch { return new Dictionary<string, string>(); }
        }

        /// <summary>Endereço do gateway: o do botão, a variável de ambiente, ou o padrão local.</summary>
        private static string GatewayUrl(string provider, string url)
        {
            var chosen = !string.IsNullOrWhiteSpace(url) ? url.Trim()
                : Environment.GetEnvironmentVariable(provider == FreeLlmApi ? "FREELLMAPI_BASE_URL" : "LITELLM_BASE_URL");
            if (string.IsNullOrWhiteSpace(chosen))
                chosen = provider == FreeLlmApi ? "http://localhost:3001" : "http://localhost:4000";
            chosen = chosen.Trim().TrimEnd('/');
            if (!Uri.TryCreate(chosen, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new LocalizedException("O endereço do gateway não é válido.");
            return chosen;
        }

        public async Task<Budget> BudgetAsync(string url = "") =>
            ParseLitellmBudget(await FetchGatewayAsync(LiteLlm, GatewayUrl(LiteLlm, url), "/key/info"));

        public async Task<MonthUsage> MonthAsync(string url = "") =>
            ParseFreellmApiUsage(await FetchGatewayAsync(FreeLlmApi, GatewayUrl(FreeLlmApi, url), "/v1/usage"));

        private async Task<string> FetchGatewayAsync(string provider, string baseUrl, string path)
        {
            var name = DisplayName(provider);
            var key = GatewayKey(provider)
                ?? throw new LocalizedException("Cadastre a chave do {name} neste PC para ver o uso.", ("name", name));
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + path);
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            req.Headers.UserAgent.ParseAdd("DroidDeck");
            HttpResponseMessage resp;
            try { resp = await client.SendAsync(req); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                throw new LocalizedException("{name} não respondeu.", ("name", name));
            }
            using (resp)
            {
                if (resp.StatusCode == HttpStatusCode.Unauthorized)
                    throw new LocalizedException("{name} recusou a chave cadastrada.", ("name", name));
                if (resp.StatusCode == HttpStatusCode.Forbidden)
                    // Chave virtual do LiteLLM válida, mas sem permissão nesta rota
                    // puramente de gestão (ex.: /key/info): só llm_api_routes liberadas.
                    throw new LocalizedException("{name} recusou esta consulta para a chave cadastrada. Use uma chave com acesso de gestão ou libere a rota no gateway.", ("name", name));
                if (!resp.IsSuccessStatusCode)
                    throw new LocalizedException("{name} não respondeu ({code}).", ("name", name), ("code", (int)resp.StatusCode));
                return await resp.Content.ReadAsStringAsync();
            }
        }

        /// <summary>Resposta do /key/info do LiteLLM: info.spend/max_budget/budget_reset_at (a raiz, nas versões antigas).</summary>
        public static Budget ParseLitellmBudget(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var info = root.TryGetProperty("info", out var i) && i.ValueKind == JsonValueKind.Object ? i : root;
            double Num(string k) => info.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : 0;
            double? max = info.TryGetProperty("max_budget", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetDouble(out var md) && md > 0 ? md : null;
            DateTimeOffset? resets = null;
            if (info.TryGetProperty("budget_reset_at", out var r) && r.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                resets = at;
            return new Budget(Num("spend"), max, resets);
        }

        /// <summary>Resposta do /v1/usage do FreeLLMAPI: totais do mês e tetos por chave em byKey.</summary>
        public static MonthUsage ParseFreellmApiUsage(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            long Num(string k) => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
            DateTimeOffset? resets = root.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

            double? Percent(string capField, long total)
            {
                if (!root.TryGetProperty("byKey", out var byKey) || byKey.ValueKind != JsonValueKind.Array) return null;
                long sumCaps = 0;
                foreach (var key in byKey.EnumerateArray())
                {
                    // Uma chave sem teto (null) deixa o pool inteiro sem porcentagem.
                    if (!key.TryGetProperty(capField, out var cap) || cap.ValueKind != JsonValueKind.Number) return null;
                    sumCaps += cap.TryGetInt64(out var cn) ? cn : (long)cap.GetDouble();
                }
                return sumCaps > 0 ? total * 100.0 / sumCaps : null;
            }

            return new MonthUsage(Num("tokens"), Num("requests"),
                Percent("tokenCap", Num("tokens")), Percent("requestCap", Num("requests")), resets);
        }

        // ---- Tokens ----

        public async Task<Tokens> TokensAsync(string provider, string url = "")
        {
            // FreeLLMAPI não tem hoje/semana: o "tokens" dele é o acumulado do mês
            // (Today = tokens no mês, Week = requisições no mês, só para reaproveitar o tipo).
            if (provider == FreeLlmApi)
            {
                var m = await MonthAsync(url);
                return new Tokens(m.Tokens, m.Requests);
            }
            if (provider == LiteLlm)
                throw new LocalizedException("O LiteLLM não mostra tokens; mostre os limites.");

            return await Task.Run(() =>
            {
                if (provider == Opencode) return Sum(OpencodeEntries(), DateTimeOffset.Now);
                var entries = provider switch
                {
                    Codex => _codexLogs.Entries(Path.Combine(CodexDir, "sessions")),
                    Agy => _agyLogs.Entries(Path.Combine(AgyDir, "brain")),
                    _ => _claudeLogs.Entries(Path.Combine(ClaudeDir, "projects")),
                };
                return Sum(entries, DateTimeOffset.Now);
            });
        }

        /// <summary>Uma ferramenta resolvida do botão multi-provider: modo efetivo, linhas ou o erro dela.</summary>
        public record AiSection(string Provider, string Mode, IReadOnlyList<InfoService.InfoRow> Rows, L.Text? Error = null);

        /// <summary>
        /// Provedores do botão: a lista "providers" (csv) manda; sem ela vale o "provider" único
        /// de perfis antigos. Desconhecidos são ignorados, duplicados removidos; nada válido cai
        /// no Claude, o padrão.
        /// </summary>
        public static List<string> ProvidersOf(string? providers, string? provider)
        {
            string[] known = { Claude, Codex, Opencode, Agy, LiteLlm, FreeLlmApi };
            var list = new List<string>();
            foreach (var p in (providers ?? "").Split(','))
            {
                var name = p.Trim().ToLowerInvariant();
                if (name.Length > 0 && known.Contains(name) && !list.Contains(name)) list.Add(name);
            }
            if (list.Count == 0)
            {
                var single = (provider ?? "").Trim().ToLowerInvariant();
                list.Add(known.Contains(single) ? single : Claude);
            }
            return list;
        }

        /// <summary>Modo efetivo de um provedor: OpenCode é sempre tokens; LiteLLM segue o
        /// próprio parâmetro (litellm_show), não o "show" dos demais.</summary>
        private static string ModeOf(string provider, string show, string liteLlmShow = "") =>
            provider == LiteLlm ? LiteLlmMode(liteLlmShow)
            : provider == Opencode || show == "tokens" ? "tokens"
            : "plan";

        /// <summary>LiteLLM: "usage" (padrão, e valor de perfis antigos/inválidos) mostra só
        /// o gasto; "budget" mostra o gasto contra o teto, com barra quando há teto.</summary>
        public static string LiteLlmMode(string? liteLlmShow) =>
            string.Equals(liteLlmShow?.Trim(), "budget", StringComparison.OrdinalIgnoreCase) ? "budget" : "usage";

        /// <summary>
        /// Resolve cada provedor do botão. O erro localizado de um não derruba os outros: vira o
        /// Error da seção dele (num botão de um provedor só, quem chama relança — ver InfoService).
        /// </summary>
        public async Task<List<AiSection>> SectionsAsync(IReadOnlyList<string> providers, string show,
            string liteLlmUrl = "", string freeLlmApiUrl = "", string liteLlmShow = "", string agyGroup = "")
        {
            var sections = new List<AiSection>();
            foreach (var provider in providers)
            {
                try { sections.Add(await OneSectionAsync(provider, show, liteLlmUrl, freeLlmApiUrl, liteLlmShow, agyGroup)); }
                catch (LocalizedException ex)
                {
                    sections.Add(new AiSection(provider, ModeOf(provider, show, liteLlmShow),
                        Array.Empty<InfoService.InfoRow>(), ex.Text));
                }
            }
            return sections;
        }

        private async Task<AiSection> OneSectionAsync(string provider, string show, string liteLlmUrl, string freeLlmApiUrl, string liteLlmShow = "", string agyGroup = "")
        {
            if (provider == LiteLlm)
            {
                var budget = await BudgetAsync(liteLlmUrl);
                var mode = LiteLlmMode(liteLlmShow);
                // "uso": só o gasto, sem barra nem teto. "orçamento": gasto contra o teto.
                return new AiSection(provider, mode, new List<InfoService.InfoRow>
                {
                    new() { Key = mode == "budget" ? "budget" : "usage",
                        Percent = mode == "budget" && budget.Max is > 0 ? Math.Round(budget.Spend / budget.Max.Value * 100) : null,
                        Text = "$" + budget.Spend.ToString("0.00", CultureInfo.InvariantCulture), ResetsAt = budget.ResetsAt },
                });
            }
            if (provider == FreeLlmApi)
            {
                var month = await MonthAsync(freeLlmApiUrl);
                var rows = new List<InfoService.InfoRow>
                {
                    new() { Key = "month_tokens", Count = month.Tokens, ResetsAt = month.ResetsAt },
                    new() { Key = "month_requests", Count = month.Requests, ResetsAt = month.ResetsAt },
                };
                if (show != "tokens")
                {
                    rows[0].Percent = month.TokensPercent is { } tp ? Math.Round(tp) : null;
                    rows[1].Percent = month.RequestsPercent is { } rp ? Math.Round(rp) : null;
                }
                return new AiSection(provider, ModeOf(provider, show, liteLlmShow), rows);
            }
            if (show == "tokens" || provider == Opencode)
            {
                var t = await TokensAsync(provider);
                return new AiSection(provider, "tokens", new List<InfoService.InfoRow>
                {
                    new() { Key = "today", Count = t.Today },
                    new() { Key = "week_tokens", Count = t.Week },
                });
            }
            if (provider == Agy)
            {
                var plans = await AgyPlansAsync();
                var agyRows = BuildAgyPlanRows(plans, agyGroup);
                if (agyRows.Count == 0)
                    throw new LocalizedException("Não consegui ler os limites do Antigravity (agy usage).");
                return new AiSection(provider, "plan", agyRows);
            }
            var plan = await PlanAsync(provider);
            var planRows = new List<InfoService.InfoRow>();
            if (plan.Session != null)
                planRows.Add(new InfoService.InfoRow { Key = "session", Percent = Math.Round(plan.Session.Percent), ResetsAt = plan.Session.ResetsAt });
            if (plan.Week != null)
                planRows.Add(new InfoService.InfoRow { Key = "week", Percent = Math.Round(plan.Week.Percent), ResetsAt = plan.Week.ResetsAt });
            return new AiSection(provider, "plan", planRows);
        }

        /// <summary>Monta as linhas de barra de cota do Antigravity para Gemini, Claude/GPT ou ambos.</summary>
        public static List<InfoService.InfoRow> BuildAgyPlanRows(AgyPlans plans, string? group)
        {
            var rows = new List<InfoService.InfoRow>();
            void Add(Plan? p, string sessionKey, string weekKey)
            {
                if (p == null) return;
                if (p.Session != null)
                    rows.Add(new InfoService.InfoRow { Key = sessionKey, Percent = Math.Round(p.Session.Percent), ResetsAt = p.Session.ResetsAt });
                if (p.Week != null)
                    rows.Add(new InfoService.InfoRow { Key = weekKey, Percent = Math.Round(p.Week.Percent), ResetsAt = p.Week.ResetsAt });
            }

            switch (AgyGroupOf(group))
            {
                case "both":
                    Add(plans.Gemini, "agy_gemini_session", "agy_gemini_week");
                    Add(plans.ThirdParty, "agy_3p_session", "agy_3p_week");
                    break;
                case "third_party":
                    Add(plans.ThirdParty ?? plans.Gemini, "session", "week");
                    break;
                default:
                    Add(plans.Gemini ?? plans.ThirdParty, "session", "week");
                    break;
            }
            return rows;
        }

        /// <summary>
        /// Tokens do OpenCode: mensagens assistant do SQLite dele, só leitura — o OpenCode
        /// mantém o banco aberto em WAL, então leitor nunca bloqueia a escrita dele. O schema
        /// 2.5+ trocou message(data.role/tokens) por session_message(type='assistant',
        /// data.tokens sem role); versões antigas seguem na tabela message.
        /// </summary>
        private List<Entry> OpencodeEntries()
        {
            var path = OpencodeDbPath;
            if (!File.Exists(path))
                throw new LocalizedException("Sem registros do OpenCode neste PC.");
            var since = DateTimeOffset.UtcNow.Subtract(Keep).ToUnixTimeMilliseconds();
            var entries = new List<Entry>();
            try
            {
                using var con = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
                con.Open();
                using (var pragma = con.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA query_only = ON";
                    pragma.ExecuteNonQuery();
                }
                string? table = null;
                using (var probe = con.CreateCommand())
                {
                    probe.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table','view') AND name IN ('session_message','message')";
                    using var r = probe.ExecuteReader();
                    var names = new HashSet<string>();
                    while (r.Read()) names.Add(r.GetString(0));
                    if (names.Contains("session_message")) table = "session_message";
                    else if (names.Contains("message")) table = "message";
                }
                if (table == null)
                    throw new LocalizedException("Não consegui ler os registros do OpenCode neste PC.");
                using var cmd = con.CreateCommand();
                cmd.CommandText = table == "session_message"
                    ? "SELECT time_created, id, data FROM session_message WHERE type = 'assistant' AND time_created >= $since ORDER BY time_created"
                    : "SELECT time_created, id, data FROM message WHERE time_created >= $since ORDER BY time_created";
                cmd.Parameters.AddWithValue("$since", since);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    Entry? e;
                    try { e = ParseOpencodeLine(reader.GetInt64(0), reader.GetString(2), reader.GetString(1), table == "session_message"); }
                    catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { continue; }
                    if (e != null) entries.Add(e);
                }
            }
            catch (SqliteException)
            {
                // A mensagem do SQLite pode trazer o caminho do banco; o botão mostra texto localizado.
                throw new LocalizedException("Não consegui ler os registros do OpenCode neste PC.");
            }
            return entries;
        }

        /// <summary>Hoje (desde a meia-noite local) e os últimos 7 dias, contando hoje.</summary>
        public static Tokens Sum(IEnumerable<Entry> entries, DateTimeOffset now)
        {
            var today = new DateTimeOffset(now.Date, now.Offset);
            var week = today.AddDays(-6);
            long t = 0, w = 0;
            foreach (var e in entries)
            {
                if (e.At >= week && e.At <= now.AddMinutes(5)) w += e.Tokens;
                if (e.At >= today && e.At <= now.AddMinutes(5)) t += e.Tokens;
            }
            return new Tokens(t, w);
        }

        /// <summary>
        /// Uma linha do Claude Code com "usage". A mesma resposta aparece em várias linhas (uma por
        /// bloco), então o id da mensagem evita contar duas vezes. Conta entrada, saída e cache.
        /// </summary>
        public static Entry? ParseClaudeLine(string line)
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return null;
            if (!msg.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("timestamp", out var ts) || !DateTimeOffset.TryParse(ts.GetString(),
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
            long Num(string k) => u.TryGetProperty(k, out var v) && v.TryGetInt64(out var n) ? n : 0;
            var tokens = Num("input_tokens") + Num("output_tokens")
                + Num("cache_creation_input_tokens") + Num("cache_read_input_tokens");
            var id = msg.TryGetProperty("id", out var i) ? i.GetString() : null;
            if (root.TryGetProperty("requestId", out var rq)) id += "|" + rq.GetString();
            return new Entry(at, tokens, id);
        }

        /// <summary>
        /// Evento token_count do Codex: last_token_usage é o gasto daquela chamada; rate_limits traz a
        /// janela primária (5 h) e a secundária (semana), com resets_at (segundos Unix) ou
        /// resets_in_seconds nas versões antigas.
        /// </summary>
        public static Entry? ParseCodexLine(string line)
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return null;
            if (!p.TryGetProperty("type", out var type) || type.GetString() != "token_count") return null;
            if (!root.TryGetProperty("timestamp", out var ts) || !DateTimeOffset.TryParse(ts.GetString(),
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;

            long tokens = 0;
            if (p.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("last_token_usage", out var last) && last.ValueKind == JsonValueKind.Object)
            {
                if (last.TryGetProperty("total_tokens", out var tt) && tt.TryGetInt64(out var n)) tokens = n;
                else
                {
                    long Num(string k) => last.TryGetProperty(k, out var v) && v.TryGetInt64(out var x) ? x : 0;
                    tokens = Num("input_tokens") + Num("output_tokens");
                }
            }

            Plan? plan = null;
            if (p.TryGetProperty("rate_limits", out var rl) && rl.ValueKind == JsonValueKind.Object)
            {
                Window? Read(string name)
                {
                    if (!rl.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
                    if (!w.TryGetProperty("used_percent", out var u) || u.ValueKind != JsonValueKind.Number) return null;
                    DateTimeOffset? resets = null;
                    if (w.TryGetProperty("resets_at", out var r) && r.TryGetInt64(out var unix))
                        resets = DateTimeOffset.FromUnixTimeSeconds(unix);
                    else if (w.TryGetProperty("resets_in_seconds", out var s) && s.TryGetInt64(out var secs))
                        resets = at.AddSeconds(secs);
                    return new Window(u.GetDouble(), resets);
                }
                var primary = Read("primary");
                var secondary = Read("secondary");
                if (primary != null || secondary != null) plan = new Plan(primary, secondary);
            }
            return new Entry(at, tokens, null, plan);
        }

        /// <summary>
        /// Mensagem assistant do OpenCode (coluna data, tempo em milissegundos):
        /// tokens.total quando vem preenchido; senão entrada + saída + reasoning + cache. Turno
        /// ainda em andamento vem zerado e soma 0. No schema antigo a linha traz
        /// role="assistant"; no 2.5+ (session_message) o tipo é a coluna type e o data das
        /// mensagens assistant não traz role — por isso o parâmetro v2Message dispensa o role.
        /// </summary>
        public static Entry? ParseOpencodeLine(long createdMs, string data, string? id = null, bool v2Message = false)
        {
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (!v2Message && (!root.TryGetProperty("role", out var role) || role.GetString() != "assistant")) return null;

            long tokens = 0;
            if (root.TryGetProperty("tokens", out var t) && t.ValueKind == JsonValueKind.Object)
            {
                long Num(string k) => t.TryGetProperty(k, out var v) && v.TryGetInt64(out var n) ? n : 0;
                var total = Num("total");
                if (total > 0)
                {
                    tokens = total;
                }
                else
                {
                    long cacheRead = 0, cacheWrite = 0;
                    if (t.TryGetProperty("cache", out var c) && c.ValueKind == JsonValueKind.Object)
                    {
                        cacheRead = c.TryGetProperty("read", out var r) && r.TryGetInt64(out var rn) ? rn : 0;
                        cacheWrite = c.TryGetProperty("write", out var w) && w.TryGetInt64(out var wn) ? wn : 0;
                    }
                    tokens = Num("input") + Num("output") + Num("reasoning") + cacheRead + cacheWrite;
                }
            }

            var atMs = createdMs;
            if (atMs <= 0 && root.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Object
                && time.TryGetProperty("created", out var tc) && tc.TryGetInt64(out var cms))
                atMs = cms;
            if (atMs <= 0) return null;
            return new Entry(DateTimeOffset.FromUnixTimeMilliseconds(atMs), tokens, id);
        }

        /// <summary>
        /// Turno PLANNER_RESPONSE no transcript.jsonl do agy CLI (Google Antigravity):
        /// step_index evita contar duas vezes, created_at dá a data e soma entrada, saída,
        /// cache e thinking quando presentes.
        /// </summary>
        public static Entry? ParseAgyLine(string line)
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "PLANNER_RESPONSE") return null;
            if (!root.TryGetProperty("created_at", out var ts) || !DateTimeOffset.TryParse(ts.GetString(),
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
            long Num(string k) => root.TryGetProperty(k, out var v) && v.TryGetInt64(out var n) ? n : 0;
            var tokens = Num("input_tokens") + Num("output_tokens")
                + Num("cache_read_tokens") + Num("cache_creation_tokens") + Num("thinking_tokens");
            string? id = null;
            if (root.TryGetProperty("step_index", out var si))
            {
                if (si.ValueKind == JsonValueKind.Number && si.TryGetInt64(out var n))
                    id = n.ToString(CultureInfo.InvariantCulture);
                else if (si.ValueKind == JsonValueKind.String)
                    id = si.GetString();
            }
            return new Entry(at, tokens, id);
        }

        /// <summary>
        /// Lê os .jsonl recentes de uma pasta aos poucos: guarda até onde leu cada arquivo e só
        /// processa o que foi acrescentado. Linhas sem o marcador nem são interpretadas.
        /// </summary>
        public sealed class LogScanner
        {
            private readonly Func<string, Entry?> _parse;
            private readonly string _marker;
            private readonly string _filePattern;
            private readonly object _gate = new();
            private readonly Dictionary<string, FileState> _files = new(StringComparer.OrdinalIgnoreCase);

            private sealed class FileState
            {
                public long Offset;
                public readonly List<Entry> Entries = new();
                public readonly HashSet<string> Ids = new();
            }

            public LogScanner(Func<string, Entry?> parse, string marker, string filePattern = "*.jsonl")
            {
                _parse = parse;
                _marker = marker;
                _filePattern = filePattern;
            }

            public List<Entry> Entries(string dir)
            {
                lock (_gate)
                {
                    Scan(dir);
                    var cutoff = DateTimeOffset.UtcNow - Keep;
                    return _files.Values.SelectMany(f => f.Entries).Where(e => e.At >= cutoff).ToList();
                }
            }

            public Plan? LatestPlan(string dir)
            {
                lock (_gate)
                {
                    Scan(dir);
                    return _files.Values.SelectMany(f => f.Entries)
                        .Where(e => e.Plan != null)
                        .OrderByDescending(e => e.At)
                        .Select(e => e.Plan)
                        .FirstOrDefault();
                }
            }

            private void Scan(string dir)
            {
                if (!Directory.Exists(dir)) return;
                var since = DateTime.UtcNow - Keep;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in Directory.EnumerateFiles(dir, _filePattern, SearchOption.AllDirectories))
                {
                    FileInfo fi;
                    try { fi = new FileInfo(path); }
                    catch { continue; }
                    if (fi.LastWriteTimeUtc < since) continue;
                    seen.Add(path);
                    if (!_files.TryGetValue(path, out var st)) _files[path] = st = new FileState();
                    if (fi.Length < st.Offset)
                    {
                        // Arquivo reescrito: começa de novo.
                        st.Offset = 0;
                        st.Entries.Clear();
                        st.Ids.Clear();
                    }
                    if (fi.Length == st.Offset) continue;
                    try { ReadFrom(path, st); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                foreach (var gone in _files.Keys.Where(k => !seen.Contains(k)).ToList())
                    _files.Remove(gone);
            }

            private void ReadFrom(string path, FileState st)
            {
                // O Claude Code e o Codex continuam escrevendo enquanto lemos; um registro passa
                // de centenas de MB, então vai em pedaços e só linhas completas contam.
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                fs.Seek(st.Offset, SeekOrigin.Begin);
                var marker = Encoding.UTF8.GetBytes(_marker);
                var chunk = new byte[1 << 20];
                var line = new MemoryStream();
                int n;
                while ((n = fs.Read(chunk, 0, chunk.Length)) > 0)
                {
                    var start = 0;
                    for (var i = 0; i < n; i++)
                    {
                        if (chunk[i] != (byte)'\n') continue;
                        line.Write(chunk, start, i - start);
                        st.Offset += line.Length + 1;
                        Handle(line, marker, st);
                        line.SetLength(0);
                        start = i + 1;
                    }
                    line.Write(chunk, start, n - start);
                }
            }

            private void Handle(MemoryStream line, byte[] marker, FileState st)
            {
                var bytes = new ReadOnlySpan<byte>(line.GetBuffer(), 0, (int)line.Length);
                if (bytes.IndexOf(marker) < 0) return;
                Entry? e;
                try { e = _parse(Encoding.UTF8.GetString(bytes)); }
                catch (JsonException) { return; }
                catch (FormatException) { return; }
                catch (InvalidOperationException) { return; }
                if (e == null) return;
                if (e.Id != null && !st.Ids.Add(e.Id)) return;
                st.Entries.Add(e);
            }
        }
    }
}
