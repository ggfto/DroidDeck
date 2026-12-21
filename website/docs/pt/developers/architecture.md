# Arquitetura

O DroidDeck é um monorepo com duas metades que evoluem juntas:

```
DroidDeck/
  DroidDeck/     Backend C# (.NET 10): bandeja nativa multi-SO (sem WinForms) + ASP.NET Core + SignalR. Serve a API e o app web.
  app/           Flutter app: the phone runtime and the web configurator (same code).
  tests/         Backend tests.
  scripts/       Utilities (deploying the web build to wwwroot).
  website/       This documentation and the project's landing page.
```

## Backend (`DroidDeck/`)

- **Host**: `Program.cs` sobe o ASP.NET Core em `0.0.0.0:4787` e a bandeja nativa
  (`Lib/Tray/`: Win32 `Shell_NotifyIconW` no Windows, D-Bus `StatusNotifierItem` no Linux,
  ObjC `NSStatusItem` no macOS), a menos que receba `--headless` / `--no-tray`. O pareamento por
  QR abre em `/pair` (apenas loopback). Os serviços são registrados por área em
  `ServiceRegistration.cs` (`AddDeckCore`, `AddActionProviders`, `AddIntegrations`).
- **Auth**: `Auth/` — autenticação por chave de API (header, bearer ou `access_token` na query),
  com comparação em tempo constante. A chave é gerada em `%LocalAppData%\DroidDeck\apikey`.
- **Ações**: `Actions/` — `IActionProvider` e o schema; `Actions/Providers/` tem os tipos embutidos
  (atalho, mídia, mixer, multiação, timer, Windows, HTTP, Steam…).
- **Integrações**: `Integrations/<Nome>/` — uma pasta por integração, com o serviço, o provedor de ação
  e, quando tem, o controlador e o serviço de reconexão (`Discord`, `Obs`, `Tuya`, `Soundboard`,
  `HomeAssistant`, `Spotify`, `Twitch`, `YouTube`). Todas implementam `IIntegration` (listadas em
  `GET /api/integrations`); as que usam conta herdam de `AccountIntegration` (configuração cifrada,
  OAuth e uma tela de configuração única no app).
- **Controladores**: `Controllers/` — endpoints REST do deck, áudio, mídia, biblioteca, informação e macro.
- **Hub**: `Hubs/DeckHub.cs` — hub SignalR em `/deckHub`; envia o estado aos clientes.
- **Serviços**: `Services/` — o deck em si: `ActionExecutorService` (despacho por tipo),
  `ActionPolicy` (ações privilegiadas), `StreamDeckConfigService` (perfis), `ButtonToggleService`
  (dois estados), `InfoService` (botões de informação), `TimerService`, `ForegroundWatcher`,
  `BackupService`, `SystemMonitorService`, `AiUsageService` (uso e sessões de IA),
  `AiPermissionBroker` (aprovações de IA pelo celular) e `WebsiteStatusService` (status de
  sites e calendário .ics), além dos serviços de áudio e mídia.
- **Idioma**: `Lib/Localization.cs` — `L.T("…")` responde no idioma do pedido, lendo os mesmos `app/assets/i18n/*.json` do app (embutidos no executável); texto sem tradução sai em inglês.
- **Descoberta**: `Lib/DiscoveryServer.cs` — responde no UDP 7573.
- **Web estático**: o build web do Flutter é servido de `wwwroot/`.
- **Multiplataforma (em andamento)**: o backend usa multi-target `net10.0` e
  `net10.0-windows10.0.26100.0`, sem WinForms e com `SkiaSharp` para processamento portável de
  imagens. O núcleo (HTTP, SignalR, perfis, integrações de rede, plugins, redimensionamento) já
  roda em `net10.0`; o que é só do Windows fica atrás de `Lib/PlatformInfo.cs`, `IMediaControl`,
  `IAudioDeviceEnumerator` (`AudioTypes`) e guardas `#if WINDOWS` — mídia WinRT, mixer WASAPI,
  Voicemeeter, contadores de desempenho, WMI, DPAPI, netsh e o watcher de janela em foco degradam
  ou nem registram fora do Windows. Os monitores de rede/disco/ping e a RAM do Linux
  (`/proc/meminfo`) já rodam fora; mídia nativa (MPRIS/MediaRemote), entrada (ydotool/uinput,
  CGEvent) e mixers por SO são os próximos passos, um sistema por vez.

## App (`app/`)

Uma única base de código Flutter, com dois papéis:

- **No navegador** (servido pelo PC), abre o **configurador**: perfis, grade com arrastar e soltar,
  painel de propriedades.
- **No celular**, é o **runtime**: a grade de botões (dimensionada para a tela), a aba Áudio e as
  configurações de pareamento e integrações.

Pontos principais:

Lugares principais:

- `lib/core/droiddeck_client/` — modelos da API (`DeckButton`, perfis…).
- `lib/core/i18n/` — `tr("…")`; os textos ficam em `assets/i18n/<código>.json`, um arquivo por idioma, achados ao abrir o app.
- `lib/src/stream_deck/buttons/` — como cada tipo de ação desenha o botão (`renderers.dart` liga o tipo
  ao desenhista; `button_look.dart` tem o botão comum, o visual de dois estados e os ícones).
- `lib/src/stream_deck/widgets/` — grade, botões de informação e o editor do botão (`editor/` tem as
  seções dele).
- `lib/src/stream_deck/actions/` — seletor de ação, formulário do schema e editores próprios.
- `lib/src/services/signalr_service.dart` — conexão com o hub, com reconexão sem fim.
- `lib/src/connection/` — chaves de conexão e a lista de PCs pareados.
- `lib/src/config/` — telas de configuração (pareamento, aparência, integrações).

## Contrato

O app e o backend compartilham:

- **REST** em `/api/...` — veja [API](../reference/api.md);
- **SignalR** em `/deckHub` — eventos do servidor para o cliente;
- **Descoberta UDP** na porta 7573;
- **URI de pareamento** `droiddeck://pair?ip=&port=&key=`.

## Adicionando um novo tipo de ação

Cada tipo de ação é um **`IActionProvider`** (`DroidDeck/Actions/`). Ele executa a ação e descreve
seus campos num `ActionSchema`; o editor do app monta o formulário a partir de
`GET /api/actions/schema`, então um tipo simples não precisa de nenhum código em Flutter:

1. Implemente `IActionProvider` em `DroidDeck/Actions/Providers/` (`Type`, `Describe()`, `ExecuteAsync()`).
   Os campos são texto, texto longo, número, liga/desliga ou seleção; uma seleção pode carregar as
   opções de um endpoint (`OptionsSource`, com `{campo}` substituído) e qualquer campo pode depender
   de outro (`When`).
2. Registre em `ServiceRegistration.AddActionProviders` (`services.AddSingleton<IActionProvider, MeuProvider>()`).
3. Se tiver estado ao vivo, implemente `IStatefulActionProvider` (`StateEvent`, `GetState()`): o
   `DeckHub` envia ao conectar e o app passa a ouvir.
4. Só se precisar: um desenhista em `app/lib/src/stream_deck/buttons/` (estado ao vivo no botão), uma
   tela própria em `app/lib/src/stream_deck/actions/editors/` (`Editor = "nome"`) ou uma página de configuração.
5. Se executar código ou acessar a rede a partir do PC, inclua o tipo entre os privilegiados do `ActionPolicy`.
