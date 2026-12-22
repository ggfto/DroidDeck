using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DroidDeck.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DroidDeck.Tests
{
    /// <summary>
    /// Testes que trocam variáveis de ambiente do processo (CLAUDE_CONFIG_DIR, CODEX_HOME,
    /// OPENCODE_DB, chaves de gateway) rodam em série entre si: um não pode ler a pasta do outro.
    /// </summary>
    [CollectionDefinition("AiUsageEnv", DisableParallelization = true)]
    public class AiUsageEnvCollection { }

    [Collection("AiUsageEnv")]
    public class AiSessionsTests
    {
        // ---- Parsers puros ----

        [Fact]
        public void ParseOpencodeModel_DevolveSoOId()
        {
            Assert.Equal("gpt-5-codex", AiSessionsService.ParseOpencodeModel(
                """{"id":"gpt-5-codex","providerID":"openai"}"""));
            Assert.Equal("gpt-5", AiSessionsService.ParseOpencodeModel("gpt-5"));
        }

        [Fact]
        public void ParseOpencodeModel_SemModeloDevolveNull()
        {
            Assert.Null(AiSessionsService.ParseOpencodeModel(null));
            Assert.Null(AiSessionsService.ParseOpencodeModel(""));
            Assert.Null(AiSessionsService.ParseOpencodeModel("""{}"""));
            Assert.Null(AiSessionsService.ParseOpencodeModel("""{"providerID":"openai"}"""));
            Assert.Null(AiSessionsService.ParseOpencodeModel("""{"id":"""));
        }

        [Fact]
        public void ExtractCwd_RaizDoClaudeEPayloadDoCodex()
        {
            Assert.Equal(@"C:\work\AnyDeck", AiSessionsService.ExtractCwd(
                """{"cwd":"C:\\work\\AnyDeck","type":"user"}"""));
            Assert.Equal(@"C:\work\CodexProj", AiSessionsService.ExtractCwd(
                """{"type":"session_meta","payload":{"id":"s1","cwd":"C:\\work\\CodexProj"}}"""));
        }

        [Fact]
        public void ExtractCwd_SemCampoOuQuebradoDevolveNull()
        {
            Assert.Null(AiSessionsService.ExtractCwd("""{"type":"user"}"""));
            Assert.Null(AiSessionsService.ExtractCwd(""));
            Assert.Null(AiSessionsService.ExtractCwd(null));
            Assert.Null(AiSessionsService.ExtractCwd("{quebrado"));
            Assert.Null(AiSessionsService.ExtractCwd("""{"cwd":123}"""));
        }

        [Fact]
        public void ExtractCodexModel_SoDeTurnContextESessionMeta()
        {
            Assert.Equal("gpt-5-codex", AiSessionsService.ExtractCodexModel(
                """{"type":"turn_context","payload":{"type":"turn_context","model":"gpt-5-codex","cwd":"C:\\x"}}"""));
            Assert.Equal("gpt-5", AiSessionsService.ExtractCodexModel(
                """{"type":"session_meta","payload":{"type":"session_meta","id":"s1","model":"gpt-5"}}"""));
            // Outro evento com um "model" qualquer não é o modelo da sessão.
            Assert.Null(AiSessionsService.ExtractCodexModel(
                """{"type":"event_msg","payload":{"type":"token_count","model":"gpt-5"}}"""));
            Assert.Null(AiSessionsService.ExtractCodexModel(null));
            Assert.Null(AiSessionsService.ExtractCodexModel("{quebrado"));
        }

        [Fact]
        public void ExtractCodexSessionId_DevolvePayloadIdDaSessionMeta()
        {
            Assert.Equal("019abc", AiSessionsService.ExtractCodexSessionId(
                """{"type":"session_meta","payload":{"id":"019abc","cwd":"C:\\x"}}"""));
            Assert.Null(AiSessionsService.ExtractCodexSessionId(
                """{"type":"event_msg","payload":{"type":"token_count","id":"outro"}}"""));
        }

        [Fact]
        public void ExtractClaudeModel_DevolveModelDaMensagem()
        {
            Assert.Equal("claude-opus-4-1", AiSessionsService.ExtractClaudeModel(
                """{"type":"assistant","message":{"id":"m1","model":"claude-opus-4-1"}}"""));
            Assert.Null(AiSessionsService.ExtractClaudeModel("""{"type":"user","message":{"content":"model"}}"""));
            Assert.Null(AiSessionsService.ExtractClaudeModel(null));
        }

        // ---- Sessões por fonte (as três pastas isoladas em temporário) ----

        private sealed class TempDirs : IDisposable
        {
            public string Root { get; }
            public string ClaudeDir { get; }
            public string CodexDir { get; }
            public string OpencodeDb { get; }
            public string AgyDir { get; }
            private readonly string? _oldClaude;
            private readonly string? _oldCodex;
            private readonly string? _oldDb;
            private readonly string? _oldAgy;

            public TempDirs()
            {
                Root = Path.Combine(Path.GetTempPath(), "dd-sessions-" + Guid.NewGuid().ToString("N"));
                ClaudeDir = Path.Combine(Root, "claude");
                CodexDir = Path.Combine(Root, "codex");
                OpencodeDb = Path.Combine(Root, "opencode.db");
                AgyDir = Path.Combine(Root, "agy");
                Directory.CreateDirectory(ClaudeDir);
                Directory.CreateDirectory(CodexDir);
                Directory.CreateDirectory(AgyDir);
                _oldClaude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                _oldCodex = Environment.GetEnvironmentVariable("CODEX_HOME");
                _oldDb = Environment.GetEnvironmentVariable("OPENCODE_DB");
                _oldAgy = Environment.GetEnvironmentVariable("AGY_HOME");
                Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", ClaudeDir);
                Environment.SetEnvironmentVariable("CODEX_HOME", CodexDir);
                Environment.SetEnvironmentVariable("OPENCODE_DB", OpencodeDb);
                Environment.SetEnvironmentVariable("AGY_HOME", AgyDir);
            }

            public void Dispose()
            {
                Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", _oldClaude);
                Environment.SetEnvironmentVariable("CODEX_HOME", _oldCodex);
                Environment.SetEnvironmentVariable("OPENCODE_DB", _oldDb);
                Environment.SetEnvironmentVariable("AGY_HOME", _oldAgy);
                try { Directory.Delete(Root, true); } catch { }
            }
        }

        private static string ClaudeProjectDir(TempDirs dirs, string project = "proj")
        {
            var dir = Path.Combine(dirs.ClaudeDir, "projects", project);
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void WriteClaudeSession(string dir, string id, DateTime mtimeUtc, params string[] lines)
        {
            var file = Path.Combine(dir, id + ".jsonl");
            File.WriteAllText(file, string.Join("\n", lines) + "\n");
            File.SetLastWriteTimeUtc(file, mtimeUtc);
        }

        [Fact]
        public async Task Claude_SessaoRecente_SomaTokensSemRepetirTituloDoCwdEModeloRecente()
        {
            using var dirs = new TempDirs();
            var dir = ClaudeProjectDir(dirs);
            var now = DateTimeOffset.UtcNow;
            string Line(string id, string model, int input, int output) =>
                "{\"type\":\"assistant\",\"timestamp\":\"" + now.ToString("O") + "\",\"requestId\":\"r" + id
                + "\",\"cwd\":\"C:\\\\work\\\\AnyDeck\",\"message\":{\"id\":\"" + id + "\",\"model\":\"" + model
                + "\",\"usage\":{\"input_tokens\":" + input + ",\"output_tokens\":" + output
                + ",\"cache_creation_input_tokens\":10,\"cache_read_input_tokens\":5}}}";
            var mtime = DateTime.UtcNow.AddHours(-2);
            WriteClaudeSession(dir, "sessao-claude-1", mtime,
                """{"cwd":"C:\\work\\AnyDeck","type":"user","message":{"role":"user","content":"oi"}}""",
                Line("m1", "claude-opus-4-1", 100, 20),
                Line("m1", "claude-opus-4-1", 100, 20),
                Line("m2", "claude-sonnet-4-5", 1, 2));
            // Fora da janela de 14 dias: nem entra na lista.
            WriteClaudeSession(dir, "sessao-antiga-1", DateTime.UtcNow.AddDays(-20),
                Line("m9", "claude-opus-4-1", 9999, 0));

            var sessions = await new AiSessionsService().SessionsAsync();
            var session = Assert.Single(sessions);
            Assert.Equal(AiUsageService.Claude, session.Provider);
            Assert.Equal("sessao-claude-1", session.Id);
            Assert.Equal("AnyDeck", session.Title);
            Assert.Equal("claude-sonnet-4-5", session.Model);
            Assert.Equal(135 + 18, session.Tokens);
            Assert.False(session.Active); // última escrita há 2 h: não está ativa
            Assert.Equal(@"C:\work\AnyDeck", session.Cwd);
            Assert.Equal(new DateTimeOffset(new FileInfo(
                Path.Combine(dir, "sessao-claude-1.jsonl")).LastWriteTimeUtc, TimeSpan.Zero), session.Updated);
        }

        [Fact]
        public async Task Codex_SessaoRecente_IdECwdDaSessionMetaModeloDoTurnoETokensSomados()
        {
            using var dirs = new TempDirs();
            var dir = Path.Combine(dirs.CodexDir, "sessions", "2026", "10", "20");
            Directory.CreateDirectory(dir);
            var now = DateTimeOffset.UtcNow;
            string TokenCount(long total) =>
                "{\"timestamp\":\"" + now.ToString("O") + "\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\","
                + "\"info\":{\"last_token_usage\":{\"total_tokens\":" + total + "}},"
                + "\"rate_limits\":{\"primary\":{\"used_percent\":12.5,\"resets_in_seconds\":600}}}}";
            var file = Path.Combine(dir, "rollout-2026-10-20T12-00-00-019abc.jsonl");
            File.WriteAllText(file, string.Join("\n",
                """{"type":"session_meta","payload":{"id":"019abc-codex","cwd":"C:\\work\\CodexProj","model_provider":"openai"}}""",
                """{"type":"turn_context","payload":{"type":"turn_context","model":"gpt-5-codex","cwd":"C:\\work\\CodexProj"}}""",
                TokenCount(750),
                TokenCount(250)) + "\n");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-1));

            var oldFile = Path.Combine(dir, "rollout-antigo.jsonl");
            File.WriteAllText(oldFile, """{"type":"session_meta","payload":{"id":"antigo","cwd":"C:\\velho"}}""" + "\n");
            File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-20));

            var sessions = await new AiSessionsService().SessionsAsync();
            var session = Assert.Single(sessions);
            Assert.Equal(AiUsageService.Codex, session.Provider);
            Assert.Equal("019abc-codex", session.Id);
            Assert.Equal("CodexProj", session.Title);
            Assert.Equal("gpt-5-codex", session.Model);
            Assert.Equal(1000, session.Tokens);
            Assert.Equal(@"C:\work\CodexProj", session.Cwd);
        }

        [Fact]
        public async Task OpenCode_SessoesRecentes_ModeloTokensETituloComFallback()
        {
            using var dirs = new TempDirs();
            var now = DateTimeOffset.UtcNow;
            var recent = now;
            var second = now.AddHours(-1);
            using (var con = new SqliteConnection($"Data Source={dirs.OpencodeDb};Pooling=False"))
            {
                con.Open();
                using (var create = con.CreateCommand())
                {
                    create.CommandText = "CREATE TABLE session(id TEXT, title TEXT, model TEXT, "
                        + "tokens_input INTEGER, tokens_output INTEGER, tokens_reasoning INTEGER, "
                        + "tokens_cache_read INTEGER, tokens_cache_write INTEGER, time_updated INTEGER)";
                    create.ExecuteNonQuery();
                }
                void Insert(string id, string? title, string? model, long updatedMs)
                {
                    using var ins = con.CreateCommand();
                    ins.CommandText = "INSERT INTO session VALUES($id,$title,$model,100,20,5,1000,50,$t)";
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$model", (object?)model ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$t", updatedMs);
                    ins.ExecuteNonQuery();
                }
                Insert("ses_recent1", "Minha sessão", """{"id":"gpt-5-codex","providerID":"openai"}""",
                    recent.ToUnixTimeMilliseconds());
                Insert("ses_123456789", null, null, second.ToUnixTimeMilliseconds());
                Insert("ses_old000001", "Velha", """{"id":"gpt-4"}""", now.AddDays(-20).ToUnixTimeMilliseconds());
            }

            var sessions = await new AiSessionsService().SessionsAsync();
            Assert.Equal(2, sessions.Count);
            var first = sessions[0];
            Assert.Equal(AiUsageService.Opencode, first.Provider);
            Assert.Equal("ses_recent1", first.Id);
            Assert.Equal("Minha sessão", first.Title);
            Assert.Equal("gpt-5-codex", first.Model);
            Assert.Equal(1175, first.Tokens);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(recent.ToUnixTimeMilliseconds()), first.Updated);
            Assert.Equal("ses_1234", sessions[1].Title);
            Assert.Null(sessions[1].Model);
        }

        [Fact]
        public async Task OpenCode_TurnoEmAndamento_AtivaETurnoCompletoNao()
        {
            using var dirs = new TempDirs();
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using (var con = new SqliteConnection($"Data Source={dirs.OpencodeDb};Pooling=False"))
            {
                con.Open();
                using (var create = con.CreateCommand())
                {
                    create.CommandText = "CREATE TABLE session(id TEXT, title TEXT, model TEXT, "
                        + "tokens_input INTEGER, tokens_output INTEGER, tokens_reasoning INTEGER, "
                        + "tokens_cache_read INTEGER, tokens_cache_write INTEGER, time_updated INTEGER);"
                        + "CREATE TABLE message(id TEXT, session_id TEXT, time_created INTEGER, time_updated INTEGER, data TEXT)";
                    create.ExecuteNonQuery();
                }
                void Sessao(string id)
                {
                    using var ins = con.CreateCommand();
                    ins.CommandText = "INSERT INTO session VALUES($id,$id,NULL,0,0,0,0,0,$t)";
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$t", nowMs);
                    ins.ExecuteNonQuery();
                }
                void Mensagem(string id, string sessionId, string data)
                {
                    using var ins = con.CreateCommand();
                    ins.CommandText = "INSERT INTO message VALUES($id,$sid,$t,$t,$d)";
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$sid", sessionId);
                    ins.Parameters.AddWithValue("$t", nowMs);
                    ins.Parameters.AddWithValue("$d", data);
                    ins.ExecuteNonQuery();
                }
                Sessao("ses_falando");
                Sessao("ses_pronta");
                // Turno em andamento: assistant sem time.completed.
                Mensagem("m1", "ses_falando", """{"role":"assistant","time":{"created":1}}""");
                Mensagem("m2", "ses_pronta", """{"role":"assistant","time":{"created":1,"completed":2}}""");
            }

            var sessions = await new AiSessionsService().SessionsAsync();
            Assert.Equal(2, sessions.Count);
            Assert.True(sessions.Single(s => s.Id == "ses_falando").Active);
            Assert.False(sessions.Single(s => s.Id == "ses_pronta").Active);
        }

        [Fact]
        public async Task OpenCodeV2_SessoesRecentes_EAtivaSemCompleted()
        {
            using var dirs = new TempDirs();
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            using (var con = new SqliteConnection($"Data Source={dirs.OpencodeDb};Pooling=False"))
            {
                con.Open();
                using (var create = con.CreateCommand())
                {
                    create.CommandText = "CREATE TABLE session_v2(id TEXT, title TEXT, model TEXT, "
                        + "tokens_input INTEGER, tokens_output INTEGER, tokens_reasoning INTEGER, "
                        + "tokens_cache_read INTEGER, tokens_cache_write INTEGER, time_updated INTEGER);"
                        + "CREATE TABLE session_message(id TEXT, session_id TEXT, type TEXT, seq INTEGER, time_created INTEGER, time_updated INTEGER, data TEXT)";
                    create.ExecuteNonQuery();
                }
                void Sessao(string id, string? title, string? model)
                {
                    using var ins = con.CreateCommand();
                    ins.CommandText = "INSERT INTO session_v2 VALUES($id,$title,$model,100,20,5,1000,50,$t)";
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$model", (object?)model ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$t", nowMs);
                    ins.ExecuteNonQuery();
                }
                void Mensagem(string id, string sessionId, string type, string data)
                {
                    using var ins = con.CreateCommand();
                    ins.CommandText = "INSERT INTO session_message VALUES($id,$sid,$type,1,$t,$t,$d)";
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$sid", sessionId);
                    ins.Parameters.AddWithValue("$type", type);
                    ins.Parameters.AddWithValue("$t", nowMs);
                    ins.Parameters.AddWithValue("$d", data);
                    ins.ExecuteNonQuery();
                }
                Sessao("ses_v2ativa", "Sessão v2", """{"id":"gpt-5-codex","providerID":"litellm"}""");
                Sessao("ses_v2pronta", null, null);
                Mensagem("m1", "ses_v2ativa", "assistant", """{"time":{"created":1}}""");
                Mensagem("m2", "ses_v2pronta", "assistant", """{"time":{"created":1,"completed":2}}""");
                Mensagem("m3", "ses_v2pronta", "user", """{"time":{"created":1}}""");
            }

            var sessions = await new AiSessionsService().SessionsAsync("opencode");
            Assert.Equal(2, sessions.Count);
            var ativa = sessions.Single(s => s.Id == "ses_v2ativa");
            Assert.True(ativa.Active);
            Assert.Equal("Sessão v2", ativa.Title);
            Assert.Equal("gpt-5-codex", ativa.Model);
            Assert.Equal(1175, ativa.Tokens);
            Assert.False(sessions.Single(s => s.Id == "ses_v2pronta").Active);
        }

        [Fact]
        public async Task SessionsAsync_FiltraPorAgente()
        {
            using var dirs = new TempDirs();
            var dir = ClaudeProjectDir(dirs);
            WriteClaudeSession(dir, "sessao-claude-1", DateTime.UtcNow,
                """{"cwd":"C:\\work\\AnyDeck","type":"user"}""");
            using (var con = new SqliteConnection($"Data Source={dirs.OpencodeDb};Pooling=False"))
            {
                con.Open();
                using var create = con.CreateCommand();
                create.CommandText = "CREATE TABLE session(id TEXT, title TEXT, model TEXT, "
                    + "tokens_input INTEGER, tokens_output INTEGER, tokens_reasoning INTEGER, "
                    + "tokens_cache_read INTEGER, tokens_cache_write INTEGER, time_updated INTEGER)";
                create.ExecuteNonQuery();
                using var ins = con.CreateCommand();
                ins.CommandText = "INSERT INTO session VALUES('ses_oc1','Sessão OC','{\"id\":\"gpt-5-codex\"}',1,2,3,4,5,$t)";
                ins.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                ins.ExecuteNonQuery();
            }

            var svc = new AiSessionsService();
            var claudeOnly = await svc.SessionsAsync("claude");
            Assert.Single(claudeOnly);
            Assert.Equal(AiUsageService.Claude, claudeOnly[0].Provider);

            var opencodeOnly = await svc.SessionsAsync("opencode");
            Assert.Single(opencodeOnly);
            Assert.Equal(AiUsageService.Opencode, opencodeOnly[0].Provider);

            Assert.Equal(2, (await svc.SessionsAsync()).Count);
            Assert.Empty(await svc.SessionsAsync("codex"));
        }

        [Fact]
        public async Task Sessoes_FonteQuebradaNaoDerrubaAsOutras()
        {
            using var dirs = new TempDirs();
            var dir = ClaudeProjectDir(dirs);
            var now = DateTimeOffset.UtcNow;
            WriteClaudeSession(dir, "sessao-claude-1", DateTime.UtcNow,
                """{"cwd":"C:\\work\\AnyDeck","type":"user"}""",
                "{\"type\":\"assistant\",\"timestamp\":\"" + now.ToString("O") + "\",\"message\":{\"id\":\"m1\","
                + "\"model\":\"claude-opus-4-1\",\"usage\":{\"input_tokens\":10,\"output_tokens\":5}}}");
            // Banco do OpenCode "quebrado": a fonte tem de virar lista vazia, sem lançar.
            File.WriteAllText(dirs.OpencodeDb, "isto não é um banco sqlite");

            var sessions = await new AiSessionsService().SessionsAsync();
            var session = Assert.Single(sessions);
            Assert.Equal(AiUsageService.Claude, session.Provider);
            Assert.Equal(15, session.Tokens);
            Assert.True(session.Active); // escrita agora há pouco: ativa
        }

        [Fact]
        public async Task Sessoes_SemNadaNosDiscos_DevolveVazio()
        {
            using var _ = new TempDirs();
            Assert.Empty(await new AiSessionsService().SessionsAsync());
        }

        [Fact]
        public void ParseAgyWorkspaceUri_DecodificaFileUri()
        {
            var path = AiSessionsService.ParseAgyWorkspaceUri("""["file:///G:/ggfto/AnyDeck"]""");
            Assert.NotNull(path);
            Assert.EndsWith("AnyDeck", path!);
            Assert.Null(AiSessionsService.ParseAgyWorkspaceUri("[]"));
            Assert.Null(AiSessionsService.ParseAgyWorkspaceUri(null));
        }

        [Fact]
        public async Task Agy_SessoesDoDb_LeTituloModeloTokensEFiltraSubagentes()
        {
            using var dirs = new TempDirs();
            var dbPath = Path.Combine(dirs.AgyDir, "conversation_summaries.db");
            var now = DateTimeOffset.UtcNow;
            using (var con = new SqliteConnection($"Data Source={dbPath};Pooling=False"))
            {
                con.Open();
                using var create = con.CreateCommand();
                create.CommandText = "CREATE TABLE conversation_summaries("
                    + "conversation_id TEXT, title TEXT, preview TEXT, last_modified_time TEXT, "
                    + "workspace_uris TEXT, status TEXT, not_fully_idle INTEGER, killed INTEGER, parent_conversation_id TEXT)";
                create.ExecuteNonQuery();

                void Insert(string id, string title, string status, int notIdle, int killed, string parent, DateTimeOffset at)
                {
                    using var ins = con.CreateCommand();
                    ins.CommandText = "INSERT INTO conversation_summaries VALUES($id,$t,'prev',$at,'[\"file:///G:/ggfto/AnyDeck\"]',$st,$ni,$k,$p)";
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$t", title);
                    ins.Parameters.AddWithValue("$at", at.ToString("O"));
                    ins.Parameters.AddWithValue("$st", status);
                    ins.Parameters.AddWithValue("$ni", notIdle);
                    ins.Parameters.AddWithValue("$k", killed);
                    ins.Parameters.AddWithValue("$p", parent);
                    ins.ExecuteNonQuery();
                }

                Insert("conv-ativa", "DroidDeck Webcam", "CASCADE_RUN_STATUS_RUNNING", 1, 0, "", now.AddHours(-1));
                Insert("conv-idle", "Conversa parada", "CASCADE_RUN_STATUS_IDLE", 0, 0, "", now.AddHours(-2));
                Insert("conv-sub", "Subagente", "CASCADE_RUN_STATUS_RUNNING", 1, 0, "conv-ativa", now);
                Insert("conv-killed", "Morta", "CASCADE_RUN_STATUS_IDLE", 0, 1, "", now);
            }

            var logs = Path.Combine(dirs.AgyDir, "brain", "conv-ativa", ".system_generated", "logs");
            Directory.CreateDirectory(logs);
            File.WriteAllText(Path.Combine(logs, "transcript.jsonl"),
                "{\"step_index\":1,\"type\":\"PLANNER_RESPONSE\",\"created_at\":\"" + now.ToString("O")
                + "\",\"model\":\"gemini-4-neon-high\",\"input_tokens\":500,\"cache_read_tokens\":1000,\"output_tokens\":200}\n");

            var sessions = await new AiSessionsService().SessionsAsync("agy");
            Assert.Equal(2, sessions.Count);
            var active = sessions.Single(s => s.Id == "conv-ativa");
            Assert.Equal(AiUsageService.Agy, active.Provider);
            Assert.Equal("DroidDeck Webcam", active.Title);
            Assert.Equal("gemini-4-neon-high", active.Model);
            Assert.Equal(1700, active.Tokens);
            Assert.True(active.Active);

            var idle = sessions.Single(s => s.Id == "conv-idle");
            Assert.False(idle.Active);
            Assert.Equal(0, idle.Tokens);
        }
    }

    public class AiPermissionBrokerTests
    {
        [Fact]
        public async Task Resolve_AntesDoPrazo_DevolveADecisao()
        {
            var broker = new AiPermissionBroker(TimeSpan.FromSeconds(5));
            var waiting = broker.WaitAsync("claude", "Bash", "ls");
            var pending = Assert.Single(broker.Pending);
            Assert.Equal("claude", pending.Provider);
            Assert.Equal("Bash", pending.Tool);
            Assert.Equal("ls", pending.Summary);

            Assert.True(broker.Resolve(pending.Id, "allow"));
            Assert.Equal("allow", await waiting);
            Assert.Empty(broker.Pending);
        }

        [Fact]
        public async Task PrazoCurto_SemResposta_DevolveDenyETiraDaLista()
        {
            var broker = new AiPermissionBroker(TimeSpan.FromMilliseconds(100));
            Assert.Equal("deny", await broker.WaitAsync("opencode", "shell", "git status"));
            Assert.Empty(broker.Pending);
        }

        [Fact]
        public void Resolve_IdInexistente_DevolveFalse()
        {
            var broker = new AiPermissionBroker(TimeSpan.FromSeconds(5));
            Assert.False(broker.Resolve("nao-existe", "allow"));
            Assert.False(broker.Resolve("", "allow"));
            Assert.False(broker.Resolve(null!, "allow"));
        }

        [Fact]
        public async Task Resolve_DecisaoInvalida_DevolveFalseEMantemOPedido()
        {
            var broker = new AiPermissionBroker(TimeSpan.FromSeconds(5));
            var waiting = broker.WaitAsync("claude", "Write", "C:\\x.txt");
            var pending = Assert.Single(broker.Pending);

            Assert.False(broker.Resolve(pending.Id, "talvez"));
            Assert.False(broker.Resolve(pending.Id, ""));
            Assert.Single(broker.Pending);

            Assert.True(broker.Resolve(pending.Id, "always"));
            Assert.Equal("always", await waiting);
        }

        [Fact]
        public async Task DuasPendencias_SaoIndependentes()
        {
            var broker = new AiPermissionBroker(TimeSpan.FromSeconds(5));
            var first = broker.WaitAsync("claude", "Bash", "ls");
            var second = broker.WaitAsync("opencode", "shell", "git push");
            var pendings = broker.Pending;
            Assert.Equal(2, pendings.Count);
            var one = pendings.Single(p => p.Summary == "ls");
            var two = pendings.Single(p => p.Summary == "git push");

            // Resolve a segunda primeiro: a primeira segue esperando a dela.
            Assert.True(broker.Resolve(two.Id, "deny"));
            Assert.Equal("deny", await second);
            Assert.False(first.IsCompleted);
            Assert.Single(broker.Pending);

            Assert.True(broker.Resolve(one.Id, "allow"));
            Assert.Equal("allow", await first);
            Assert.Empty(broker.Pending);

            // O snapshot de antes não muda: é cópia, não a lista viva.
            Assert.Equal(2, pendings.Count);
        }
    }
}
