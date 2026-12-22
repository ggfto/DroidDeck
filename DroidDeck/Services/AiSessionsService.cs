using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace DroidDeck.Services
{
    /// <summary>
    /// Uma sessão recente de IA no PC: provedor, id, título, modelo, tokens somados da
    /// sessão, quando foi atualizada por último e se está ativa (turno em andamento no
    /// OpenCode; atividade nos últimos minutos em Claude/Codex). As sessões somem da lista
    /// depois de 14 dias sem uso (ver <see cref="AiSessionsService"/>).
    /// </summary>
    public record AiSession(string Provider, string Id, string? Title, string? Model, long Tokens, DateTimeOffset Updated, string? Cwd, bool Active = false);

    /// <summary>
    /// Sessões recentes das ferramentas de IA instaladas neste PC, para o botão "Uso de IA"
    /// mostrar onde parou cada conversa. Mesma regra do <see cref="AiUsageService"/>: tudo
    /// é lido do disco deste PC (registros do Claude Code e do Codex, banco do OpenCode),
    /// nada sai para a rede e nenhuma fonte com problema derruba as outras — fonte que
    /// falhou vira lista vazia dela.
    /// </summary>
    public class AiSessionsService
    {
        private static readonly TimeSpan Keep = TimeSpan.FromDays(14);
        private static readonly TimeSpan ActiveWindow = TimeSpan.FromMinutes(3);
        private const int MaxScanPerSource = 40;
        private const int MaxSessions = 8;
        private const int OpencodeLimit = 8;

        /// <summary>
        /// As sessões mais recentes das três ferramentas, da mais nova para a mais antiga.
        /// Nunca lança: cada fonte é lida isolada e a que falhar entra vazia.
        /// </summary>
        public async Task<List<AiSession>> SessionsAsync(string? provider = null)
        {
            return await Task.Run(() =>
            {
                var only = provider?.Trim().ToLowerInvariant();
                var all = new List<AiSession>();
                if (only is null or "" or AiUsageService.Claude) all.AddRange(Safe(ClaudeSessions));
                if (only is null or "" or AiUsageService.Codex) all.AddRange(Safe(CodexSessions));
                if (only is null or "" or AiUsageService.Opencode) all.AddRange(Safe(OpencodeSessions));
                if (only is null or "" or AiUsageService.Agy) all.AddRange(Safe(AgySessions));
                return all.OrderByDescending(s => s.Updated).Take(MaxSessions).ToList();
            });
        }

        /// <summary>Atividade recente o bastante para a sessão ser considerada ativa (Claude/Codex).</summary>
        private static bool IsRecent(DateTimeOffset updated) => DateTimeOffset.UtcNow - updated < ActiveWindow;

        private static List<AiSession> Safe(Func<List<AiSession>> read)
        {
            try { return read(); }
            catch { return new List<AiSession>(); }
        }

        // ---- Claude Code: ~/.claude/projects/*/*.jsonl (CLAUDE_CONFIG_DIR manda na pasta) ----

        private static List<AiSession> ClaudeSessions()
        {
            var projects = Path.Combine(AiUsageService.ClaudeDir, "projects");
            var sessions = new List<AiSession>();
            foreach (var file in RecentClaudeFiles(projects))
            {
                var session = ReadClaudeSession(file);
                if (session != null) sessions.Add(session);
            }
            return sessions;
        }

        private static List<FileInfo> RecentClaudeFiles(string projects)
        {
            if (!Directory.Exists(projects)) return new List<FileInfo>();
            var cutoff = DateTime.UtcNow - Keep;
            var files = new List<FileInfo>();
            // Um arquivo por sessão na pasta do projeto; a pasta raiz entra junto porque
            // nem toda instalação separa por projeto (e ajuda quem monta um fixture).
            var dirs = new List<string> { projects };
            try { dirs.AddRange(Directory.EnumerateDirectories(projects)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            foreach (var dir in dirs)
            {
                try
                {
                    foreach (var path in Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.TopDirectoryOnly))
                    {
                        FileInfo fi;
                        try { fi = new FileInfo(path); }
                        catch { continue; }
                        if (fi.LastWriteTimeUtc >= cutoff) files.Add(fi);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return files.OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxScanPerSource).ToList();
        }

        private static AiSession? ReadClaudeSession(FileInfo file)
        {
            var id = Path.GetFileNameWithoutExtension(file.Name);
            string? cwd = null;
            string? model = null;
            long tokens = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var line in ReadLines(file.FullName))
                {
                    if (cwd == null && line.Contains("\"cwd\"")) cwd = ExtractCwd(line);
                    if (line.Contains("\"model\"")) model = ExtractClaudeModel(line) ?? model;
                    if (!line.Contains("\"usage\"")) continue;
                    AiUsageService.Entry? entry;
                    try { entry = AiUsageService.ParseClaudeLine(line); }
                    catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { continue; }
                    if (entry == null) continue;
                    // A mesma resposta aparece em várias linhas: o LogScanner desduplica pelo
                    // id da mensagem (message.id + requestId), aqui é a mesma conta.
                    if (entry.Id != null && !seen.Add(entry.Id)) continue;
                    tokens += entry.Tokens;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            var updated = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
            return new AiSession(AiUsageService.Claude, id, TitleFromCwd(cwd, id), model, tokens,
                updated, cwd, IsRecent(updated));
        }

        /// <summary>"model" da mensagem da linha do Claude Code (message.model; a raiz, por garantia).</summary>
        public static string? ExtractClaudeModel(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object
                    && msg.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String
                    && m.GetString() is { Length: > 0 } model)
                    return model;
                if (root.TryGetProperty("model", out var rm) && rm.ValueKind == JsonValueKind.String
                    && rm.GetString() is { Length: > 0 } rootModel)
                    return rootModel;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { }
            return null;
        }

        // ---- Codex: ~/.codex/sessions/**/*.jsonl (CODEX_HOME manda na pasta) ----

        private static List<AiSession> CodexSessions()
        {
            var dir = Path.Combine(AiUsageService.CodexDir, "sessions");
            var sessions = new List<AiSession>();
            foreach (var file in RecentFiles(dir))
            {
                var session = ReadCodexSession(file);
                if (session != null) sessions.Add(session);
            }
            return sessions;
        }

        private static AiSession? ReadCodexSession(FileInfo file)
        {
            var fallbackId = Path.GetFileNameWithoutExtension(file.Name);
            string? id = null;
            string? cwd = null;
            string? model = null;
            long tokens = 0;
            try
            {
                foreach (var line in ReadLines(file.FullName))
                {
                    if (line.Contains("session_meta"))
                    {
                        id ??= ExtractCodexSessionId(line);
                        cwd ??= ExtractCwd(line);
                    }
                    if (cwd == null && line.Contains("\"cwd\"")) cwd = ExtractCwd(line);
                    if (line.Contains("\"model\"")) model = ExtractCodexModel(line) ?? model;
                    if (!line.Contains("\"token_count\"")) continue;
                    AiUsageService.Entry? entry;
                    try { entry = AiUsageService.ParseCodexLine(line); }
                    catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { continue; }
                    // O plano (Entry.Plan) é do botão de limites; aqui só somam os tokens.
                    if (entry != null) tokens += entry.Tokens;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            id ??= fallbackId;
            var updated = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
            return new AiSession(AiUsageService.Codex, id, TitleFromCwd(cwd, id), model, tokens,
                updated, cwd, IsRecent(updated));
        }

        /// <summary>Id da sessão na linha session_meta do Codex (payload.id).</summary>
        public static string? ExtractCodexSessionId(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (TryPayload(doc.RootElement, out var payload, "session_meta")
                    && payload.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    && idEl.GetString() is { Length: > 0 } id)
                    return id;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { }
            return null;
        }

        /// <summary>
        /// Modelo do Codex quando a linha declara um: "model" no payload de turn_context ou
        /// de session_meta. Fora desses dois eventos o campo não é o modelo da sessão.
        /// </summary>
        public static string? ExtractCodexModel(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (TryPayload(doc.RootElement, out var payload, "turn_context", "session_meta")
                    && payload.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String
                    && m.GetString() is { Length: > 0 } model)
                    return model;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { }
            return null;
        }

        // ---- OpenCode: session_v2/session_message (2.5+) ou session/message (antigo) ----

        private static List<AiSession> OpencodeSessions()
        {
            var path = AiUsageService.OpencodeDbPath;
            if (!File.Exists(path)) return new List<AiSession>();
            var since = DateTimeOffset.UtcNow.Subtract(Keep).ToUnixTimeMilliseconds();
            var sessions = new List<AiSession>();
            using var con = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
            con.Open();
            using (var pragma = con.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only = ON";
                pragma.ExecuteNonQuery();
            }
            string? sessionTable = null;
            string? messageTable = null;
            using (var probe = con.CreateCommand())
            {
                probe.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table','view') "
                    + "AND name IN ('session_v2','session','session_message','message')";
                using var r = probe.ExecuteReader();
                var names = new HashSet<string>();
                while (r.Read()) names.Add(r.GetString(0));
                if (names.Contains("session_v2")) sessionTable = "session_v2";
                else if (names.Contains("session")) sessionTable = "session";
                if (names.Contains("session_message")) messageTable = "session_message";
                else if (names.Contains("message")) messageTable = "message";
            }
            if (sessionTable == null) return sessions;
            // Ativa de verdade: mensagem assistant sem time.completed = turno em andamento.
            var activeIds = new HashSet<string>(StringComparer.Ordinal);
            if (messageTable != null)
            {
                try
                {
                    using var activeCmd = con.CreateCommand();
                    activeCmd.CommandText = messageTable == "session_message"
                        ? "SELECT DISTINCT session_id FROM session_message "
                            + "WHERE type = 'assistant' "
                            + "AND json_extract(data, '$.time.completed') IS NULL AND time_created >= $since"
                        : "SELECT DISTINCT session_id FROM message "
                            + "WHERE json_extract(data, '$.role') = 'assistant' "
                            + "AND json_extract(data, '$.time.completed') IS NULL AND time_created >= $since";
                    activeCmd.Parameters.AddWithValue("$since", since);
                    using var activeReader = activeCmd.ExecuteReader();
                    while (activeReader.Read())
                        if (!activeReader.IsDBNull(0)) activeIds.Add(activeReader.GetString(0));
                }
                catch (SqliteException) { }
            }

            using var cmd = con.CreateCommand();
            cmd.CommandText = $"SELECT id, title, model, tokens_input, tokens_output, tokens_reasoning, "
                + $"tokens_cache_read, tokens_cache_write, time_updated FROM {sessionTable} "
                + "WHERE time_updated >= $since ORDER BY time_updated DESC LIMIT $limit";
            cmd.Parameters.AddWithValue("$since", since);
            cmd.Parameters.AddWithValue("$limit", OpencodeLimit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0)) continue;
                var id = reader.GetString(0);
                var title = reader.IsDBNull(1) ? null : reader.GetString(1);
                var model = reader.IsDBNull(2) ? null : reader.GetString(2);
                long Num(int i) => reader.IsDBNull(i) ? 0 : reader.GetInt64(i);
                var tokens = Num(3) + Num(4) + Num(5) + Num(6) + Num(7);
                var updatedMs = Num(8);
                var updated = updatedMs > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(updatedMs)
                    : DateTimeOffset.UtcNow;
                sessions.Add(new AiSession(AiUsageService.Opencode, id,
                    string.IsNullOrWhiteSpace(title) ? ShortId(id) : title.Trim(),
                    ParseOpencodeModel(model), tokens, updated, null, activeIds.Contains(id)));
            }
            return sessions;
        }

        /// <summary>
        /// {"id":"...","providerID":"..."} da coluna model do OpenCode vira só o id do
        /// modelo. JSON quebrado devolve null; texto puro (sem cara de JSON) vale como id.
        /// </summary>
        public static string? ParseOpencodeModel(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var text = json.Trim();
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.String && root.GetString() is { Length: > 0 } s) return s;
                if (root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    && idEl.GetString() is { Length: > 0 } id)
                    return id;
                return null;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
            {
                return text.StartsWith("{") || text.StartsWith("\"") ? null : text;
            }
        }

        // ---- agy CLI (Google Antigravity): conversation_summaries.db + brain/*/transcript.jsonl ----

        private static List<AiSession> AgySessions()
        {
            var root = AiUsageService.AgyDir;
            var dbPath = Path.Combine(root, "conversation_summaries.db");
            if (File.Exists(dbPath))
                return AgySessionsFromDb(root, dbPath);
            return AgySessionsFromTranscripts(root);
        }

        private static List<AiSession> AgySessionsFromDb(string root, string dbPath)
        {
            var cutoff = DateTimeOffset.UtcNow.Subtract(Keep);
            var sessions = new List<AiSession>();
            using var con = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
            con.Open();
            using (var pragma = con.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only = ON";
                pragma.ExecuteNonQuery();
            }
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT conversation_id, title, preview, last_modified_time, "
                + "workspace_uris, status, not_fully_idle FROM conversation_summaries "
                + "WHERE (parent_conversation_id IS NULL OR parent_conversation_id = '') "
                + "AND COALESCE(killed, 0) = 0 "
                + "ORDER BY last_modified_time DESC LIMIT 12";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0)) continue;
                var id = reader.GetString(0);
                if (string.IsNullOrWhiteSpace(id)) continue;
                var titleRaw = reader.IsDBNull(1) ? null : reader.GetString(1);
                var preview = reader.IsDBNull(2) ? null : reader.GetString(2);
                var modifiedRaw = reader.IsDBNull(3) ? null : reader.GetString(3);
                var workspaceUris = reader.IsDBNull(4) ? null : reader.GetString(4);
                var status = reader.IsDBNull(5) ? null : reader.GetString(5);
                var notFullyIdle = !reader.IsDBNull(6) && reader.GetInt64(6) != 0;

                if (!DateTimeOffset.TryParse(modifiedRaw, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var updated))
                    continue;
                if (updated < cutoff) continue;

                var cwd = ParseAgyWorkspaceUri(workspaceUris);
                var transcriptPath = Path.Combine(root, "brain", id, ".system_generated", "logs", "transcript.jsonl");
                var (tokens, model) = ReadAgyTranscriptStats(transcriptPath);
                var title = PickAgyTitle(titleRaw, preview, cwd, id);
                var active = string.Equals(status, "CASCADE_RUN_STATUS_RUNNING", StringComparison.OrdinalIgnoreCase)
                    || notFullyIdle
                    || IsRecent(updated);

                sessions.Add(new AiSession(AiUsageService.Agy, id, title, model, tokens, updated, cwd, active));
            }
            return sessions;
        }

        private static List<AiSession> AgySessionsFromTranscripts(string root)
        {
            var brain = Path.Combine(root, "brain");
            if (!Directory.Exists(brain)) return new List<AiSession>();
            var cutoff = DateTime.UtcNow - Keep;
            var files = new List<(string id, FileInfo file)>();
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(brain))
                {
                    var path = Path.Combine(dir, ".system_generated", "logs", "transcript.jsonl");
                    if (!File.Exists(path)) continue;
                    FileInfo fi;
                    try { fi = new FileInfo(path); }
                    catch { continue; }
                    if (fi.LastWriteTimeUtc >= cutoff) files.Add((Path.GetFileName(dir), fi));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            var sessions = new List<AiSession>();
            foreach (var (id, fi) in files.OrderByDescending(f => f.file.LastWriteTimeUtc).Take(MaxSessions))
            {
                var (tokens, model) = ReadAgyTranscriptStats(fi.FullName);
                var updated = new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero);
                sessions.Add(new AiSession(AiUsageService.Agy, id, ShortId(id), model, tokens,
                    updated, null, IsRecent(updated)));
            }
            return sessions;
        }

        private static (long Tokens, string? Model) ReadAgyTranscriptStats(string transcriptPath)
        {
            if (!File.Exists(transcriptPath)) return (0, null);
            long tokens = 0;
            string? model = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (var line in ReadLines(transcriptPath))
                {
                    if (!line.Contains("\"PLANNER_RESPONSE\"")) continue;
                    if (line.Contains("\"model\"")) model = ExtractAgyModel(line) ?? model;
                    AiUsageService.Entry? entry;
                    try { entry = AiUsageService.ParseAgyLine(line); }
                    catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { continue; }
                    if (entry == null) continue;
                    if (entry.Id != null && !seen.Add(entry.Id)) continue;
                    tokens += entry.Tokens;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return (tokens, model);
        }

        /// <summary>Primeiro workspace em workspace_uris do agy CLI (ex.: ["file:///G:/ggfto/AnyDeck"]).</summary>
        public static string? ParseAgyWorkspaceUri(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    var raw = item.GetString();
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.IsFile)
                        return uri.LocalPath;
                    return raw;
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { }
            return null;
        }

        /// <summary>Campo "model" de uma linha PLANNER_RESPONSE do transcript.jsonl do agy CLI.</summary>
        public static string? ExtractAgyModel(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String
                    && m.GetString() is { Length: > 0 } model)
                    return model;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { }
            return null;
        }

        private static string PickAgyTitle(string? title, string? preview, string? cwd, string id)
        {
            if (!string.IsNullOrWhiteSpace(title)) return title.Trim();
            if (!string.IsNullOrWhiteSpace(preview))
            {
                var line = preview.Trim().Split('\n')[0].Trim();
                if (line.Length > 0) return line.Length > 60 ? line[..60] : line;
            }
            return TitleFromCwd(cwd, id);
        }

        // ---- Leituras comuns ----

        /// <summary>
        /// Campo "cwd" de uma linha: na raiz (Claude Code) ou no payload (session_meta do
        /// Codex). Linha sem o campo, vazia ou quebrada devolve null.
        /// </summary>
        public static string? ExtractCwd(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("cwd", out var cwd) && cwd.ValueKind == JsonValueKind.String
                    && cwd.GetString() is { Length: > 0 } direct)
                    return direct;
                if (root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object
                    && payload.TryGetProperty("cwd", out var nested) && nested.ValueKind == JsonValueKind.String
                    && nested.GetString() is { Length: > 0 } inPayload)
                    return inPayload;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { }
            return null;
        }

        /// <summary>O payload de uma linha cujo tipo (payload.type ou type da raiz) está na lista.</summary>
        private static bool TryPayload(JsonElement root, out JsonElement payload, params string[] types)
        {
            payload = default;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object)
                return false;
            string? TypeOf(JsonElement el, string name) =>
                el.TryGetProperty(name, out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            var type = TypeOf(p, "type") ?? TypeOf(root, "type");
            if (type == null || !types.Contains(type)) return false;
            payload = p;
            return true;
        }

        private static List<FileInfo> RecentFiles(string dir)
        {
            if (!Directory.Exists(dir)) return new List<FileInfo>();
            var cutoff = DateTime.UtcNow - Keep;
            var files = new List<FileInfo>();
            try
            {
                foreach (var path in Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.AllDirectories))
                {
                    FileInfo fi;
                    try { fi = new FileInfo(path); }
                    catch { continue; }
                    if (fi.LastWriteTimeUtc >= cutoff) files.Add(fi);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return files.OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxScanPerSource).ToList();
        }

        private static IEnumerable<string> ReadLines(string path)
        {
            // Claude Code e Codex continuam escrevendo enquanto lemos: leitura compartilhada,
            // linha a linha, sem carregar o arquivo inteiro (tem registro de centenas de MB).
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = reader.ReadLine()) != null) yield return line;
        }

        /// <summary>Título da sessão: nome da pasta do cwd; sem cwd, os 8 primeiros do id.</summary>
        private static string TitleFromCwd(string? cwd, string id)
        {
            if (!string.IsNullOrWhiteSpace(cwd))
            {
                var trimmed = cwd.Trim().TrimEnd('/', '\\');
                var cut = Math.Max(trimmed.LastIndexOf('/'), trimmed.LastIndexOf('\\'));
                var name = cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
                if (name.Length > 0) return name;
            }
            return ShortId(id);
        }

        private static string ShortId(string id) => id.Length > 8 ? id[..8] : id;
    }
}
