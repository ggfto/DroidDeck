using System.Reflection;
using System.IO;
using System.Net;
using DroidDeck.Lib;
using DroidDeck.Lib.Tray;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.OpenApi;
using NLog.Extensions.Logging;

namespace DroidDeck
{
    public class Program
    {
        public static readonly AppUpdater Updater = new();

        internal static bool FirstRunAfterInstall { get; set; }

        [STAThread]
        public static void Main(string[] args)
        {
            // Precisa ser a primeira coisa: o instalador/atualizador do Velopack chama o
            // proprio exe com argumentos de hook e espera que ele saia logo. Fora de uma
            // copia instalada (zip, dotnet run) nao faz nada.
            var velopack = Velopack.VelopackApp.Build()
                .OnFirstRun(_ => FirstRunAfterInstall = true);
            if (OperatingSystem.IsWindows())
                velopack.OnBeforeUninstallFastCallback(_ => TrayApp.RemoveAutoStartIfOurs());
            velopack.Run();

            Lib.Log.DropOversizedLegacyLog();

            // Bind configurado no Kestrel (HTTP 4787 + HTTPS 4788 autoassinado com pinning) em
            // CreateHostBuilder, salvo quando o usuario definiu ASPNETCORE_URLS explicitamente.

            // Diagnóstico/headless de pareamento: imprime a URI e salva o QR em PNG, depois sai.
            if (args.Contains("--print-pairing"))
            {
                var uri = Lib.PairingInfo.BuildUri();
                Console.WriteLine(uri);
                var pngPath = Path.Combine(Path.GetTempPath(), "droiddeck-pair.png");
                File.WriteAllBytes(pngPath, Lib.PairingInfo.BuildQrPng(uri));
                Console.WriteLine("QR_PNG=" + pngPath);
                return;
            }

            // Uma instancia so. A segunda nao consegue a porta 4787 mas ficava viva na bandeja,
            // e se pegasse a vez no boot disputaria o pipe do Discord e o push da Tuya com a
            // primeira. DROIDDECK_DATA_DIR separa as instancias de teste.
            var instanceName = @"Local\DroidDeck.Instance." +
                (Environment.GetEnvironmentVariable("DROIDDECK_DATA_DIR") ?? "default").Replace('\\', '/');
            using var instance = new Mutex(true, instanceName, out var firstInstance);
            if (!firstInstance) return;

            var headless = args.Contains("--headless") || args.Contains("--no-tray");
            using var cts = new CancellationTokenSource();

            if (headless)
            {
                // Ctrl+C / SIGTERM encerra graciosamente via ConsoleLifetime do host.
                CreateHostBuilder(args).Build().Run();
                return;
            }

            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                try { cts.Cancel(); } catch { }
            };

            using var loggerFactory = LoggerFactory.Create(b =>
            {
                b.AddConsole();
                try { b.AddNLog(); } catch { }
            });

            var host = CreateHostBuilder(args).Build();
            // Quando o PC baixa uma versão nova pelo Velopack, avisa o celular conectado para checar o APK também.
            var hub = host.Services.GetService<Microsoft.AspNetCore.SignalR.IHubContext<Hubs.DeckHub>>();
            if (hub != null)
            {
                Updater.UpdateReady += version =>
                {
                    _ = hub.Clients.All.SendAsync("ReceiveUpdateAvailable", new { version });
                };
            }
            var webTask = host.RunAsync(cts.Token);

            using var trayHost = TrayHostFactory.Create(loggerFactory, headless: false);
            using var trayApp = new TrayApp(trayHost);
            trayApp.Run(cts.Token);

            try { cts.Cancel(); } catch { }
            try { webTask.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        }

        public static IHostBuilder CreateHostBuilder(string[] args)
        {
            // Em dev (dotnet run a partir de DroidDeck/) o wwwroot fonte está no diretório
            // atual; no .exe publicado, ao lado do executável. Preferir o diretório atual
            // evita servir uma cópia velha de bin/ (que o build cria ao copiar o wwwroot).
            var cwd = Directory.GetCurrentDirectory();
            var contentRoot = File.Exists(Path.Combine(cwd, "wwwroot", "index.html"))
                ? cwd
                : AppContext.BaseDirectory;
            return Host.CreateDefaultBuilder(args)
                .UseContentRoot(contentRoot)
                .ConfigureLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddConsole();
                    try
                    {
                        logging.AddNLog();
                    }
                    catch { }
                })
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
                    {
                        webBuilder.ConfigureKestrel(kestrel =>
                        {
                            kestrel.ListenAnyIP(Lib.PairingInfo.Port);
                            var httpsPort = Lib.PairingInfo.HttpsPort;
                            if (httpsPort > 0 && DroidDeck.Auth.LocalTlsCertProvider.GetCertificate() is { } cert)
                            {
                                try
                                {
                                    kestrel.ListenAnyIP(httpsPort, listen => listen.UseHttps(cert));
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine($"[HTTPS] Porta {httpsPort} indisponivel: {ex.Message}");
                                }
                            }
                        });
                    }
                    webBuilder.ConfigureServices(services =>
                    {
                        // Variáveis de app/versão
                        services.AddControllers()
                                .AddJsonOptions(options =>
                                {
                                    options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
                                    options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
                                });

                        // Authentication: API Key
                        services.AddAuthentication("ApiKey")
                                .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, DroidDeck.Auth.ApiKeyAuthenticationHandler>("ApiKey", null);
                        services.AddAuthorization(options =>
                        {
                            // Exige a API key em TODOS os endpoints, exceto os marcados [AllowAnonymous].
                            options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                                .RequireAuthenticatedUser()
                                .Build();
                        });

#if WINDOWS
                        services.AddSingleton<DroidDeck.Audio.IAudioDeviceEnumerator, DroidDeck.Audio.NAudioDeviceEnumerator>();
#else
                        services.AddSingleton<DroidDeck.Audio.IAudioDeviceEnumerator, DroidDeck.Audio.NullAudioDeviceEnumerator>();
#endif
                        services.AddSingleton<DroidDeck.Services.MixerService>();
                        // Cliente HTTP p/ integrações externas (ex.: busca de sons no MyInstants).
                        services.AddHttpClient();

                        // Conditional Discovery registration (respects env/config)
                        try
                        {
                            var cfg = new ConfigurationBuilder()
                                        .AddJsonFile("appsettings.json", optional: true)
                                        .AddEnvironmentVariables()
                                        .Build();
                            var enableDiscovery = cfg["EnableDiscovery"];
                            if (!string.IsNullOrEmpty(enableDiscovery) && enableDiscovery.ToLowerInvariant() == "true")
                            {
                                services.AddHostedService<DroidDeck.Lib.DiscoveryServer>();
                                Console.WriteLine("[Discovery] Serviço registrado.");
                            }
                            else
                            {
                                Console.WriteLine("[Discovery] Serviço desativado (config).");
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[Discovery] Erro lendo config: {ex.Message}");
                        }

                        services.AddSwaggerGen(c =>
                        {
                            string appName = Assembly.GetExecutingAssembly().GetName().Name!;
                            string version = "v" + Assembly.GetExecutingAssembly().GetName().Version!.ToString().Replace(".", "").Replace("0", "");
                            c.SwaggerDoc("v1", new OpenApiInfo { Title = appName, Version = version });
                        });
                        services.AddCors(options =>
                        {
                            options.AddPolicy(name: "_myAllowSpecificOrigins", policy =>
                            {
                                // SEGURANÇA: não refletir qualquer origem. Só o próprio host
                                // (loopback) e IPs de LAN privada — que é de onde o configurador
                                // web legítimo roda. Sites públicos (evil.com) são barrados, o que
                                // impede um site que a vítima visite de ler respostas da API.
                                // Sem AllowCredentials: a auth é por header X-API-KEY, não cookie.
                                policy.SetIsOriginAllowed(IsLocalOrLanOrigin)
                                      .AllowAnyHeader()
                                      .AllowAnyMethod();
                            });
                        });

                        // Servicos do DroidDeck, por area (ver ServiceRegistration.cs).
                        services.AddDeckCore()
                                .AddActionProviders()
                                .AddIntegrations();

                        services.AddSignalR();
                    });

                    webBuilder.Configure(app =>
                    {
                        var env = app.ApplicationServices.GetRequiredService<IHostEnvironment>();
                        string appName = Assembly.GetExecutingAssembly().GetName().Name!;
                        string version = "v" + Assembly.GetExecutingAssembly().GetName().Version!.ToString().Replace(".", "").Replace("0", "");

                        if (env.IsDevelopment())
                        {
                            app.UseDeveloperExceptionPage();
                            app.UseSwagger();
                            app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", $"{appName} {version}"));
                        }

                        // Idioma da resposta (Accept-Language) para L.T.
                        app.UseLanguage();

                        // No localhost o configurador recebe a chave sozinho: outro site nao pode
                        // coloca-lo num iframe e aproveitar os cliques de quem usa o PC. Pela
                        // rede nao ha chave automatica, e um painel pode continuar embutindo.
                        app.Use((context, next) =>
                        {
                            if (DroidDeck.Services.ActionPolicy.IsLoopbackHost(context.Request.Host))
                            {
                                context.Response.Headers.XFrameOptions = "SAMEORIGIN";
                                context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'self'";
                            }
                            return next();
                        });

                        // Enable static files for Web Editor
                        app.UseWebBuildStamp(app.ApplicationServices.GetRequiredService<IWebHostEnvironment>());
                        app.UseDefaultFiles();
                        // Sem Cache-Control o navegador guarda por um tempo que ele mesmo
                        // estima, e depois de uma atualizacao misturava o JS novo com a fonte
                        // de icones antiga (enxuta pelo build): icone novo saia em branco.
                        // no-cache revalida pelo ETag: em localhost custa um 304.
                        app.UseStaticFiles(new StaticFileOptions
                        {
                            OnPrepareResponse = ctx =>
                                ctx.Context.Response.Headers.CacheControl = "no-cache",
                        });

                        app.UseRouting();
                        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
                        app.UseCors("_myAllowSpecificOrigins"); // CORS em qualquer ambiente (web client)
                        app.UseAuthentication();
                        app.UseAuthorization();
                        app.UseEndpoints(endpoints =>
                        {
                            // Endpoint anônimo para o app checar conectividade (antes de ter a chave).
                            endpoints.MapGet("/api/ping", () =>
                                Microsoft.AspNetCore.Http.Results.Ok(new { ok = true, name = Environment.MachineName }))
                                .AllowAnonymous();

                            // Entrega a API key APENAS para quem acessa via loopback (o próprio PC).
                            // Deixa o configurador web (servido pelo PC) autenticar sem QR.
                            endpoints.MapGet("/api/pairing/local-key", (Microsoft.AspNetCore.Http.HttpContext ctx) =>
                            {
                                // Loopback que vem do adb e um celular pelo USB: qualquer app dele
                                // alcança o 127.0.0.1:4787 enquanto o encaminhamento existe.
                                if (!DroidDeck.Services.ActionPolicy.IsLocal(ctx.Connection) ||
                                    !DroidDeck.Services.ActionPolicy.IsLoopbackHost(ctx.Request.Host))
                                    return Microsoft.AspNetCore.Http.Results.StatusCode(403);

                                // SEGURANÇA: bloqueia leitura por site cross-site (o navegador da
                                // vítima faz fetch a partir de 127.0.0.1, mas o browser marca a
                                // requisição). Sec-Fetch-Site é um header proibido — JS não forja.
                                // Fetch de outro site vem "cross-site"; o configurador servido aqui
                                // vem "same-origin"/"none". Sem esse gate, qualquer site leria a chave.
                                var secFetchSite = ctx.Request.Headers["Sec-Fetch-Site"].ToString();
                                if (!string.IsNullOrEmpty(secFetchSite) &&
                                    secFetchSite != "same-origin" && secFetchSite != "none")
                                    return Microsoft.AspNetCore.Http.Results.StatusCode(403);
                                var origin = ctx.Request.Headers["Origin"].ToString();
                                if (!string.IsNullOrEmpty(origin) && !IsLocalOrLanOrigin(origin))
                                    return Microsoft.AspNetCore.Http.Results.StatusCode(403);

                                return Microsoft.AspNetCore.Http.Results.Ok(new { key = DroidDeck.Auth.ApiKeyProvider.GetKey() });
                            }).AllowAnonymous();

                            // Tela local de pareamento por QR (substitui a antiga janela WinForms frmPairing).
                            // Só acessível a partir do próprio PC (loopback real, não USB/LAN).
                            endpoints.MapGet("/pair", (Microsoft.AspNetCore.Http.HttpContext ctx) =>
                            {
                                if (!DroidDeck.Services.ActionPolicy.IsLocal(ctx.Connection) ||
                                    !DroidDeck.Services.ActionPolicy.IsLoopbackHost(ctx.Request.Host))
                                    return Microsoft.AspNetCore.Http.Results.StatusCode(403);

                                var appUri = Lib.PairingInfo.BuildUri();
                                var webUrl = Lib.PairingInfo.BuildBrowserUrl();
                                var appQr = Convert.ToBase64String(Lib.PairingInfo.BuildQrPng(appUri, 8));
                                var webQr = Convert.ToBase64String(Lib.PairingInfo.BuildQrPng(webUrl, 8));
                                var ip = Lib.NetworkInfo.GetLanIp();
                                var key = DroidDeck.Auth.ApiKeyProvider.GetKey();
                                var html = BuildPairingHtml(appQr, webQr, webUrl, $"{ip}:{Lib.PairingInfo.Port}", key);
                                return Microsoft.AspNetCore.Http.Results.Content(html, "text/html; charset=utf-8");
                            }).AllowAnonymous();

                            endpoints.MapControllers();
                            endpoints.MapHub<DroidDeck.Hubs.DeckHub>("/deckHub");
                        });
                    });
                });
        }

        private static string BuildPairingHtml(string appQrBase64, string webQrBase64, string webUrl, string hostPort, string key)
        {
            var title = WebUtility.HtmlEncode(L.T("DroidDeck — Parear dispositivo"));
            var appTitle = WebUtility.HtmlEncode(L.T("App Android"));
            var appDesc = WebUtility.HtmlEncode(L.T("No app DroidDeck, vá em Configurar → Parear (QR)\ne escaneie este código para conectar com segurança.")).Replace("\n", "<br>");
            var webTitle = WebUtility.HtmlEncode(L.T("Abrir no navegador"));
            var webDesc = WebUtility.HtmlEncode(L.T("Aponte a câmera do iPhone, iPad ou tablet para este código:\no deck abre no navegador, sem instalar nada.")).Replace("\n", "<br>");
            var copyLabel = WebUtility.HtmlEncode(L.T("Copiar o endereço (para abrir em outro PC)"));
            var copiedLabel = System.Text.Json.JsonSerializer.Serialize(L.T("Endereço copiado"));
            var webUrlJs = System.Text.Json.JsonSerializer.Serialize(webUrl);
            var details = WebUtility.HtmlEncode(L.T("IP: {ip}    Chave: {key}", ("ip", hostPort), ("key", key)));
            return $$"""
<!doctype html>
<html lang="pt-BR">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>{{title}}</title>
<style>
  body { font-family: system-ui, -apple-system, sans-serif; background: #111318; color: #eef2f6; margin: 0; min-height: 100vh; display: flex; flex-direction: column; align-items: center; justify-content: center; padding: 24px; box-sizing: border-box; gap: 20px; }
  .grid { display: flex; flex-wrap: wrap; gap: 24px; justify-content: center; max-width: 760px; }
  .card { background: #1a1e26; border: 1px solid #2b313e; border-radius: 16px; padding: 24px; width: 310px; text-align: center; }
  h2 { margin: 0 0 8px; font-size: 18px; }
  p { margin: 0 0 18px; font-size: 13px; color: #9aa5b5; line-height: 1.45; }
  img { width: 220px; height: 220px; background: #fff; padding: 10px; border-radius: 12px; }
  button { margin-top: 14px; background: #2b3446; color: #eef2f6; border: 1px solid #3c475e; border-radius: 8px; padding: 8px 14px; cursor: pointer; font-size: 13px; }
  button:hover { background: #364157; }
  .details { font-family: ui-monospace, Consolas, monospace; font-size: 13px; color: #9aa5b5; background: #1a1e26; border: 1px solid #2b313e; border-radius: 10px; padding: 10px 16px; }
</style>
</head>
<body>
  <div class="grid">
    <div class="card">
      <h2>{{appTitle}}</h2>
      <p>{{appDesc}}</p>
      <img src="data:image/png;base64,{{appQrBase64}}" alt="QR App">
    </div>
    <div class="card">
      <h2>{{webTitle}}</h2>
      <p>{{webDesc}}</p>
      <img src="data:image/png;base64,{{webQrBase64}}" alt="QR Web">
      <div><button id="copyBtn" type="button">{{copyLabel}}</button></div>
    </div>
  </div>
  <div class="details">{{details}}</div>
  <script>
    const btn = document.getElementById('copyBtn');
    btn.addEventListener('click', async () => {
      try { await navigator.clipboard.writeText({{webUrlJs}}); btn.textContent = {{copiedLabel}}; } catch {}
    });
  </script>
</body>
</html>
""";
        }

        /// <summary>
        /// True se a origem (header Origin de uma requisição de navegador) é o próprio PC
        /// (loopback) ou um IP de LAN privada — de onde o configurador web legítimo roda.
        /// Hostnames públicos (ex.: evil.com) retornam false, barrando CORS de sites externos.
        /// </summary>
        private static bool IsLocalOrLanOrigin(string origin)
        {
            if (string.IsNullOrEmpty(origin)) return false;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
            if (uri.IsLoopback) return true;
            if (!IPAddress.TryParse(uri.Host, out var ip)) return false; // hostname público → barra
            var b = ip.GetAddressBytes();
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && b.Length == 4)
            {
                return b[0] == 10                                   // 10.0.0.0/8
                    || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)    // 172.16.0.0/12
                    || (b[0] == 192 && b[1] == 168)                 // 192.168.0.0/16
                    || (b[0] == 169 && b[1] == 254)                 // 169.254.0.0/16 (link-local)
                    || b[0] == 127;                                 // 127.0.0.0/8
            }
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal
                    || (b.Length == 16 && (b[0] & 0xFE) == 0xFC);   // fc00::/7 (ULA)
            return false;
        }
    }
}
