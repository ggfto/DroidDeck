<div align="center">

<img src="website/landing/logo.svg" alt="DroidDeck" width="96" height="96">

# DroidDeck

**Transforme um celular Android em um Stream Deck para o seu PC com Windows.**

[English](README.md) · **Português**

[![Estrelas no GitHub](https://img.shields.io/github/stars/ggfto/DroidDeck?style=for-the-badge&logo=github&label=Estrelas&color=f5b301)](https://github.com/ggfto/DroidDeck/stargazers)
[![Última versão](https://img.shields.io/github/v/release/ggfto/DroidDeck?style=for-the-badge&label=Vers%C3%A3o)](https://github.com/ggfto/DroidDeck/releases/latest)
[![Downloads do APK](https://img.shields.io/github/downloads/ggfto/DroidDeck/DroidDeck.apk?style=for-the-badge&label=Downloads%20do%20APK&displayAssetName=false)](https://github.com/ggfto/DroidDeck/releases)
[![CI](https://img.shields.io/github/actions/workflow/status/ggfto/DroidDeck/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/ggfto/DroidDeck/actions/workflows/ci.yml)
[![Licença](https://img.shields.io/github/license/ggfto/DroidDeck?style=for-the-badge&label=Licen%C3%A7a)](LICENSE)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Apoie%20no%20Ko--fi-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white)](https://ko-fi.com/gfive91)

[**Baixar**](https://github.com/ggfto/DroidDeck/releases/latest) ·
[**Site**](https://me.gf2.in/DroidDeck/) ·
[**Documentação**](https://me.gf2.in/DroidDeck/docs/pt/) ·
[**Apoie no Ko-fi**](https://ko-fi.com/gfive91)

</div>

> [!NOTE]
> **Procurando o app que roda jogos da Steam no Android?** É outro projeto, que por acaso tem o mesmo
> nome: [Droid-Deck/DroidDeck](https://github.com/Droid-Deck/DroidDeck). Este aqui transforma o celular
> em um **painel de botões que controla um PC com Windows**.

---

Monte uma grade de botões no celular que disparam atalhos, abrem apps, controlam áudio e mídia,
comandam o Discord e o OBS, tocam sons e acendem suas lâmpadas inteligentes. No PC roda um pequeno
app na bandeja do sistema; o celular conversa com ele pela rede local.

<p align="center">
  <img src="website/docs/assets/demo.gif" alt="DroidDeck no celular: os botões acendem ao toque, um timer conta e os medidores de CPU, GPU e rede atualizam ao vivo" width="100%">
</p>

## 💡 Por que o DroidDeck

- **Gratuito e de código aberto** — sem assinatura, sem limite de botões ou páginas.
- **Sem cadastro e sem nuvem** — o DroidDeck não pede conta; o celular fala direto com o seu PC pela rede local.
- **Integrações prontas** — Discord, OBS, Spotify, Twitch, YouTube, Home Assistant e Tuya funcionam de
  fábrica, com o estado ao vivo nos botões. Nada de caçar plugins.
- **Edite na tela grande** — configurador com arrastar e soltar no navegador do PC; as mudanças chegam
  ao celular na hora.
- **Atualiza sozinho** — o app do Windows instala as versões novas em segundo plano.

## ✨ Recursos

| | |
|---|---|
| ⌨️ **Atalhos, texto e apps** | Envie combinações de teclas (com gravador de atalho no editor), digite textos Unicode com variáveis `$(...)`, abra programas/arquivos/URLs, rode scripts PowerShell/Python/`.bat`, encadeie multiações (com condições), chame webhooks e APIs. |
| 🪟 **Windows e monitores DDC/CI** | Troque o áudio padrão (fone ↔ caixa de som), **conta-gotas** sob o cursor (HEX/RGB/HSL), controle de janelas (encaixar, maximizar, outro monitor, Super Alt+F4), reiniciar Explorer, limpar área de transferência, energia, além de **brilho e entrada de vídeo por monitor via DDC/CI** (HDMI/DP/USB-C). |
| ⏱️ **Timers** | Timer, cronômetro, pomodoro e contadores com o relógio ao vivo no botão. |
| 🎮 **Steam** | Escolha um jogo instalado e o botão ganha a capa dele; um toque abre o jogo. |
| 🗂️ **Perfis e pastas popup** | **Pastas popup estilo Android** com prévia 2×2 (linkadas a qualquer perfil ou prontas para **Áudio/apps**, **Mídia**, **Câmera** e **OBS**), pastas tradicionais, toque longo e toque duplo, troca automática pelo app em foco, backup `.droiddeck` e modo offline. |
| 🔊 **Mixer de áudio** | Silencie apps, ajuste o volume de dispositivos, ligue e desligue o microfone. O celular também tem um mixer completo por app. |
| ⏯️ **Mídia** | Tocar/pausar, próxima e anterior para o que estiver tocando no Windows (Spotify, navegador, players). |
| 📊 **Monitores ao vivo** | Medidores de CPU, GPU, RAM, disco, bateria, ping e rede atualizados a cada segundo; monitor de status de sites (HTTP e latência). |
| 💬 **Discord** | Silenciar/ensurdecer, entrar em canais, volume de voz, push-to-talk, volume por usuário, soundboard nativo. |
| 🎥 **OBS e Streamlabs** | OBS Studio e **Streamlabs Desktop**: cenas, gravação, transmissão, câmera virtual, replay buffer, mudo e mostrar/ocultar fontes — com estado ao vivo. |
| 👥 **Reuniões e Slack** | **Microsoft Teams** (API WebSocket local com estado ao vivo de mudo/câmera/mão/chamada), **Zoom**, **Google Meet** e **Slack** (status, Não perturbe, presença). |
| 🎵 **Soundboard** | Busque e toque sons do MyInstants, enviados para o seu microfone pelo VB-Cable. |
| 💡 **Casa inteligente** | Home Assistant, e lâmpadas, tomadas e interruptores Tuya / Smart Life — liga/desliga, brilho e cores, com estado real. |
| 🎧 **Spotify** | Player, curtir, aleatório, playlists e a capa do álbum no botão (Premium). |
| 📡 **Twitch e YouTube** | Marcadores, clipes, anúncios, enquetes e chat; ao vivo e espectadores. |
| 🔁 **Dois estados e informação** | Botões liga/desliga com ícone e rótulo próprios; relógio digital e analógico, calendário do mês e agenda com vários feeds ICS, clima, tocando agora, notas, feed RSS, porta-retratos, notificações do Windows, saída de comando e valores de URL no botão; macros gravadas pelo teclado. |
| 🖱️ **Celular como ferramenta do PC** | Use um botão do deck como **trackpad**, **ditado por voz** ou **webcam do celular** — câmera virtual nativa no Windows (`DroidDeck Camera`, Media Foundation + DirectShow), streaming WebSocket binário (Android e navegador) e **filtro de privacidade** em um toque. |
| 🧠 **Ferramentas de IA** | Acompanhe cotas e tokens de **Claude Code, Codex, OpenCode, Antigravity (`agy`), LiteLLM e FreeLLMAPI**, veja sessões ao vivo e aprove permissões/perguntas pelo celular (watcher nativo para OpenCode v2.5+ e hooks para Claude Code e `agy`). |
| 🎚️ **Sliders, dials rotativos e botões grandes** | Controles deslizantes e **dials rotativos nativos** (volume, brilho de monitor/luzes, variáveis `$(...)`); botões multi-casa que **se deformam em memória** (formato em L); ícones em GIF animado. |
| 🤖 **Automações, passos, feedbacks e controle remoto** | Dispare botões por horário, abrir/fechar app, retorno da suspensão, **início/fim de reunião no Teams**, tally ou **mudança de variável**; botões multi-passo em ciclo (`1 → 2 → 3`), feedbacks visuais desacoplados, variáveis `$(...)` ao vivo e entrada remota por **HTTP e OSC opcional**. |
| 🔒 **Segurança local** | Chaves por dispositivo com revogação instantânea, armazenamento seguro no aparelho (`flutter_secure_storage`) e HTTPS local (`4788`) com pinning SHA-256 no QR de pareamento. |
| 📥 **Importar e compartilhar** | Importe perfis do Stream Deck da Elgato, compartilhe um perfil por link ou QR, comece pela [galeria de perfis](https://me.gf2.in/DroidDeck/gallery/). |
| 🖥️ **Vários PCs** | Um celular pareado com mais de um PC, trocando pela barra do deck. |
| 📱 **iPhone, iPad e USB** | Use o deck em qualquer navegador (iPhone, iPad, outro PC) por um QR code, ou conecte um celular Android pelo cabo USB, sem precisar de Wi-Fi. |
| 🎨 **Temas** | Temas prontos, modo claro/escuro, cor de destaque e três estilos de botão. O modo "só o deck" abre direto no deck em tela cheia, e os botões podem vibrar ao tocar. |

## 📸 Capturas de tela

<p align="center">
  <img src="website/docs/assets/screenshots/deck-neon.png" alt="Deck com o tema Neon" width="49%">
  <img src="website/docs/assets/screenshots/deck-oled.png" alt="Deck com o tema OLED" width="49%">
</p>
<p align="center">
  <img src="website/docs/assets/screenshots/appearance-top.png" alt="Tela Aparência com prévia ao vivo" width="49%">
  <img src="website/docs/assets/screenshots/appearance-themes.png" alt="Temas, cor de destaque e estilo dos botões" width="49%">
</p>

## 🚀 Começando

**Você precisa das duas partes:** o app do computador (que executa as ações) e o app do celular (os
botões). Só o app do celular não faz nada. Num iPhone ou iPad, use o
[deck no navegador](https://me.gf2.in/DroidDeck/docs/pt/getting-started/browser-usb/) ou instale o `DroidDeck.ipa` sem assinatura via AltStore/SideStore.

**Requisitos:** Windows 10 1809+ (64 bits), ou Linux/macOS (núcleo multiplataforma; recursos exclusivos do Windows como mixer WASAPI por app, câmera virtual e Voicemeeter continuam só no Windows) · Android 7.0+ (ou iOS 15.5+ / qualquer navegador moderno) · celular e PC na mesma rede local, ou um celular Android no cabo USB.

1. **PC / Mac** — no **Windows**, baixe e rode o `DroidDeck-Setup.exe` da [versão mais recente](https://github.com/ggfto/DroidDeck/releases/latest) (fica na bandeja do sistema e se atualiza sozinho; prefere sem instalar? use o `DroidDeck-win-x64.zip`). No **Linux** (`DroidDeck-linux-x64.tar.gz`) ou **macOS** (`DroidDeck-osx-arm64.tar.gz` / `DroidDeck-osx-x64.tar.gz`), extraia e execute `./DroidDeck`. Não precisa instalar o .NET.
2. **Celular** — no **Android**, instale o `DroidDeck.apk` da mesma release (o app avisa quando sai versão nova, ou [adicione o DroidDeck ao Obtainium](https://apps.obtainium.imranr.dev/redirect?r=obtainium://add/https://github.com/ggfto/DroidDeck)). No **iPhone/iPad**, abra o deck no navegador ou faça sideload do `DroidDeck.ipa` (sem assinatura; com Apple ID gratuito expira em 7 dias).
3. **Parear** — clique com o botão direito no ícone da bandeja → **Parear dispositivo (QR)…** e escaneie o código com o app.
4. **Configurar** — abra `http://localhost:4787/` no PC para editar seus botões. As mudanças aparecem no celular na hora.

> [!NOTE]
> O app segue o idioma do celular (português, inglês, espanhol, hindi ou húngaro; outros idiomas ficam em inglês). A [documentação](https://me.gf2.in/DroidDeck/docs/pt/) está disponível em português e inglês.

Algum problema (SmartScreen, firewall, celular não encontra o PC)? Veja
[Instalação](https://me.gf2.in/DroidDeck/docs/pt/getting-started/installation/) e
[Solução de problemas](https://me.gf2.in/DroidDeck/docs/pt/troubleshooting/).

## 🔌 Integrações

| Integração | Guia |
|---|---|
| Discord (usa o seu próprio app do Discord — setup de ~2 min) | [Discord](https://me.gf2.in/DroidDeck/docs/pt/integrations/discord/) |
| OBS Studio (obs-websocket) | [OBS Studio](https://me.gf2.in/DroidDeck/docs/pt/integrations/obs/) |
| Soundboard (MyInstants + VB-Cable) | [Soundboard](https://me.gf2.in/DroidDeck/docs/pt/integrations/soundboard/) |
| Tuya / Smart Life (Nova Digital, Positivo, RSmart, Elgin…) | [Casa inteligente](https://me.gf2.in/DroidDeck/docs/pt/integrations/tuya/) |
| Home Assistant (token de longa duração) | [Home Assistant](https://me.gf2.in/DroidDeck/docs/pt/integrations/homeassistant/) |
| Spotify (seu próprio app do Spotify, Premium) | [Spotify](https://me.gf2.in/DroidDeck/docs/pt/integrations/spotify/) |
| Twitch (seu próprio app da Twitch) | [Twitch](https://me.gf2.in/DroidDeck/docs/pt/integrations/twitch/) |
| YouTube (seu próprio cliente OAuth do Google) | [YouTube](https://me.gf2.in/DroidDeck/docs/pt/integrations/youtube/) |
| Streamer.bot (WebSocket Server) | [Streamer.bot](https://me.gf2.in/DroidDeck/docs/pt/integrations/streamerbot/) |
| VTube Studio (API de plugins) | [VTube Studio](https://me.gf2.in/DroidDeck/docs/pt/integrations/vtubestudio/) |
| Voicemeeter (Standard, Banana, Potato) | [Voicemeeter](https://me.gf2.in/DroidDeck/docs/pt/integrations/voicemeeter/) |
| vMix (TCP API, com tally) | [vMix](https://me.gf2.in/DroidDeck/docs/pt/integrations/vmix/) |
| Bitfocus Companion (o celular como superfície) | [Companion](https://me.gf2.in/DroidDeck/docs/pt/integrations/companion/) |
| mAirList e RadioDJ (automação de rádio) | [Rádio](https://me.gf2.in/DroidDeck/docs/pt/integrations/radio/) |
| Tally e ON AIR em tela cheia | [Tally e ON AIR](https://me.gf2.in/DroidDeck/docs/pt/integrations/tally/) |
| OSC, TCP e UDP (mesas de som, QLab) | [Rede](https://me.gf2.in/DroidDeck/docs/pt/integrations/network/) |
| Philips Hue (Hue Bridge) | [Philips Hue](https://me.gf2.in/DroidDeck/docs/pt/integrations/hue/) |
| Elgato Key Light | [Elgato Key Light](https://me.gf2.in/DroidDeck/docs/pt/integrations/elgato/) |
| Govee (API LAN) | [Govee](https://me.gf2.in/DroidDeck/docs/pt/integrations/govee/) |
| MQTT (seu broker) | [MQTT](https://me.gf2.in/DroidDeck/docs/pt/integrations/mqtt/) |
| Mixer por app e mídia | [Mixer e mídia](https://me.gf2.in/DroidDeck/docs/pt/integrations/mixer-media/) |

## 🧩 Como funciona

```mermaid
flowchart LR
  phone["Celular Android<br/>(grade de botões)"] -- "REST + SignalR<br/>porta 4787" --> pc["DroidDeck no Windows<br/>(app de bandeja)"]
  browser["Navegador no PC<br/>(configurador)"] -- "http://localhost:4787" --> pc
  pc --> win["Windows: teclas, apps,<br/>áudio, mídia"]
  pc --> ext["Discord · OBS · Tuya<br/>MyInstants"]
```

Monorepo com as duas metades do projeto, que evoluem juntas:

```
DroidDeck/
  DroidDeck/  Backend C# (.NET 10, dual-target net10.0 + Windows: bandeja nativa sem WinForms + ASP.NET Core + SignalR). Serve a API e o configurador web.
  app/        App Flutter: runtime no celular + configurador web (mesmo código).
  tests/      Testes do backend.
  scripts/    Utilitários (deploy do web para o wwwroot).
  website/    Landing page + documentação (MkDocs, EN/PT) publicadas no GitHub Pages.
```

O app e o backend compartilham um contrato: **REST** (`/api/...`), **SignalR** (`/deckHub`) e
**discovery UDP** (porta 7573), autenticados por uma API key obtida no pareamento por QR.

## 🛠️ Compilando do código-fonte

```powershell
# Backend: app de bandeja + servidor web em http://localhost:4787
dotnet run --project DroidDeck -f net10.0-windows10.0.26100.0   # ou -f net10.0 no Linux/macOS

# Configurador web: flutter build web + copia para DroidDeck/wwwroot
.\scripts\deploy-web.ps1

# APK Android
cd app
flutter build apk --debug --target-platform android-arm64
```

Modos do backend: padrão (bandeja nativa; pareamento QR abre em `http://localhost:4787/pair`), `--headless` (só servidor), `--print-pairing` (imprime a URI/QR de pareamento e sai).

Detalhes completos — arquitetura, testes, releases com semantic-release — em
[Arquitetura](https://me.gf2.in/DroidDeck/docs/pt/developers/architecture/) e
[Compilando do código-fonte](https://me.gf2.in/DroidDeck/docs/pt/developers/building/).

## 🤝 Contribuindo

Issues e pull requests são bem-vindos; veja o [CONTRIBUTING.md](CONTRIBUTING.md) (em inglês). Traduzir o
app para outro idioma é uma ótima primeira contribuição, e dúvidas e ideias vão para as
[Discussions](https://github.com/ggfto/DroidDeck/discussions).

Se o DroidDeck te ajuda, deixe uma ⭐ — isso ajuda o projeto a chegar em mais gente — ou [apoie com um café no Ko-fi](https://ko-fi.com/gfive91).

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/gfive91)

## ⭐ Histórico de estrelas

<a href="https://star-history.com/#ggfto/DroidDeck&Date">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=ggfto%2Fdroiddeck&type=Date&theme=dark">
    <img alt="Gráfico do histórico de estrelas" src="https://api.star-history.com/svg?repos=ggfto%2Fdroiddeck&type=Date">
  </picture>
</a>

## 📄 Licença

[Apache License 2.0](LICENSE).
