using DroidDeck.Actions;
using DroidDeck.Actions.Providers;
using DroidDeck.Integrations;
using DroidDeck.Plugins;
using DroidDeck.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace DroidDeck
{
    /// <summary>
    /// Registro dos servicos do DroidDeck no DI, por area. O Program.cs so chama estes metodos.
    /// </summary>
    public static class ServiceRegistration
    {
        /// <summary>Deck, estado dos botoes e servicos do Windows (audio, midia, janelas).</summary>
        public static IServiceCollection AddDeckCore(this IServiceCollection services)
        {
            services.AddSingleton<IAudioControlService, AudioControlService>();
            services.AddSingleton<IAppActivator, AppActivator>();
#if WINDOWS
            services.AddSingleton<IMediaControl, MediaControlService>();
#else
            services.AddSingleton<IMediaControl, DroidDeck.Lib.Media.NullMediaControl>();
#endif
            services.AddSingleton<StreamDeckConfigService>();
            services.AddSingleton<ActionExecutorService>();
            services.AddHostedService<SystemMonitorService>();
            services.AddSingleton<SteamLibrary>();
            services.AddSingleton<ThemeService>();
            services.AddSingleton<IconPackService>();
            services.AddSingleton<BackupService>();
            services.AddSingleton<ButtonToggleService>();
            services.AddSingleton<ButtonStepService>();
            services.AddSingleton<VariableService>();
            services.AddHostedService<OscReceiverService>();
            services.AddSingleton<Conditions>();
            services.AddSingleton<Lib.Input.MacroRecorder>();
            services.AddHostedSingleton<TimerService>();
            services.AddSingleton<AiUsageService>();
            services.AddSingleton<AiSessionsService>();
            services.AddSingleton<WebsiteStatusService>();
            services.AddSingleton<WebcamStreamService>();
            services.AddHostedSingleton<Lib.Webcam.VirtualCameraManager>();
            services.AddSingleton<AiPermissionBroker>(sp => new AiPermissionBroker(sp.GetRequiredService<IHubContext<DroidDeck.Hubs.DeckHub>>()));
            services.AddHostedService<OpencodePermissionWatcher>();
            services.AddHostedSingleton<InfoService>();
            services.AddHostedSingleton<ForegroundWatcher>();
            services.AddHostedSingleton<Lib.UsbBridge>();
            services.AddHostedSingleton<TriggerService>();
            // Plugins do Stream Deck (experimental): sem o usuario ligar, nao faz nada.
            services.AddHostedSingleton<PluginManager>();
            return services;
        }

        /// <summary>
        /// Tipos de acao do deck (ver Actions/IActionProvider.cs). A ordem aqui e a ordem do
        /// seletor de tipo no editor; as integracoes entram em <see cref="AddIntegrations"/>.
        /// </summary>
        public static IServiceCollection AddActionProviders(this IServiceCollection services)
        {
            services.AddSingleton<IActionProvider, KeyProvider>();
            services.AddSingleton<IActionProvider, HotkeyProvider>();
            services.AddSingleton<IActionProvider, TextProvider>();
            services.AddSingleton<IActionProvider, LaunchAppProvider>();
            services.AddSingleton<IActionProvider, ActivateWindowProvider>();
            services.AddSingleton<IActionProvider, MediaProvider>();
            services.AddSingleton<IActionProvider, WebcamProvider>();
            services.AddSingleton<IActionProvider, MixerProvider>();
            services.AddSingleton<IActionProvider, MultiProvider>();
            services.AddSingleton<IActionProvider, DiscordProvider>();
            services.AddSingleton<IActionProvider, ObsProvider>();
            services.AddSingleton<IActionProvider, SoundboardProvider>();
            services.AddSingleton<IActionProvider, TuyaProvider>();
            // Ações próprias do Windows (dispositivo de áudio padrão, travar, suspender):
            // fora do Windows nem entram no seletor (ver Lib/PlatformInfo).
            if (Lib.PlatformInfo.IsWindows)
            {
                services.AddSingleton<IActionProvider, WindowsProvider>();
                services.AddSingleton<IActionProvider, MonitorProvider>();
            }
            services.AddSingleton<IActionProvider, ProcessProvider>();
            services.AddSingleton<IActionProvider, HttpProvider>();
            services.AddSingleton<IActionProvider, NetworkProvider>();
            services.AddSingleton<IActionProvider, ScriptProvider>();
            services.AddSingleton<IActionProvider, TimerProvider>();
            services.AddSingleton<IActionProvider, VariableProvider>();
            services.AddSingleton<IActionProvider, SteamProvider>();
            services.AddSingleton<IActionProvider, HomeAssistantProvider>();
            services.AddSingleton<IActionProvider, SpotifyProvider>();
            services.AddSingleton<IActionProvider, TwitchProvider>();
            services.AddSingleton<IActionProvider, YouTubeProvider>();
            services.AddSingleton<IActionProvider, StreamerBotProvider>();
            services.AddSingleton<IActionProvider, VTubeStudioProvider>();
            if (Lib.PlatformInfo.IsWindows)
                services.AddSingleton<IActionProvider, VoicemeeterProvider>();
            services.AddSingleton<IActionProvider, HueProvider>();
            services.AddSingleton<IActionProvider, KeyLightProvider>();
            services.AddSingleton<IActionProvider, GoveeProvider>();
            services.AddSingleton<IActionProvider, MqttProvider>();
            services.AddSingleton<IActionProvider, TallyProvider>();
            services.AddSingleton<IActionProvider, VmixProvider>();
            services.AddSingleton<IActionProvider, CompanionProvider>();
            services.AddSingleton<IActionProvider, MairlistProvider>();
            services.AddSingleton<IActionProvider, RadioDjProvider>();
            services.AddSingleton<IActionProvider, MeetingProvider>();
            services.AddSingleton<IActionProvider, SlackProvider>();
            services.AddSingleton<IActionProvider, StreamlabsProvider>();
            services.AddSingleton<IActionProvider, PluginActionProvider>();
            services.AddSingleton<PluginHoldService>();
            foreach (var clientOnly in ClientOnlyProvider.All())
                services.AddSingleton(clientOnly);
            return services;
        }

        /// <summary>Integracoes: cada uma tambem entra na lista comum (<see cref="IIntegration"/>).</summary>
        public static IServiceCollection AddIntegrations(this IServiceCollection services)
        {
            // Com controlador proprio e servico de reconexao.
            services.AddIntegration<DiscordRpcService>();
            services.AddHostedService<DiscordAutoConnect>();
            services.AddIntegration<ObsService>();
            services.AddHostedService<ObsAutoConnect>();
            services.AddIntegration<TuyaService>();
            services.AddHostedService<TuyaAutoConnect>();
            services.AddIntegration<SoundboardService>();

            // Com conta: tela de configuracao comum em /api/integrations/{nome}.
            services.AddAccountIntegration<HomeAssistantIntegration>();
            services.AddAccountIntegration<SpotifyIntegration>();
            services.AddAccountIntegration<TwitchIntegration>();
            services.AddAccountIntegration<YouTubeIntegration>();

            // Locais, sem conta na nuvem: com tela (pareamento, broker, endereco)...
            services.AddAccountIntegration<HueIntegration>();
            services.AddAccountIntegration<MqttIntegration>();
            services.AddAccountIntegration<StreamerBotIntegration>();
            services.AddAccountIntegration<VTubeStudioIntegration>();
            services.AddAccountIntegration<VmixIntegration>();
            services.AddAccountIntegration<CompanionIntegration>();
            services.AddAccountIntegration<MairlistIntegration>();
            services.AddAccountIntegration<RadioDjIntegration>();
            services.AddAccountIntegration<TeamsIntegration>();
            services.AddAccountIntegration<SlackIntegration>();
            services.AddAccountIntegration<StreamlabsIntegration>();
            // ...e sem tela nenhuma (o IP vai em cada botao). O Voicemeeter é
            // um app só do Windows (DLL própria), então o registro é dele também.
            if (Lib.PlatformInfo.IsWindows)
            {
                services.AddSingleton<IVoicemeeterApi, VoicemeeterRemote>();
                services.AddSingleton<MicHoldService>();
            }
            else
            {
                // Quem injeta a API (TallyService, provedor) existe em todo sistema.
                services.AddSingleton<IVoicemeeterApi, NullVoicemeeterApi>();
            }
            services.AddHostedSingleton<TallyService>();
            services.AddSingleton<GoveeLan>();
            return services;
        }

        private static void AddIntegration<T>(this IServiceCollection services) where T : class, IIntegration
        {
            services.AddSingleton<T>();
            services.AddSingleton<IIntegration>(sp => sp.GetRequiredService<T>());
        }

        private static void AddAccountIntegration<T>(this IServiceCollection services) where T : AccountIntegration
        {
            services.AddIntegration<T>();
            services.AddSingleton<AccountIntegration>(sp => sp.GetRequiredService<T>());
            services.AddHostedService(sp => sp.GetRequiredService<T>());
        }

        /// <summary>Servico em segundo plano que outros tambem injetam (uma instancia so).</summary>
        private static void AddHostedSingleton<T>(this IServiceCollection services)
            where T : class, Microsoft.Extensions.Hosting.IHostedService
        {
            services.AddSingleton<T>();
            services.AddHostedService(sp => sp.GetRequiredService<T>());
        }
    }
}
