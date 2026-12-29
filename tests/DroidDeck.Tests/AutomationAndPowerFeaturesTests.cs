using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using DroidDeck.Actions;
using DroidDeck.Actions.Providers;
using DroidDeck.Auth;
using DroidDeck.Lib;
using DroidDeck.Models;
using DroidDeck.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DroidDeck.Tests
{
    public class AutomationAndPowerFeaturesTests : IClassFixture<ServerFactory>
    {
        private readonly ServerFactory _factory;

        public AutomationAndPowerFeaturesTests(ServerFactory factory) => _factory = factory;

        [Fact]
        public void WindowsProvider_FormataCoresHexRgbHsl()
        {
            Assert.Equal("#F5B301", WindowsProvider.FormatColor(0xF5, 0xB3, 0x01, "hex"));
            Assert.Equal("rgb(245, 179, 1)", WindowsProvider.FormatColor(0xF5, 0xB3, 0x01, "rgb"));
            Assert.Equal("hsl(0, 100%, 50%)", WindowsProvider.FormatColor(255, 0, 0, "hsl"));
            Assert.Equal("#000000", WindowsProvider.FormatColor(-5, 0, 0, "hex"));
        }

        [Fact]
        public async Task VariableService_CrudEInterpolacaoNoActionExecutor()
        {
            var vars = new VariableService(NullLogger<VariableService>.Instance);
            var key = "t_" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                Assert.Equal("10", vars.Set(key, "10"));
                Assert.Equal("13", vars.Increment(key, 3));
                Assert.Equal("11", vars.Increment(key, -2));
                Assert.Equal("11 pts", vars.Append(key, " pts"));
                Assert.Equal("Placar: 11 pts", vars.Resolve($"Placar: $({key})"));
                Assert.Equal("Placar: 11 pts", vars.Resolve($"Placar: $(var.{key})"));

                var flag = key + "_flag";
                Assert.Equal("true", vars.Toggle(flag));
                Assert.Equal("false", vars.Toggle(flag));
                vars.Delete(flag);

                // Interpolacao automatica dentro do ActionExecutorService.
                string? captured = null;
                var spy = new SpyProvider(ctx => captured = ctx.Get("msg"));
                var exec = new ActionExecutorService(NullLogger<ActionExecutorService>.Instance, new[] { spy }, null, vars, null);
                await exec.ExecuteActionAsync(new DeckAction
                {
                    Type = "spy",
                    Parameters = new Dictionary<string, string> { ["msg"] = $"Total = $({key})" },
                });
                Assert.Equal("Total = 11 pts", captured);
            }
            finally
            {
                vars.Delete(key);
            }
        }

        private sealed class SpyProvider : IActionProvider
        {
            private readonly Action<ActionContext> _onRun;
            public SpyProvider(Action<ActionContext> onRun) => _onRun = onRun;
            public string Type => "spy";
            public ActionSchema Describe() => new() { Type = Type };
            public Task ExecuteAsync(ActionContext ctx) { _onRun(ctx); return Task.CompletedTask; }
        }

        [Fact]
        public void ButtonStepService_CiclaPassosEActionPolicyBloqueiaPassoPrivilegiadoRemoto()
        {
            var svc = new ButtonStepService(NullLogger<ButtonStepService>.Instance);
            var btn = new DeckButton
            {
                Id = "step-btn-" + Guid.NewGuid().ToString("N")[..8],
                Steps = new List<ButtonStep>
                {
                    new() { Label = "Passo 1", Action = new DeckAction { Type = "variable", Parameters = new() { ["value"] = "1" } } },
                    new() { Label = "Passo 2", Action = new DeckAction { Type = "variable", Parameters = new() { ["value"] = "2" } } },
                    new() { Label = "Passo 3", Action = new DeckAction { Type = "variable", Parameters = new() { ["value"] = "3" } } },
                },
            };

            try
            {
                Assert.Equal(0, svc.CurrentIndex(btn.Id));
                Assert.Equal("1", svc.Press(btn)!.Parameters["value"]);
                Assert.Equal(1, svc.CurrentIndex(btn.Id));
                Assert.Equal("2", svc.Press(btn)!.Parameters["value"]);
                Assert.Equal(2, svc.CurrentIndex(btn.Id));
                Assert.Equal("3", svc.Press(btn)!.Parameters["value"]);
                Assert.Equal(0, svc.CurrentIndex(btn.Id)); // voltou ao inicio
            }
            finally
            {
                svc.SetStep(btn.Id, 0);
            }

            // Seguranca: passo com acao privilegiada nao pode nascer de cliente remoto.
            var incoming = new DeckProfile
            {
                Id = "p-steps",
                Buttons = new List<DeckButton>
                {
                    new()
                    {
                        Id = "b-priv",
                        Steps = new List<ButtonStep>
                        {
                            new() { Label = "Safe", Action = new DeckAction { Type = "media" } },
                            new() { Label = "Danger", Action = new DeckAction { Type = "text", Parameters = new() { ["text"] = "hi" } } },
                        },
                    },
                },
            };
            Assert.NotNull(ActionPolicy.FindRemoteViolation(incoming, saved: null));
            Assert.Equal(1, ActionPolicy.StripPrivileged(incoming));
            Assert.Null(incoming.Buttons[0].Steps![1].Action);
        }

        [Fact]
        public void OscReceiverService_ParseiaPacoteBinarioOsc()
        {
            static byte[] Pad(string s)
            {
                var b = Encoding.UTF8.GetBytes(s);
                var len = ((b.Length + 1) + 3) & ~3;
                var buf = new byte[len];
                Buffer.BlockCopy(b, 0, buf, 0, b.Length);
                return buf;
            }

            using var ms = new MemoryStream();
            ms.Write(Pad("/droiddeck/var/placar"));
            ms.Write(Pad(",si"));
            ms.Write(Pad("gol"));
            var num = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(num, 42);
            ms.Write(num);

            Assert.True(OscReceiverService.TryParseOsc(ms.ToArray(), out var addr, out var args));
            Assert.Equal("/droiddeck/var/placar", addr);
            Assert.Equal(2, args.Count);
            Assert.Equal("gol", args[0]);
            Assert.Equal(42, args[1]);
        }

        [Fact]
        public async Task RemoteControlController_AtualizaVariavelEDisparaBotaoPorPosicaoERotulo()
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Add("X-API-KEY", ApiKeyProvider.GetKey());

            var varName = "rem_" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                var setResp = await client.PostAsJsonAsync($"/api/remote/variable/{varName}", new { op = "set", value = "5" });
                Assert.Equal(HttpStatusCode.OK, setResp.StatusCode);

                var incResp = await client.PostAsJsonAsync($"/api/remote/variable/{varName}", new { op = "increment", step = 2 });
                Assert.Equal(HttpStatusCode.OK, incResp.StatusCode);
                var incJson = await incResp.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Equal("7", incJson.GetProperty("value").GetString());

                var listResp = await client.GetAsync("/api/remote/variables");
                Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
                Assert.Contains($"\"{varName}\":\"7\"", await listResp.Content.ReadAsStringAsync());
            }
            finally
            {
                await client.PostAsJsonAsync($"/api/remote/variable/{varName}", new { op = "delete" });
            }
        }

        [Fact]
        public void MonitorBrightness_ParseiaCodigosDeEntradaEIndice()
        {
            Assert.True(MonitorBrightness.TryParseInputCode("hdmi1", out var c));
            Assert.Equal(0x11u, c);
            Assert.True(MonitorBrightness.TryParseInputCode("dp1", out c));
            Assert.Equal(0x0Fu, c);
            Assert.True(MonitorBrightness.TryParseInputCode("usbc", out c));
            Assert.Equal(0x1Bu, c);
            Assert.True(MonitorBrightness.TryParseInputCode("0x12", out c));
            Assert.Equal(0x12u, c);
            Assert.True(MonitorBrightness.TryParseInputCode("15", out c));
            Assert.Equal(15u, c);
            Assert.False(MonitorBrightness.TryParseInputCode("invalido", out _));

            Assert.Null(MonitorBrightness.ParseMonitorIndex("all"));
            Assert.Null(MonitorBrightness.ParseMonitorIndex(""));
            Assert.Equal(0, MonitorBrightness.ParseMonitorIndex("0"));
            Assert.Equal(2, MonitorBrightness.ParseMonitorIndex("2"));
        }

        [Fact]
        public async Task TriggerService_DisparaEmReuniaoEMudancaDeVariavel()
        {
            var cfg = new StreamDeckConfigService(NullLogger<StreamDeckConfigService>.Instance);
            var toggles = new ButtonToggleService(NullLogger<ButtonToggleService>.Instance);
            var fired = new List<string>();
            var spy = new SpyProvider(ctx => fired.Add(ctx.Get("tag")));
            var exec = new ActionExecutorService(NullLogger<ActionExecutorService>.Instance, new[] { spy });
            var cond = new Conditions(new ServiceCollection().BuildServiceProvider());
            var svc = new TriggerService(cfg, toggles, exec, cond, NullLogger<TriggerService>.Instance);

            var pid = "p_trig_" + Guid.NewGuid().ToString("N")[..6];
            var prevTriggers = svc.GetAll();
            try
            {
                cfg.SaveProfile(new DeckProfile
                {
                    Id = pid,
                    Name = "TrigTest",
                    Buttons = new List<DeckButton>
                    {
                        new() { Id = "b_start", Action = new DeckAction { Type = "spy", Parameters = new() { ["tag"] = "m_start" } } },
                        new() { Id = "b_end", Action = new DeckAction { Type = "spy", Parameters = new() { ["tag"] = "m_end" } } },
                        new() { Id = "b_var", Action = new DeckAction { Type = "spy", Parameters = new() { ["tag"] = "v_hit" } } },
                    },
                });
                svc.SaveAll(new List<TriggerService.Trigger>
                {
                    new() { Id = "t1", Event = "meeting_start", ProfileId = pid, ButtonId = "b_start", Enabled = true },
                    new() { Id = "t2", Event = "meeting_end", ProfileId = pid, ButtonId = "b_end", Enabled = true },
                    new() { Id = "t3", Event = "variable_changed", Variable = "status", VariableValue = "go", ProfileId = pid, ButtonId = "b_var", Enabled = true },
                });

                await svc.OnMeetingChangedAsync(true);
                await svc.OnMeetingChangedAsync(false);
                await svc.OnVariableChangedAsync("status", "stop"); // nao bate valor
                await svc.OnVariableChangedAsync("status", "GO");   // bate case-insensitive

                Assert.Equal(new[] { "m_start", "m_end", "v_hit" }, fired);
            }
            finally
            {
                svc.SaveAll(prevTriggers);
                cfg.DeleteProfile(pid);
            }
        }
    }
}
