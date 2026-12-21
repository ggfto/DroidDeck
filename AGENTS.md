# AGENTS.md — DroidDeck

Instruções para qualquer agente de código (OpenCode, Claude Code via `CLAUDE.md`, etc.) trabalhando
neste repositório. Este arquivo é o **canônico**: `CLAUDE.md` só o importa (`@AGENTS.md`), nada de
duplicar conteúdo entre os dois. Há arquivos irmãos por metade — leia o da área em que for mexer:

- Backend (.NET): [`DroidDeck/AGENTS.md`](DroidDeck/AGENTS.md)
- Frontend (Flutter): [`app/AGENTS.md`](app/AGENTS.md)

## O que é

Transforma um celular Android (ou qualquer navegador: iPhone, iPad, outro PC) num Stream Deck para
um PC Windows. Duas metades obrigatórias, sem nuvem: o app do Windows roda na bandeja e executa as
ações; o celular/navegador é o painel de botões. Não confundir com o outro projeto "DroidDeck" que
roda jogos da Steam no Android — este **controla o PC**.

## Mapa do repo

| Pasta | O que é |
|---|---|
| `DroidDeck/` | Backend C# (.NET 10): bandeja nativa multi-SO (sem WinForms) + ASP.NET Core + SignalR. Serve a API e o configurador web. |
| `app/` | Flutter: runtime no celular **e** configurador web no navegador — o mesmo código. |
| `tests/DroidDeck.Tests` | Testes do backend (xUnit). |
| `app/test/` | Testes do app (Flutter). |
| `scripts/` | Utilitários (`deploy-web.ps1`: build web → `DroidDeck/wwwroot`). |
| `website/` | Landing + documentação MkDocs (EN e PT) publicada no GitHub Pages. |
| `samples/` | Perfis de demonstração/galeria. |

## Contrato entre as metades

- **REST** `/api/...` (porta **4787**, `http://localhost:4787/` no PC) — referência em
  `website/docs/pt/reference/api.md`.
- **SignalR** `/deckHub` — estado do PC empurrado ao cliente (`DroidDeck/Hubs/DeckHub.cs`).
- **Descoberta UDP** porta **7573** (`DroidDeck/Lib/DiscoveryServer.cs`).
- **Pareamento**: QR na bandeja, URI `droiddeck://pair?ip=&port=&key=`; chave de API guardada no PC
  em `%LocalAppData%\DroidDeck\apikey`, comparada em tempo constante (`DroidDeck/Auth/`).

## Comandos

```powershell
# Backend: bandeja + servidor em http://localhost:4787
dotnet run --project DroidDeck
dotnet test DroidDeck.sln              # ou: dotnet test tests/DroidDeck.Tests

# Frontend
cd app
flutter analyze
flutter test
flutter build apk --debug --target-platform android-arm64

# Configurador web: builda o Flutter e copia para DroidDeck/wwwroot (da raiz do repo)
.\scripts\deploy-web.ps1

# Site/docs (website/)
pip install -r website/requirements.txt   # uma vez
cd website; mkdocs serve                  # ou mkdocs build --strict (é o que o CI roda)
```

Requisitos: Windows 10 1809+ (ou Linux/macOS no alvo `net10.0`) com .NET 10 SDK; Flutter stable (o CI fixa `3.47.9` — não assuma que
versão mais nova é segura) + Android SDK/JDK 17 para o APK.

## Regras que valem pras duas metades

- **Segurança primeiro**: ações que executam código ou alcançam a rede a partir do PC (abrir
  programa, atalho, janela, script, HTTP, comando, URL) são **privilegiadas** — só podem ser
  criadas/alteradas no configurador do próprio PC. Celular, mesmo por USB, conta como remoto. Tipo
  novo com esse comportamento entra na lista em `ActionPolicy` (backend). Nunca exponha chave de
  API, IP ou dado pessoal em log, resposta ou tela.
- **Tradução**: todo texto voltado ao usuário passa por `tr("…")` no Dart e `L.T("…")` no C#. A
  chave é o próprio texto em português; traduções em `app/assets/i18n/{pt,en,es,hi}.json` (os
  arquivos são compartilhados pelo app e pelo PC). `en`/`es` são obrigatórios (teste de cobertura);
  texto novo ou alterado sem tradução, ou tradução órfã de texto que sumiu, quebra o build.
- **Documentação em pares**: página nova em `website/docs/` nasce em `en/` **e** `pt/`, com o mesmo
  nome de arquivo, e entra no `nav` do `website/mkdocs.yml`. O CI roda `mkdocs build --strict`.
- **Gerado não se edita**: `DroidDeck/wwwroot/` (build do Flutter, gitignored), `_site/`, `bin/obj`.
  Para mudar o web, mude `app/` e rode `scripts\deploy-web.ps1`.
- **Versão e changelog são automáticos**: release pelo semantic-release a partir de Conventional
  Commits (`feat:`, `fix:`, `docs:`…). Não edite `CHANGELOG.md` nem suba versão à mão
  (`package.json` é só ferramenta de CI, versão `0.0.0` de propósito).
- **Estilo do repo**: comentários em pt-BR, identificadores em inglês. Ao editar um arquivo,
  mantenha o idioma/estilo dele; não reescreva texto existente só por gosto — principalmente
  string traduzível, onde trocar uma vírgula muda a chave de tradução.
- **Voz do produto**: direta, concreta, informal ("você"), sem jargão para quem não é técnico.
  Ver `PRODUCT.md`.

## Antes de concluir uma mudança

```powershell
dotnet test DroidDeck.sln
cd app; flutter analyze; flutter test
```

O CI (`.github/workflows/ci.yml`) roda os três + `mkdocs build --strict`. Se mexeu só em documento
de ajuda ao agente (`AGENTS.md`/`CLAUDE.md`), confira que os caminhos/comandos citados existem.

## Leitura extra

- Arquitetura completa: `website/docs/pt/developers/architecture.md`
- Build/release: `website/docs/pt/developers/building.md`
- Contribuindo: `CONTRIBUTING.md`
