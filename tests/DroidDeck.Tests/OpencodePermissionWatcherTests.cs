using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DroidDeck.Services;
using Xunit;

namespace DroidDeck.Tests
{
    public class OpencodePermissionWatcherTests
    {
        [Fact]
        public void ParsePermissionRequest_ExtraiIdSessaoAcaoEResumo()
        {
            using var doc = JsonDocument.Parse("""
                {"id":"perm_1","sessionID":"ses_1","action":"bash","resources":["git status"],"metadata":{"command":"git status"}}
                """);
            var ev = OpencodePermissionWatcher.ParsePermissionRequest(doc.RootElement);
            Assert.NotNull(ev);
            Assert.Equal("perm_1", ev!.Id);
            Assert.Equal("ses_1", ev.SessionId);
            Assert.Equal("bash", ev.Action);
            Assert.Equal("git status", ev.Summary);
        }

        [Fact]
        public void ParsePermissionRequest_SemSessaoDevolveNull()
        {
            using var doc = JsonDocument.Parse("""{"id":"perm_1","action":"bash"}""");
            Assert.Null(OpencodePermissionWatcher.ParsePermissionRequest(doc.RootElement));
        }

        [Fact]
        public void ParseForm_CampoSelect_ExtraiOpcoes()
        {
            using var doc = JsonDocument.Parse("""
                {
                  "id": "frm_1",
                  "sessionID": "ses_1",
                  "title": "Escolha o alvo",
                  "fields": [
                    {
                      "key": "target",
                      "title": "Qual ambiente?",
                      "type": "select",
                      "options": [
                        {"value": "dev", "label": "Desenvolvimento"},
                        {"value": "prod", "label": "Produção"}
                      ]
                    }
                  ]
                }
                """);
            var form = OpencodePermissionWatcher.ParseForm(doc.RootElement);
            Assert.NotNull(form);
            Assert.Equal("frm_1", form!.Id);
            Assert.Equal("ses_1", form.SessionId);
            Assert.NotNull(form.PrimaryField);
            Assert.Equal("target", form.PrimaryField!.Key);
            Assert.Equal(2, form.PrimaryField.Options.Count);
            Assert.Equal("dev", form.PrimaryField.Options[0].Value);
            Assert.Equal("Desenvolvimento", form.PrimaryField.Options[0].Label);
        }

        [Fact]
        public void ParseForm_CampoBoolean_CriaOpcoesSimENao()
        {
            using var doc = JsonDocument.Parse("""
                {
                  "id": "frm_2",
                  "sessionID": "ses_1",
                  "title": "Confirmar",
                  "fields": [
                    {"key": "confirm", "title": "Continuar?", "type": "boolean"}
                  ]
                }
                """);
            var form = OpencodePermissionWatcher.ParseForm(doc.RootElement);
            Assert.NotNull(form?.PrimaryField);
            Assert.Equal("boolean", form!.PrimaryField!.Type);
            Assert.Equal(2, form.PrimaryField.Options.Count);
            Assert.Equal("true", form.PrimaryField.Options[0].Value);
            Assert.Equal("false", form.PrimaryField.Options[1].Value);
        }

        [Fact]
        public void MapPermissionDecision_MapeiaParaApiV2()
        {
            Assert.Equal("once", OpencodePermissionWatcher.MapPermissionDecision(AiPermissionBroker.Allow));
            Assert.Equal("always", OpencodePermissionWatcher.MapPermissionDecision(AiPermissionBroker.Always));
            Assert.Equal("reject", OpencodePermissionWatcher.MapPermissionDecision(AiPermissionBroker.Deny));
        }

        [Fact]
        public void BuildAuthHeader_CodificaBasicOpencode()
        {
            var header = OpencodePermissionWatcher.BuildAuthHeader("segredo");
            Assert.NotNull(header);
            Assert.Equal("Basic", header!.Scheme);
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter!));
            Assert.Equal("opencode:segredo", decoded);
            Assert.Null(OpencodePermissionWatcher.BuildAuthHeader(""));
        }

        [Fact]
        public void ReadServiceInfo_LeUrlESenhaDoArquivo()
        {
            var file = Path.Combine(Path.GetTempPath(), "dd-oc-svc-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(file, """{"url":"http://127.0.0.1:28894/","password":"abc"}""");
                var info = OpencodePermissionWatcher.ReadServiceInfo(file);
                Assert.NotNull(info);
                Assert.Equal("http://127.0.0.1:28894", info!.Url);
                Assert.Equal("abc", info.Password);
            }
            finally
            {
                try { File.Delete(file); } catch { }
            }
        }

        [Fact]
        public async Task Broker_ComOpcoes_AceitaValorDaOpcaoECancelamentoExterno()
        {
            var broker = new AiPermissionBroker(TimeSpan.FromSeconds(5));
            var options = new[] { new PermissionOption("dev", "Dev"), new PermissionOption("prod", "Prod") };
            var wait = broker.WaitAsync("opencode", "Ambiente", "Qual?", options: options);
            var pending = Assert.Single(broker.Pending);
            Assert.Equal(2, pending.Options!.Count);

            Assert.True(broker.Resolve(pending.Id, "prod"));
            Assert.Equal("prod", await wait);

            using var cts = new CancellationTokenSource();
            var waitCancel = broker.WaitAsync("opencode", "bash", "ls", ct: cts.Token);
            Assert.Single(broker.Pending);
            cts.Cancel();
            Assert.Equal(AiPermissionBroker.Cancelled, await waitCancel);
            Assert.Empty(broker.Pending);
        }
    }
}
