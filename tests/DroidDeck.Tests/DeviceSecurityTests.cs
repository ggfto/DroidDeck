using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using DroidDeck.Auth;
using DroidDeck.Lib;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DroidDeck.Tests
{
    public class DeviceSecurityTests : IClassFixture<ServerFactory>
    {
        private readonly ServerFactory _factory;

        public DeviceSecurityTests(ServerFactory factory) => _factory = factory;

        private HttpClient ClientWithKey(string key, string host = "localhost:4787")
        {
            var c = _factory.CreateClient();
            c.DefaultRequestHeaders.Add("X-API-KEY", key);
            c.DefaultRequestHeaders.Host = host;
            return c;
        }

        [Fact]
        public void PairedDeviceStore_CriaValidaRenomeiaERevogaSemAfetarOutros()
        {
            var d1 = PairedDeviceStore.Create("Celular A", "android", "192.168.1.10");
            var d2 = PairedDeviceStore.Create("Celular B", "ios", "192.168.1.11");
            try
            {
                Assert.NotEqual(d1.Id, d2.Id);
                Assert.NotEqual(d1.Key, d2.Key);

                Assert.True(ApiKeyProvider.Validate(d1.Key, "192.168.1.10", out var m1));
                Assert.Equal(d1.Id, m1?.Id);
                Assert.True(ApiKeyProvider.Validate(d2.Key, "192.168.1.11", out var m2));
                Assert.Equal(d2.Id, m2?.Id);

                Assert.True(PairedDeviceStore.Rename(d1.Id, "Pixel do Escritorio"));
                Assert.Contains(PairedDeviceStore.List(), x => x.Id == d1.Id && x.Name == "Pixel do Escritorio");

                // Revogar d1 invalida so d1; d2 continua funcionando.
                string? revokedEventId = null;
                void OnRevoked(string id) => revokedEventId = id;
                PairedDeviceStore.DeviceRevoked += OnRevoked;
                try
                {
                    Assert.True(PairedDeviceStore.Revoke(d1.Id));
                    Assert.Equal(d1.Id, revokedEventId);
                }
                finally
                {
                    PairedDeviceStore.DeviceRevoked -= OnRevoked;
                }

                Assert.False(ApiKeyProvider.Validate(d1.Key, "192.168.1.10", out _));
                Assert.True(ApiKeyProvider.Validate(d2.Key, "192.168.1.11", out _));
            }
            finally
            {
                PairedDeviceStore.Revoke(d1.Id);
                PairedDeviceStore.Revoke(d2.Id);
            }
        }

        [Fact]
        public void LocalTlsCertProvider_GeraCertificadoEFingerprintEstavelEIncluiNoQr()
        {
            var cert1 = LocalTlsCertProvider.GetCertificate();
            Assert.NotNull(cert1);
            var fp1 = LocalTlsCertProvider.GetFingerprintSha256();
            Assert.NotNull(fp1);
            Assert.Equal(64, fp1!.Length);
            Assert.Matches("^[0-9A-F]{64}$", fp1);

            var formatted = LocalTlsCertProvider.GetFormattedFingerprint();
            Assert.NotNull(formatted);
            Assert.Contains(":", formatted);

            var uri = PairingInfo.BuildUri();
            Assert.Contains($"httpsPort={PairingInfo.HttpsPort}", uri);
            Assert.Contains($"fp={fp1}", uri);
        }

        private sealed class LoopbackRemoteIpFilter : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
            {
                app.Use((ctx, n) =>
                {
                    ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
                    return n();
                });
                next(app);
            };
        }

        [Fact]
        public async Task DevicesEndpoints_ClaimFuncionaRemoto_MasGerenciarExigePcLocal()
        {
            await using var localFactory = _factory.WithWebHostBuilder(b =>
                b.ConfigureServices(s => s.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>()));
            var masterKey = ApiKeyProvider.GetKey();

            HttpClient MakeClient(string key, string host)
            {
                var c = localFactory.CreateClient();
                c.DefaultRequestHeaders.Add("X-API-KEY", key);
                c.DefaultRequestHeaders.Host = host;
                return c;
            }

            // Cliente remoto autenticado pelo QR consegue trocar pela chave individual via /api/pairing/claim.
            using var remoteClient = MakeClient(masterKey, host: "192.168.1.50:4787");
            var claimResp = await remoteClient.PostAsJsonAsync("/api/pairing/claim", new { name = "Moto Test", platform = "android" });
            Assert.Equal(HttpStatusCode.OK, claimResp.StatusCode);
            var claimed = await claimResp.Content.ReadFromJsonAsync<JsonElement>();
            var deviceId = claimed.GetProperty("id").GetString()!;
            var deviceKey = claimed.GetProperty("key").GetString()!;
            Assert.False(string.IsNullOrWhiteSpace(deviceId));
            Assert.False(string.IsNullOrWhiteSpace(deviceKey));
            Assert.NotEqual(masterKey, deviceKey);

            try
            {
                // Chave individual autentica endpoints protegidos normalmente e /api/system/info expoe HTTPS.
                using var deviceClient = MakeClient(deviceKey, host: "192.168.1.50:4787");
                var pingAuth = await deviceClient.GetAsync("/api/system/info");
                Assert.Equal(HttpStatusCode.OK, pingAuth.StatusCode);
                var infoJson = await pingAuth.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(infoJson.GetProperty("httpsPort").GetInt32() > 0);
                Assert.Equal(64, infoJson.GetProperty("certFingerprint").GetString()!.Length);

                // Re-chamar /api/pairing/claim com chave individual nao cria dispositivo duplicado.
                var countBefore = PairedDeviceStore.List().Count;
                var reClaim = await deviceClient.PostAsJsonAsync("/api/pairing/claim", new { name = "Moto Test", platform = "android" });
                Assert.Equal(HttpStatusCode.OK, reClaim.StatusCode);
                var reClaimJson = await reClaim.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(reClaimJson.GetProperty("alreadyClaimed").GetBoolean());
                Assert.Equal(deviceId, reClaimJson.GetProperty("id").GetString());
                Assert.Equal(countBefore, PairedDeviceStore.List().Count);

                // Mas listar/revogar dispositivos a partir de host remoto retorna 403.
                var remoteList = await deviceClient.GetAsync("/api/devices");
                Assert.Equal(HttpStatusCode.Forbidden, remoteList.StatusCode);
                var remoteRevoke = await deviceClient.DeleteAsync($"/api/devices/{deviceId}");
                Assert.Equal(HttpStatusCode.Forbidden, remoteRevoke.StatusCode);

                // Do proprio PC (localhost + loopback), lista (sem expor chaves!) e revoga.
                using var localClient = MakeClient(masterKey, host: "localhost:4787");
                var listResp = await localClient.GetAsync("/api/devices");
                Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
                var listJson = await listResp.Content.ReadAsStringAsync();
                Assert.Contains(deviceId, listJson);
                Assert.DoesNotContain(deviceKey, listJson); // chave NUNCA vaza na listagem

                var delResp = await localClient.DeleteAsync($"/api/devices/{deviceId}");
                Assert.Equal(HttpStatusCode.OK, delResp.StatusCode);

                // Apos revogar, a chave do dispositivo deixa de funcionar imediatamente (401).
                var afterRevoke = await deviceClient.GetAsync("/api/system/info");
                Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
            }
            finally
            {
                PairedDeviceStore.Revoke(deviceId);
            }
        }
    }
}
