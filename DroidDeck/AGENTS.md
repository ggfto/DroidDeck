# AGENTS.md — Backend (`DroidDeck/`)

Backend C# (.NET 10): bandeja nativa multi-SO (`Lib/Tray/`, sem WinForms) + ASP.NET Core + SignalR. Vale tudo do
[`AGENTS.md` da raiz](../AGENTS.md); aqui só o que é do backend.

## Estrutura

- `Program.cs` — sobe o ASP.NET Core em `0.0.0.0:4787` e a bandeja nativa (`Lib/Tray/`), salvo com
  `--headless`/`--no-tray`. `--print-pairing` imprime a URI/QR de pareamento e sai; `/pair` abre o QR no navegador local.
- `ServiceRegistration.cs` — registro de DI por área: `AddDeckCore`, `AddActionProviders`,
  `AddIntegrations`. O `Program.cs` só chama estes métodos; serviço novo registra aqui. A **ordem**
  dos `IActionProvider` é a ordem no seletor de tipo do editor.
- `Actions/` — `IActionProvider` + `ActionSchema`; `Actions/Providers/` tem os tipos embutidos
  (atalho, mídia, mixer, multiação, timer, Windows, HTTP, Steam…).
- `Integrations/<Nome>/` — uma pasta por integração: serviço, provedor de ação e, quando tem,
  controlador e reconexão. Todas implementam `IIntegration` (aparecem em `GET /api/integrations`);
  as que usam conta herdam de `AccountIntegration` (configuração cifrada, OAuth, tela única no app).
- `Controllers/` — endpoints REST. `Hubs/DeckHub.cs` — SignalR em `/deckHub`.
- `Services/` — o deck em si: `ActionExecutorService` (despacho), `ActionPolicy` (privilegiadas),
  `StreamDeckConfigService` (perfis), `ButtonToggleService`, `InfoService` (botões de informação),
  `AiUsageService` (uso de IA), `TimerService`, `SystemMonitorService`, áudio/mídia…
- `Auth/` — chave de API (header, bearer ou `access_token` na query), comparação em tempo constante.
- `Lib/` — `Localization.cs` (`L.T`), `DiscoveryServer.cs` (UDP 7573), `PairingInfo.cs`, USB, firewall…
- `wwwroot/` — **gerado** pelo build web do Flutter (`scripts\deploy-web.ps1`). Não editar à mão.

## Rodar e testar

```powershell
dotnet run --project DroidDeck        # da raiz do repo; ou: cd DroidDeck; dotnet run
dotnet build DroidDeck.sln -c Debug
dotnet test DroidDeck.sln             # testes em tests/DroidDeck.Tests (xUnit)
```

- Swagger só com `ASPNETCORE_ENVIRONMENT=Development` → `/swagger`.
- Os testes nunca tocam dados reais: um module initializer (`TestEnvironment`) aponta as pastas de
  dados para um diretório temporário via `DROIDDECK_DATA_DIR`.
- A categoria `RequiresDesktop` (teclado de verdade) exige sessão interativa do Windows: roda só
  local. O CI usa `--filter "Category!=RequiresDesktop"` em `-c Release`.
- ⚠️ **Não use `dotnet build -o <dir>`** neste projeto: corrompe o `obj/` e gera assembly sem os
  recursos embutidos — o app fecha logo ao iniciar.

## Adicionar um tipo de ação

Cada tipo é um `IActionProvider`; o editor do app monta o formulário de `GET /api/actions/schema`,
então tipo simples **não precisa de código Flutter** (detalhe completo em
`website/docs/pt/developers/architecture.md`):

1. Implemente em `Actions/Providers/`: `Type`, `Describe()` (o `ActionSchema`: texto, número,
   liga/desliga, seleção com `OptionsSource` e campo dependente com `When`), `ExecuteAsync()`.
2. Registre em `ServiceRegistration.AddActionProviders`.
3. Estado ao vivo no botão → `IStatefulActionProvider` (`StateEvent`/`GetState()`); o `DeckHub`
   envia ao conectar e o app passa a ouvir.
4. Só se precisar: desenhista em `app/lib/src/stream_deck/buttons/`, editor próprio em
   `app/lib/src/stream_deck/actions/editors/` (`Editor = "nome"`) ou página de configuração.
5. Executa código ou rede a partir do PC → liste o tipo como privilegiado em `ActionPolicy`.

## Integrações

Mesmo esqueleto: pasta `Integrations/<Nome>/`, implementar `IIntegration` e registrar em
`AddIntegrations`. Usa conta/OAuth → herdar de `AccountIntegration` (credencial cifrada, nunca em
texto puro nem em log). Redirects OAuth são `http://127.0.0.1:4787/...` (ver `AccountIntegration`).

## Tradução (neste lado)

`L.T("…")`, `L.Ui`, `L.TOrNull`, `new L.Text`, `new LocalizedException` — o literal é a chave em
português. O teste `LocalizationCoverageTests` lê o código-fonte (Roslyn) e falha se faltar
tradução em `en`/`es` ou se sobrar tradução de texto que não existe mais. Ao mudar um texto,
atualize os JSON em `app/assets/i18n/` na mesma mudança.
