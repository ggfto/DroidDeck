using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DroidDeck.Hubs;
using DroidDeck.Integrations;
using DroidDeck.Lib;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace DroidDeck.Services
{
    /// <summary>
    /// Variaveis personalizadas do usuario (persistidas em variables.json) + resolucao de
    /// expressoes $(nome) com variaveis do sistema e das integracoes ao vivo.
    /// </summary>
    public class VariableService
    {
        public const string Event = "ReceiveVariablesState";

        private static readonly Regex PlaceholderRegex = new(@"\$\(([A-Za-z0-9_.-]+)\)", RegexOptions.Compiled);

        private readonly ILogger<VariableService> _logger;
        private readonly IHubContext<DeckHub>? _hub;
        private readonly object _lock = new();
        private readonly Dictionary<string, string> _values;

        /// Disparado quando uma variavel customizada e alterada (valor) ou apagada (null).
        public event Action<string, string?>? VariableChanged;

        public VariableService(ILogger<VariableService> logger, IHubContext<DeckHub>? hub = null)
        {
            _logger = logger;
            _hub = hub;
            _values = Load();
        }

        private static string FilePath => Path.Combine(AppPaths.RoamingDir, "variables.json");

        public static string NormalizeName(string? name) =>
            (name ?? "").Trim().TrimStart('$', '(').TrimEnd(')');

        public string? Get(string name)
        {
            var k = NormalizeName(name);
            if (k.Length == 0) return null;
            lock (_lock) return _values.TryGetValue(k, out var v) ? v : null;
        }

        public Dictionary<string, string> GetAll()
        {
            lock (_lock) return new Dictionary<string, string>(_values, StringComparer.OrdinalIgnoreCase);
        }

        public object GetState() => new { values = GetAll() };

        public string Set(string name, string value)
        {
            var k = NormalizeName(name);
            if (k.Length == 0) throw new LocalizedException("Informe o nome da variável.");
            lock (_lock)
            {
                _values[k] = value ?? "";
                Save();
            }
            _ = BroadcastAsync();
            VariableChanged?.Invoke(k, value ?? "");
            return value ?? "";
        }

        public string Increment(string name, double delta)
        {
            var k = NormalizeName(name);
            if (k.Length == 0) throw new LocalizedException("Informe o nome da variável.");
            string next;
            lock (_lock)
            {
                var cur = _values.TryGetValue(k, out var raw) &&
                          double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : 0;
                var sum = cur + delta;
                next = Math.Abs(sum - Math.Round(sum)) < 1e-9
                    ? ((long)Math.Round(sum)).ToString(CultureInfo.InvariantCulture)
                    : sum.ToString("0.###", CultureInfo.InvariantCulture);
                _values[k] = next;
                Save();
            }
            _ = BroadcastAsync();
            VariableChanged?.Invoke(k, next);
            return next;
        }

        public string Toggle(string name)
        {
            var k = NormalizeName(name);
            if (k.Length == 0) throw new LocalizedException("Informe o nome da variável.");
            string next;
            lock (_lock)
            {
                var isTrue = _values.TryGetValue(k, out var raw) &&
                             (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "1");
                next = isTrue ? "false" : "true";
                _values[k] = next;
                Save();
            }
            _ = BroadcastAsync();
            VariableChanged?.Invoke(k, next);
            return next;
        }

        public string Append(string name, string text)
        {
            var k = NormalizeName(name);
            if (k.Length == 0) throw new LocalizedException("Informe o nome da variável.");
            string next;
            lock (_lock)
            {
                var cur = _values.TryGetValue(k, out var raw) ? raw : "";
                next = cur + (text ?? "");
                _values[k] = next;
                Save();
            }
            _ = BroadcastAsync();
            VariableChanged?.Invoke(k, next);
            return next;
        }

        public bool Delete(string name)
        {
            var k = NormalizeName(name);
            if (k.Length == 0) return false;
            bool removed;
            lock (_lock)
            {
                removed = _values.Remove(k);
                if (removed) Save();
            }
            if (removed)
            {
                _ = BroadcastAsync();
                VariableChanged?.Invoke(k, null);
            }
            return removed;
        }

        /// <summary>
        /// Substitui $(nome) no texto usando variaveis customizadas e valores ao vivo do sistema
        /// e das integracoes. Chaves desconhecidas ficam intactas.
        /// </summary>
        public string Resolve(string? template, IServiceProvider? services = null)
        {
            if (string.IsNullOrEmpty(template) || !template.Contains("$(", StringComparison.Ordinal))
                return template ?? "";

            return PlaceholderRegex.Replace(template, m =>
            {
                var key = m.Groups[1].Value;
                if (TryResolveKey(key, services, out var val))
                    return val;
                return m.Value;
            });
        }

        private bool TryResolveKey(string key, IServiceProvider? services, out string value)
        {
            var customKey = key.StartsWith("var.", StringComparison.OrdinalIgnoreCase) ? key[4..] : key;
            lock (_lock)
            {
                if (_values.TryGetValue(customKey, out var found))
                {
                    value = found;
                    return true;
                }
            }

            switch (key.ToLowerInvariant())
            {
                case "time":
                    value = DateTime.Now.ToString("HH:mm");
                    return true;
                case "time.seconds":
                    value = DateTime.Now.ToString("HH:mm:ss");
                    return true;
                case "date":
                    value = DateTime.Now.ToString("yyyy-MM-dd");
                    return true;
            }

            if (services != null)
            {
                var lower = key.ToLowerInvariant();
                if (lower.StartsWith("obs.") && services.GetService(typeof(ObsService)) is ObsService obs)
                {
                    if (TryReadProp(obs, lower[4..], out value)) return true;
                }
                else if (lower.StartsWith("discord.") && services.GetService(typeof(DiscordRpcService)) is DiscordRpcService disc)
                {
                    var st = disc.GetStatePayload();
                    if (TryReadProp(st, lower[8..], out value)) return true;
                }
                else if (lower.StartsWith("spotify.") && services.GetService(typeof(SpotifyIntegration)) is SpotifyIntegration sp)
                {
                    var st = sp.GetState();
                    if (TryReadProp(st, lower[8..], out value)) return true;
                }
                else if (lower.StartsWith("teams.") && services.GetService(typeof(TeamsIntegration)) is TeamsIntegration tm)
                {
                    var st = tm.GetState();
                    if (TryReadProp(st, lower[6..], out value)) return true;
                }
                else if (lower.StartsWith("streamlabs.") && services.GetService(typeof(StreamlabsIntegration)) is StreamlabsIntegration sl)
                {
                    var st = sl.GetState();
                    if (TryReadProp(st, lower[11..], out value)) return true;
                }
                else if (lower.StartsWith("slack.") && services.GetService(typeof(SlackIntegration)) is SlackIntegration slack)
                {
                    var st = slack.GetState();
                    if (TryReadProp(st, lower[6..], out value)) return true;
                }
            }

            value = "";
            return false;
        }

        private static bool TryReadProp(object state, string propName, out string value)
        {
            value = "";
            var map = propName switch
            {
                "scene" => new[] { "currentScene", "scene" },
                _ => new[] { propName },
            };
            var props = state.GetType().GetProperties();
            foreach (var candidate in map)
            {
                var p = props.FirstOrDefault(x => string.Equals(x.Name, candidate, StringComparison.OrdinalIgnoreCase));
                if (p == null) continue;
                var raw = p.GetValue(state);
                if (raw == null) { value = ""; return true; }
                value = raw is bool b ? (b ? "true" : "false") : Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "";
                return true;
            }
            return false;
        }

        private async Task BroadcastAsync()
        {
            if (_hub == null) return;
            try { await _hub.Clients.All.SendAsync(Event, GetState()); }
            catch { }
        }

        private Dictionary<string, string> Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath));
                    if (parsed != null)
                        return new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "variables.json ilegivel, iniciando vazio");
            }
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.RoamingDir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_values));
                File.Move(tmp, FilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Falha ao gravar variables.json");
            }
        }
    }
}
