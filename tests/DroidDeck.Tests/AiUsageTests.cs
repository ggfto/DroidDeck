using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DroidDeck.Tests
{
    [Collection("AiUsageEnv")]
    public class AiUsageTests
    {
        [Fact]
        public void Claude_Limites_LeSessaoESemana()
        {
            var plan = AiUsageService.ParseClaudePlan("""
                {"five_hour":{"utilization":17.0,"resets_at":"2026-10-20T20:40:00.501183+00:00"},
                 "seven_day":{"utilization":24.0,"resets_at":"2026-10-26T13:00:00+00:00"},
                 "seven_day_opus":null}
                """);
            Assert.Equal(17, plan.Session!.Percent);
            Assert.Equal(24, plan.Week!.Percent);
            Assert.Equal(new DateTimeOffset(2026, 10, 26, 13, 0, 0, TimeSpan.Zero), plan.Week.ResetsAt);
        }

        [Fact]
        public void Claude_Limites_SemSemanaNaoQuebra()
        {
            var plan = AiUsageService.ParseClaudePlan("""{"five_hour":{"utilization":3},"seven_day":null}""");
            Assert.Equal(3, plan.Session!.Percent);
            Assert.Null(plan.Session.ResetsAt);
            Assert.Null(plan.Week);
        }

        [Fact]
        public void Claude_Registro_SomaTokensSemRepetirAMesmaMensagem()
        {
            var dir = Path.Combine(Path.GetTempPath(), "dd-ai-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(dir, "proj"));
            try
            {
                var now = DateTimeOffset.UtcNow;
                string Line(string id, int input, int output, DateTimeOffset at) =>
                    "{\"type\":\"assistant\",\"timestamp\":\"" + at.ToString("O") + "\",\"requestId\":\"r" + id
                    + "\",\"message\":{\"id\":\"" + id + "\",\"usage\":{\"input_tokens\":" + input + ",\"output_tokens\":" + output
                    + ",\"cache_creation_input_tokens\":10,\"cache_read_input_tokens\":5}}}";
                var file = Path.Combine(dir, "proj", "a.jsonl");
                // A mesma resposta em duas linhas (um bloco de texto e uma ferramenta) e uma linha
                // de usuário que só cita "usage" no texto.
                File.WriteAllText(file,
                    Line("m1", 100, 20, now) + "\n" +
                    Line("m1", 100, 20, now) + "\n" +
                    """{"type":"user","message":{"content":"o campo \"usage\" do JSON"}}""" + "\n" +
                    Line("m2", 1, 2, now.AddDays(-3)) + "\n");

                var scanner = new AiUsageService.LogScanner(AiUsageService.ParseClaudeLine, "\"usage\"");
                var entries = scanner.Entries(dir);
                Assert.Equal(2, entries.Count);
                Assert.Equal(135, entries.Single(e => e.Id!.StartsWith("m1")).Tokens);

                // Linha pela metade (ainda sendo escrita) só conta quando termina.
                File.AppendAllText(file, Line("m3", 1000, 0, now)[..^1]);
                Assert.Equal(2, scanner.Entries(dir).Count);
                File.AppendAllText(file, "}\n");
                var after = scanner.Entries(dir);
                Assert.Equal(3, after.Count);

                var sum = AiUsageService.Sum(after, now.ToLocalTime());
                Assert.Equal(135 + 1015, sum.Today);
                Assert.Equal(135 + 1015 + 18, sum.Week);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private sealed class FakeHandler : HttpMessageHandler
        {
            public int Calls;
            public HttpStatusCode Status = HttpStatusCode.OK;
            public string Body = """{"five_hour":{"utilization":10},"seven_day":{"utilization":20}}""";
            public string? LastUrl;
            public string? LastAuth;
            public Func<string, string>? BodyFor;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Calls++;
                LastUrl = request.RequestUri?.ToString();
                LastAuth = request.Headers.TryGetValues("Authorization", out var v) ? string.Join(",", v) : null;
                return Task.FromResult(new HttpResponseMessage(Status)
                {
                    Content = new StringContent(BodyFor?.Invoke(request.RequestUri?.AbsolutePath ?? "") ?? Body),
                });
            }
        }

        private sealed class FakeFactory(HttpMessageHandler h) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(h, false);
        }

        [Fact]
        public async Task Claude_429_NaoInsisteAntesDaEspera()
        {
            var dir = Path.Combine(Path.GetTempPath(), "dd-ai-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var old = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            try
            {
                File.WriteAllText(Path.Combine(dir, ".credentials.json"),
                    """{"claudeAiOauth":{"accessToken":"x","expiresAt":0}}""");
                Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", dir);
                var handler = new FakeHandler { Status = (HttpStatusCode)429 };
                var ai = new AiUsageService(new FakeFactory(handler));

                await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.PlanAsync(AiUsageService.Claude));
                handler.Status = HttpStatusCode.OK;
                // Ainda dentro da espera: devolve o erro guardado sem perguntar de novo.
                await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.PlanAsync(AiUsageService.Claude));
                Assert.Equal(1, handler.Calls);

                // Com resposta boa guardada, a mesma janela de 5 min não pergunta de novo.
                var fresh = new AiUsageService(new FakeFactory(handler));
                Assert.Equal(10, (await fresh.PlanAsync(AiUsageService.Claude)).Session!.Percent);
                Assert.Equal(20, (await fresh.PlanAsync(AiUsageService.Claude)).Week!.Percent);
                Assert.Equal(2, handler.Calls);
            }
            finally
            {
                Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", old);
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void Codex_TokenCount_TrazTokensELimites()
        {
            var e = AiUsageService.ParseCodexLine("""
                {"timestamp":"2026-10-20T12:00:00.000Z","type":"event_msg","payload":{"type":"token_count",
                 "info":{"total_token_usage":{"total_tokens":9000},"last_token_usage":{"input_tokens":700,"output_tokens":50,"total_tokens":750}},
                 "rate_limits":{"primary":{"used_percent":12.5,"window_minutes":300,"resets_in_seconds":600},
                                "secondary":{"used_percent":40,"window_minutes":10080,"resets_at":1793000000}}}}
                """.Replace("\n", ""));
            Assert.NotNull(e);
            Assert.Equal(750, e!.Tokens);
            Assert.Equal(12.5, e.Plan!.Session!.Percent);
            Assert.Equal(new DateTimeOffset(2026, 10, 20, 12, 10, 0, TimeSpan.Zero), e.Plan.Session.ResetsAt);
            Assert.Equal(40, e.Plan.Week!.Percent);
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1793000000), e.Plan.Week.ResetsAt);
        }

        [Fact]
        public void Codex_OutrosEventos_Ignorados()
        {
            Assert.Null(AiUsageService.ParseCodexLine("""{"timestamp":"2026-10-20T12:00:00Z","type":"event_msg","payload":{"type":"agent_message","message":"token_count"}}"""));
        }

        [Fact]
        public void OpenCode_MensagemAssistant_UsaOTotal()
        {
            var at = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var e = AiUsageService.ParseOpencodeLine(at.ToUnixTimeMilliseconds(), """
                {"role":"assistant","tokens":{"total":179958,"input":4536,"output":702,"reasoning":1164,"cache":{"read":173556,"write":0}},"time":{"created":123}}
                """, "msg_1");
            Assert.NotNull(e);
            Assert.Equal(179958, e!.Tokens);
            Assert.Equal(at, e.At);
            Assert.Equal("msg_1", e.Id);
        }

        [Fact]
        public void OpenCode_Mensagem_SemTotal_SomaComponentes()
        {
            var at = DateTimeOffset.UtcNow;
            var e = AiUsageService.ParseOpencodeLine(0, """
                {"role":"assistant","tokens":{"input":100,"output":20,"reasoning":5,"cache":{"read":1000,"write":50}},"time":{"created":1797251786511}}
                """);
            Assert.NotNull(e);
            Assert.Equal(1175, e!.Tokens);
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797251786511), e.At);

            // Turno ainda em andamento: zerado, soma 0 sem quebrar.
            var started = AiUsageService.ParseOpencodeLine(at.ToUnixTimeMilliseconds(), """
                {"role":"assistant","tokens":{"input":0,"output":0,"reasoning":0,"cache":{"read":0,"write":0}}}
                """);
            Assert.NotNull(started);
            Assert.Equal(0, started!.Tokens);
        }

        [Fact]
        public void OpenCode_MensagemDeUsuario_Ignorada()
        {
            Assert.Null(AiUsageService.ParseOpencodeLine(1797251786511, """
                {"role":"user","tokens":{"total":777}}
                """));
        }

        [Fact]
        public void OpenCode_V2_SemRoleSomaComponentes()
        {
            // Schema 2.5+: session_message type='assistant', data sem role, tokens sem total.
            var e = AiUsageService.ParseOpencodeLine(1797251786511, """
                {"time":{"created":1797251786511,"completed":1797251787000},"agent":"build","model":{"id":"m1"},"cost":0,"tokens":{"input":100,"output":20,"reasoning":5,"cache":{"read":1000,"write":50}}}
                """, "msg_v2", v2Message: true);
            Assert.NotNull(e);
            Assert.Equal(1175, e!.Tokens);
            Assert.Equal("msg_v2", e.Id);
        }

        [Fact]
        public async Task OpenCode_Banco_TokensDeHojeEDaSemana()
        {
            var dir = Path.Combine(Path.GetTempPath(), "dd-ai-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var old = Environment.GetEnvironmentVariable("OPENCODE_DB");
            try
            {
                var db = Path.Combine(dir, "opencode.db");
                var now = DateTimeOffset.Now;
                string Data(long total) => "{\"role\":\"assistant\",\"tokens\":{\"total\":" + total + "}}";
                using (var con = new SqliteConnection($"Data Source={db};Pooling=False"))
                {
                    con.Open();
                    using (var create = con.CreateCommand())
                    {
                        create.CommandText = "CREATE TABLE message(id TEXT, session_id TEXT, time_created INTEGER, time_updated INTEGER, data TEXT)";
                        create.ExecuteNonQuery();
                    }
                    void Insert(string id, DateTimeOffset at, string data)
                    {
                        using var ins = con.CreateCommand();
                        ins.CommandText = "INSERT INTO message VALUES($id,'s',$t,$t,$d)";
                        ins.Parameters.AddWithValue("$id", id);
                        ins.Parameters.AddWithValue("$t", at.ToUnixTimeMilliseconds());
                        ins.Parameters.AddWithValue("$d", data);
                        ins.ExecuteNonQuery();
                    }
                    Insert("m1", now, Data(1000));
                    Insert("m2", now.AddDays(-3), Data(2000));
                    Insert("m3", now.AddDays(-10), Data(9999)); // fora da janela de leitura
                    Insert("m4", now, """{"role":"user","tokens":{"total":777}}""");
                }

                Environment.SetEnvironmentVariable("OPENCODE_DB", db);
                var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
                var tokens = await ai.TokensAsync(AiUsageService.Opencode);
                Assert.Equal(1000, tokens.Today);
                Assert.Equal(3000, tokens.Week);
            }
            finally
            {
                Environment.SetEnvironmentVariable("OPENCODE_DB", old);
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task OpenCode_BancoV2_TokensDeHojeEDaSemana()
        {
            var dir = Path.Combine(Path.GetTempPath(), "dd-ai-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var old = Environment.GetEnvironmentVariable("OPENCODE_DB");
            try
            {
                var db = Path.Combine(dir, "opencode.db");
                var now = DateTimeOffset.Now;
                using (var con = new SqliteConnection($"Data Source={db};Pooling=False"))
                {
                    con.Open();
                    using (var create = con.CreateCommand())
                    {
                        create.CommandText = "CREATE TABLE session_message(id TEXT, session_id TEXT, type TEXT, seq INTEGER, time_created INTEGER, time_updated INTEGER, data TEXT)";
                        create.ExecuteNonQuery();
                    }
                    void Insert(string id, string type, DateTimeOffset at, string data)
                    {
                        using var ins = con.CreateCommand();
                        ins.CommandText = "INSERT INTO session_message VALUES($id,'s',$type,1,$t,$t,$d)";
                        ins.Parameters.AddWithValue("$id", id);
                        ins.Parameters.AddWithValue("$type", type);
                        ins.Parameters.AddWithValue("$t", at.ToUnixTimeMilliseconds());
                        ins.Parameters.AddWithValue("$d", data);
                        ins.ExecuteNonQuery();
                    }
                    Insert("m1", "assistant", now, """{"tokens":{"input":600,"output":400,"reasoning":0,"cache":{"read":0,"write":0}}}""");
                    Insert("m2", "assistant", now.AddDays(-3), """{"tokens":{"total":2000}}""");
                    Insert("m3", "assistant", now.AddDays(-10), """{"tokens":{"total":9999}}""");
                    Insert("m4", "user", now, """{"text":"oi","tokens":{"total":777}}""");
                    Insert("m5", "assistant", now, """{"time":{"created":1}}""");
                }

                Environment.SetEnvironmentVariable("OPENCODE_DB", db);
                var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
                var tokens = await ai.TokensAsync(AiUsageService.Opencode);
                Assert.Equal(1000, tokens.Today);
                Assert.Equal(3000, tokens.Week);
            }
            finally
            {
                Environment.SetEnvironmentVariable("OPENCODE_DB", old);
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task OpenCode_Plano_ExplicaQueNaoTemLimites()
        {
            var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
            var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.PlanAsync(AiUsageService.Opencode));
            Assert.Contains("OpenCode", ex.Message);
        }

        [Fact]
        public void Agy_ParseLine_SomaTokensEDesduplicaPorStepIndex()
        {
            var e = AiUsageService.ParseAgyLine("""
                {"step_index":5,"type":"PLANNER_RESPONSE","created_at":"2026-12-21T19:49:28Z","model":"gemini-4-neon-high","input_tokens":2968,"cache_read_tokens":19234,"output_tokens":378}
                """);
            Assert.NotNull(e);
            Assert.Equal(2968 + 19234 + 378, e!.Tokens);
            Assert.Equal("5", e.Id);
            Assert.Equal(new DateTimeOffset(2026, 12, 21, 19, 49, 28, TimeSpan.Zero), e.At);
            Assert.Null(AiUsageService.ParseAgyLine("""{"step_index":1,"type":"USER_INPUT","created_at":"2026-12-21T19:49:28Z"}"""));
        }

        [Fact]
        public async Task Agy_Tokens_LeTranscriptEIgnoraTranscriptFull()
        {
            var dir = Path.Combine(Path.GetTempPath(), "dd-agy-" + Guid.NewGuid().ToString("N"));
            var logs = Path.Combine(dir, "brain", "conv-1", ".system_generated", "logs");
            Directory.CreateDirectory(logs);
            var old = Environment.GetEnvironmentVariable("AGY_HOME");
            try
            {
                var now = DateTimeOffset.Now;
                string Line(int step, DateTimeOffset at, int input, int output) =>
                    "{\"step_index\":" + step + ",\"type\":\"PLANNER_RESPONSE\",\"created_at\":\""
                    + at.ToString("O") + "\",\"model\":\"gemini-4-neon-high\",\"input_tokens\":" + input
                    + ",\"output_tokens\":" + output + ",\"cache_read_tokens\":100}";
                File.WriteAllText(Path.Combine(logs, "transcript.jsonl"),
                    Line(1, now, 200, 50) + "\n" +
                    Line(1, now, 200, 50) + "\n" + // duplicado: mesmo step_index
                    Line(2, now.AddDays(-2), 400, 100) + "\n");
                // transcript_full.jsonl tem os mesmos turnos: NÃO pode ser somado de novo.
                File.WriteAllText(Path.Combine(logs, "transcript_full.jsonl"),
                    Line(1, now, 9000, 9000) + "\n");

                Environment.SetEnvironmentVariable("AGY_HOME", dir);
                var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
                var tokens = await ai.TokensAsync(AiUsageService.Agy);
                Assert.Equal(350, tokens.Today);
                Assert.Equal(350 + 600, tokens.Week);
            }
            finally
            {
                Environment.SetEnvironmentVariable("AGY_HOME", old);
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public void Agy_ParseUsage_ConverteRemainingEmPercentualUsadoEMontaGrupos()
        {
            const string json = """
                {
                  "status": "SUCCESS",
                  "command": {
                    "name": "usage",
                    "data": {
                      "groups": [
                        {
                          "name": "Gemini Models",
                          "buckets": [
                            {"id": "gemini-weekly", "window": "weekly", "remaining_fraction": 0.75, "reset_time": "2026-12-30T16:00:00Z"},
                            {"id": "gemini-5h", "window": "5h", "remaining_fraction": 0.90, "reset_time": "2026-12-23T17:30:00Z"}
                          ]
                        },
                        {
                          "name": "Claude and GPT models",
                          "buckets": [
                            {"id": "3p-weekly", "window": "weekly", "remaining_fraction": 0.60},
                            {"id": "3p-5h", "window": "5h", "remaining_fraction": 0.80}
                          ]
                        }
                      ]
                    }
                  }
                }
                """;
            var plans = AiUsageService.ParseAgyUsage(json);
            Assert.NotNull(plans.Gemini);
            Assert.NotNull(plans.ThirdParty);
            Assert.Equal(10, Math.Round(plans.Gemini!.Session!.Percent));
            Assert.Equal(25, Math.Round(plans.Gemini.Week!.Percent));
            Assert.Equal(new DateTimeOffset(2026, 12, 30, 16, 0, 0, TimeSpan.Zero), plans.Gemini.Week.ResetsAt);
            Assert.Equal(20, Math.Round(plans.ThirdParty!.Session!.Percent));
            Assert.Equal(40, Math.Round(plans.ThirdParty.Week!.Percent));

            var geminiRows = AiUsageService.BuildAgyPlanRows(plans, "gemini");
            Assert.Equal(new[] { "session", "week" }, geminiRows.Select(r => r.Key));
            Assert.Equal(10, geminiRows[0].Percent);

            var tpRows = AiUsageService.BuildAgyPlanRows(plans, "third_party");
            Assert.Equal(new[] { "session", "week" }, tpRows.Select(r => r.Key));
            Assert.Equal(20, tpRows[0].Percent);

            var bothRows = AiUsageService.BuildAgyPlanRows(plans, "both");
            Assert.Equal(
                new[] { "agy_gemini_session", "agy_gemini_week", "agy_3p_session", "agy_3p_week" },
                bothRows.Select(r => r.Key));
            Assert.Equal(new double?[] { 10, 25, 20, 40 }, bothRows.Select(r => r.Percent));
        }

        [Fact]
        public void LiteLLM_Orcamento_ComTeto()
        {
            var budget = AiUsageService.ParseLitellmBudget("""
                {"info":{"spend":12.5,"max_budget":50,"budget_reset_at":"2026-11-01T00:00:00+00:00"}}
                """);
            Assert.Equal(12.5, budget.Spend);
            Assert.Equal(50, budget.Max);
            Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), budget.ResetsAt);
        }

        [Fact]
        public void LiteLLM_Orcamento_SemTetoENaRaiz()
        {
            var budget = AiUsageService.ParseLitellmBudget("""{"spend":3,"max_budget":null}""");
            Assert.Equal(3, budget.Spend);
            Assert.Null(budget.Max);
            Assert.Null(budget.ResetsAt);
        }

        [Fact]
        public void FreeLLMAPI_Uso_ComTetos_SomaAsChaves()
        {
            var month = AiUsageService.ParseFreellmApiUsage("""
                {"month":"2026-10","resetsAt":"2026-11-01T00:00:00.000Z","requests":270,"tokens":80000000,
                 "byKey":[{"keyId":3,"tokens":50000000,"requests":170,"tokenCap":50000000,"requestCap":100},
                          {"keyId":4,"tokens":30000000,"requests":100,"tokenCap":50000000,"requestCap":100}]}
                """);
            Assert.Equal(80000000, month.Tokens);
            Assert.Equal(270, month.Requests);
            Assert.Equal(80, month.TokensPercent);
            Assert.Equal(135, month.RequestsPercent);
            Assert.Equal(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), month.ResetsAt);
        }

        [Fact]
        public void FreeLLMAPI_Uso_SemTeto_NaoTemPorcentagem()
        {
            var month = AiUsageService.ParseFreellmApiUsage("""
                {"month":"2026-10","resetsAt":"2026-11-01T00:00:00.000Z","requests":90,"tokens":80000000,
                 "byKey":[{"keyId":3,"tokens":80000000,"requests":90,"tokenCap":null,"requestCap":null}]}
                """);
            Assert.Equal(80000000, month.Tokens);
            Assert.Null(month.TokensPercent);
            Assert.Null(month.RequestsPercent);
        }

        [Fact]
        public async Task LiteLLM_Busca_UsaChaveEEnderecoDoBotao()
        {
            var old = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var handler = new FakeHandler { Body = """{"info":{"spend":12.5,"max_budget":50}}""" };
            var ai = new AiUsageService(new FakeFactory(handler));
            try
            {
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", "sk-test");
                var budget = await ai.BudgetAsync("http://gw.local:4000/");
                Assert.Equal(12.5, budget.Spend);
                Assert.Equal("http://gw.local:4000/key/info", handler.LastUrl);
                Assert.Equal("Bearer sk-test", handler.LastAuth);
            }
            finally
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", old);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
            }
        }

        [Fact]
        public async Task FreeLLMAPI_Busca_UsaEnderecoPadraoLocal()
        {
            var old = Environment.GetEnvironmentVariable("FREELLMAPI_API_KEY");
            var handler = new FakeHandler { Body = """{"requests":5,"tokens":1000,"byKey":[]}""" };
            var ai = new AiUsageService(new FakeFactory(handler));
            try
            {
                ai.SaveGatewayKey(AiUsageService.FreeLlmApi, null);
                Environment.SetEnvironmentVariable("FREELLMAPI_API_KEY", "freellmapi-test");
                var month = await ai.MonthAsync("");
                Assert.Equal(1000, month.Tokens);
                Assert.Equal("http://localhost:3001/v1/usage", handler.LastUrl);
                Assert.Equal("Bearer freellmapi-test", handler.LastAuth);
            }
            finally
            {
                Environment.SetEnvironmentVariable("FREELLMAPI_API_KEY", old);
                ai.SaveGatewayKey(AiUsageService.FreeLlmApi, null);
            }
        }

        [Fact]
        public async Task Gateway_SemChave_ExplicaOndeCadastrar()
        {
            var oldLite = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
            try
            {
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", null);
                var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.BudgetAsync(""));
                Assert.Contains("LiteLLM", ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", oldLite);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
            }
        }

        [Fact]
        public async Task LiteLLM_401_DizQueRecusouAChave()
        {
            var old = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var handler = new FakeHandler { Status = HttpStatusCode.Unauthorized };
            var ai = new AiUsageService(new FakeFactory(handler));
            try
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", "sk-invalida");
                var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.BudgetAsync("http://gw.local:4000"));
                Assert.Contains("recusou a chave", ex.Message);
                Assert.DoesNotContain("recusou esta consulta", ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", old);
            }
        }

        [Fact]
        public async Task LiteLLM_403_DizQueRecusouAConsultaNaoAChave()
        {
            // Chave virtual válida (ex.: /v1/models responde 200) mas sem permissão
            // na rota de gestão /key/info: a mensagem não pode culpar a chave.
            var old = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var handler = new FakeHandler { Status = HttpStatusCode.Forbidden };
            var ai = new AiUsageService(new FakeFactory(handler));
            try
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", "sk-virtual");
                var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.BudgetAsync("http://gw.local:4000"));
                Assert.Contains("recusou esta consulta", ex.Message);
                Assert.DoesNotContain("recusou a chave", ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", old);
            }
        }

        [Fact]
        public void Gateway_ChaveSalvaSoNoPC()
        {
            var old = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
            try
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", null);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, "sk-salva");
                Assert.True(ai.HasGatewayKey(AiUsageService.LiteLlm));
                Assert.Equal("sk-salva", ai.GatewayKey(AiUsageService.LiteLlm));

                ai.SaveGatewayKey(AiUsageService.LiteLlm, "");
                Assert.False(ai.HasGatewayKey(AiUsageService.LiteLlm));
                Assert.Null(ai.GatewayKey(AiUsageService.LiteLlm));
            }
            finally
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", old);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
            }
        }

        [Fact]
        public async Task LiteLLM_Tokens_ExplicaQueNaoTem()
        {
            var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
            var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ai.TokensAsync(AiUsageService.LiteLlm));
            Assert.Contains("LiteLLM", ex.Message);
        }

        [Theory]
        [InlineData("claude,codex", "", "claude|codex")]
        [InlineData(" codex , claude ,codex,desconhecido", "", "codex|claude")]
        [InlineData("opencode,agy", "", "opencode|agy")]
        [InlineData("", "opencode", "opencode")]
        [InlineData("", "agy", "agy")]
        [InlineData("", "", "claude")]
        [InlineData(",,", "inexistente", "claude")]
        public void ProvidersOf_ListaOSolicitadoSemRepetir(string providers, string provider, string expected)
        {
            Assert.Equal(expected, string.Join("|", AiUsageService.ProvidersOf(providers, provider)));
        }

        [Fact]
        public async Task Sections_Mistos_ErroDeUmNaoDerrubaOsOutros()
        {
            // OpenCode com banco temporário (como no teste do banco) + LiteLLM sem chave.
            var dir = Path.Combine(Path.GetTempPath(), "dd-ai-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var oldDb = Environment.GetEnvironmentVariable("OPENCODE_DB");
            var oldKey = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var ai = new AiUsageService(new FakeFactory(new FakeHandler()));
            try
            {
                var db = Path.Combine(dir, "opencode.db");
                using (var con = new SqliteConnection($"Data Source={db};Pooling=False"))
                {
                    con.Open();
                    using (var create = con.CreateCommand())
                    {
                        create.CommandText = "CREATE TABLE message(id TEXT, session_id TEXT, time_created INTEGER, time_updated INTEGER, data TEXT)";
                        create.ExecuteNonQuery();
                    }
                    using (var ins = con.CreateCommand())
                    {
                        ins.CommandText = "INSERT INTO message VALUES('m1','s',$t,$t,$d)";
                        ins.Parameters.AddWithValue("$t", DateTimeOffset.Now.ToUnixTimeMilliseconds());
                        ins.Parameters.AddWithValue("$d", """{"role":"assistant","tokens":{"total":1000}}""");
                        ins.ExecuteNonQuery();
                    }
                }
                Environment.SetEnvironmentVariable("OPENCODE_DB", db);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", null);

                var sections = await ai.SectionsAsync(
                    AiUsageService.ProvidersOf("opencode,litellm", ""), "plan");
                Assert.Equal(2, sections.Count);
                Assert.Equal("tokens", sections[0].Mode);
                Assert.Equal(1000, sections[0].Rows[0].Count);
                Assert.Null(sections[0].Error);
                Assert.Equal("usage", sections[1].Mode);
                Assert.NotNull(sections[1].Error);
                Assert.Contains("LiteLLM", sections[1].Error!.ToString());
            }
            finally
            {
                Environment.SetEnvironmentVariable("OPENCODE_DB", oldDb);
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", oldKey);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
                Directory.Delete(dir, true);
            }
        }

        [Fact]
        public async Task Sections_Gateways_RespeitaOModoDeCadaUm()
        {
            var oldLite = Environment.GetEnvironmentVariable("LITELLM_API_KEY");
            var oldFree = Environment.GetEnvironmentVariable("FREELLMAPI_API_KEY");
            var handler = new FakeHandler
            {
                BodyFor = path => path.EndsWith("/key/info")
                    ? """{"info":{"spend":12.5,"max_budget":50}}"""
                    : """{"requests":5,"tokens":1000,"byKey":[]}""",
            };
            var ai = new AiUsageService(new FakeFactory(handler));
            try
            {
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
                ai.SaveGatewayKey(AiUsageService.FreeLlmApi, null);
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", "sk-test");
                Environment.SetEnvironmentVariable("FREELLMAPI_API_KEY", "freellmapi-test");

                // Mesmo com show=tokens, o LiteLLM segue o próprio modo (padrão: uso, sem barra);
                // o FreeLLMAPI conta o mês.
                var sections = await ai.SectionsAsync(
                    AiUsageService.ProvidersOf("litellm,freellmapi", ""), "tokens");
                Assert.Equal(2, sections.Count);
                Assert.Equal("usage", sections[0].Mode);
                Assert.Equal("usage", sections[0].Rows[0].Key);
                Assert.Equal("$12.50", sections[0].Rows[0].Text);
                Assert.Null(sections[0].Rows[0].Percent);
                Assert.Equal("tokens", sections[1].Mode);
                Assert.Equal(1000, sections[1].Rows[0].Count);
                Assert.Equal(5, sections[1].Rows[1].Count);

                // Com litellm_show=budget, o gasto vai contra o teto, com barra.
                var budget = await ai.SectionsAsync(
                    AiUsageService.ProvidersOf("litellm", ""), "plan", "", "", "budget");
                Assert.Equal("budget", budget[0].Mode);
                Assert.Equal("budget", budget[0].Rows[0].Key);
                Assert.Equal(25, budget[0].Rows[0].Percent);
            }
            finally
            {
                Environment.SetEnvironmentVariable("LITELLM_API_KEY", oldLite);
                Environment.SetEnvironmentVariable("FREELLMAPI_API_KEY", oldFree);
                ai.SaveGatewayKey(AiUsageService.LiteLlm, null);
                ai.SaveGatewayKey(AiUsageService.FreeLlmApi, null);
            }
        }

        [Fact]
        public void Soma_SeparaHojeDosUltimosSeteDias()
        {
            var now = new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.FromHours(-3));
            var entries = new[]
            {
                new AiUsageService.Entry(now.AddHours(-1), 10, null),
                new AiUsageService.Entry(now.AddHours(-10), 20, null),  // ontem à noite
                new AiUsageService.Entry(now.AddDays(-6).AddHours(-8), 40, null), // dia 14, ainda na semana
                new AiUsageService.Entry(now.AddDays(-7), 80, null),    // fora
            };
            var sum = AiUsageService.Sum(entries, now);
            Assert.Equal(10, sum.Today);
            Assert.Equal(70, sum.Week);
        }
    }
}
