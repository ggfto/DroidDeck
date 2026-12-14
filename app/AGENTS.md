# AGENTS.md — Frontend (`app/`, Flutter)

Uma única base Flutter com dois papéis: **configurador web** (servido pelo PC em
`http://localhost:4787`) e **runtime no celular** (APK Android; iPhone/iPad entram pelo navegador).
Vale tudo do [`AGENTS.md` da raiz](../AGENTS.md); aqui só o que é do frontend.

## Estrutura

- `lib/core/droiddeck_client/` — modelos da API (`DeckButton`, perfis…); `models/` dentro dela.
- `lib/core/i18n/` — `tr("…")`. Textos em `assets/i18n/<código>.json` (um por idioma), lidos ao
  abrir o app; o PC usa os mesmos arquivos.
- `lib/core/theme/` e `lib/core/ui/` — tema e componentes (`ui/molecules/`).
- `lib/src/stream_deck/buttons/` — como cada tipo de ação **desenha** o botão
  (`renderers.dart` liga tipo → desenhista; `button_look.dart` tem o botão comum, o visual de dois
  estados e os ícones).
- `lib/src/stream_deck/widgets/` — grade, botões de informação (`info_deck_button.dart`) e o editor
  do botão (`editor/`, ex.: `info_section.dart` com os campos de "Mostrar no botão").
- `lib/src/stream_deck/actions/` — seletor de ação, formulário montado do schema e editores
  próprios (`actions/editors/`).
- `lib/src/services/signalr_service.dart` — conexão com `/deckHub`, reconexão sem fim.
  Um botão de informação novo = backend (`Services/InfoService.cs`) + desenho aqui +
  seção no `info_section.dart`.
- `lib/src/connection/` — chaves de conexão e lista de PCs pareados. `lib/src/config/` — telas de
  configuração (pareamento, aparência, integrações).

## Rodar e testar

```powershell
cd app
flutter analyze        # CI usa --no-fatal-infos
flutter test           # testes em app/test/
flutter build apk --debug --target-platform android-arm64
```

- Configurador web: **não** há servidor de dev separado — o build vai para o backend:
  `.\scripts\deploy-web.ps1` (da raiz) roda `flutter build web --release` e espelha o resultado em
  `DroidDeck/wwwroot/` (gerado e gitignored; não editar à mão).
- O CI fixa Flutter `3.47.9` (stable mais novo pode exigir outro Gradle e derrubar a release).
- Versão do app é do processo de release — não suba `version:` do `pubspec.yaml` à mão.

## Como as telas nascem

- **Ação simples não precisa de tela nova**: o editor monta o formulário de
  `GET /api/actions/schema` (campos, seleções, dependências vêm do backend). Código Flutter novo só
  quando precisa de: desenho/estado ao vivo no botão (`buttons/`), editor próprio
  (`actions/editors/`, campo `Editor = "nome"` no schema) ou página de configuração da integração.
- **Informação no botão** (`Mostrar no botão`): tipo e parâmetros moram no botão; o desenho fica em
  `info_deck_button.dart`, os campos do editor em `editor/info_section.dart`. Tipos que rodam no PC
  (`command`, `url`) estão na lista `privileged` do `info_section.dart`: no celular aparecem
  travados (só mudam no configurador do PC) — mantenha essa lista em sincronia com o `ActionPolicy`
  do backend ao criar tipo novo.
- Serviços via `Injector.get<T>()` (flutter_getit), como no código existente — siga o padrão do
  arquivo que estiver editando em vez de inventar outro.

## Tradução (neste lado)

`tr('…')` com a **chave = texto em português**; placeholders entre chaves, ex.:
`tr('7 dias: {n}', {'n': valor})`. Strings vizinhas concatenadas contam como um texto só. Mantenha
as chaves `{placeholders}` idênticas ao traduzir. `en`/`es` obrigatórios; arquivo parcial cai para o
inglês no que faltar (ver a regra completa no `AGENTS.md` da raiz).
