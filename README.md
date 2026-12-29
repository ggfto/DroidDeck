<div align="center">

<img src="website/landing/logo.svg" alt="DroidDeck" width="96" height="96">

# DroidDeck

**Turn an Android phone into a Stream Deck for your Windows PC.**

**English** · [Português](README.pt-BR.md)

[![GitHub stars](https://img.shields.io/github/stars/ggfto/DroidDeck?style=for-the-badge&logo=github&label=Stars&color=f5b301)](https://github.com/ggfto/DroidDeck/stargazers)
[![Latest release](https://img.shields.io/github/v/release/ggfto/DroidDeck?style=for-the-badge&label=Release)](https://github.com/ggfto/DroidDeck/releases/latest)
[![APK downloads](https://img.shields.io/github/downloads/ggfto/DroidDeck/DroidDeck.apk?style=for-the-badge&label=APK%20downloads&displayAssetName=false)](https://github.com/ggfto/DroidDeck/releases)
[![CI](https://img.shields.io/github/actions/workflow/status/ggfto/DroidDeck/ci.yml?branch=main&style=for-the-badge&label=CI)](https://github.com/ggfto/DroidDeck/actions/workflows/ci.yml)
[![License](https://img.shields.io/github/license/ggfto/DroidDeck?style=for-the-badge)](LICENSE)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20on%20Ko--fi-FF5E5B?style=for-the-badge&logo=ko-fi&logoColor=white)](https://ko-fi.com/gfive91)

[**Download**](https://github.com/ggfto/DroidDeck/releases/latest) ·
[**Website**](https://me.gf2.in/DroidDeck/) ·
[**Documentation**](https://me.gf2.in/DroidDeck/docs/) ·
[**Support on Ko-fi**](https://ko-fi.com/gfive91)

</div>

> [!NOTE]
> **Looking for the app that runs Steam games on Android?** That is a different project that happens to
> share the name: [Droid-Deck/DroidDeck](https://github.com/Droid-Deck/DroidDeck). This one turns your
> phone into a **button deck that controls a Windows PC**.

---

Set up a grid of buttons on your phone that fire shortcuts, open apps, control audio and media, drive
Discord and OBS, play sounds and switch your smart lights. The PC side is a small tray app; the phone
talks to it over your local network.

<p align="center">
  <img src="website/docs/assets/demo.gif" alt="DroidDeck on a phone: buttons light up as they are tapped, a timer counts down and live CPU, GPU and network gauges update" width="100%">
</p>

## 💡 Why DroidDeck

- **Free and open source** — no subscription, no limit on the number of buttons or pages.
- **No sign-up, no cloud** — DroidDeck itself needs no account; the phone talks straight to your PC on the local network.
- **Integrations built in** — Discord, OBS, Spotify, Twitch, YouTube, Home Assistant and Tuya work out
  of the box, with live state on the buttons. No plugins to hunt down.
- **Edit on the big screen** — a drag-and-drop configurator in the PC's browser; changes reach the
  phone instantly.
- **Updates itself** — the Windows app installs new versions in the background.

## ✨ Features

| | |
|---|---|
| ⌨️ **Shortcuts, text & apps** | Send key combinations (with a built-in hotkey recorder), type Unicode text with `$(...)` variables, open programs/files/URLs, run PowerShell/Python/`.bat` scripts, chain steps in a multi-action (with conditions), call webhooks and APIs. |
| 🪟 **Windows & DDC/CI monitors** | Switch default audio device (headphones ↔ speakers), cursor **color picker** (HEX/RGB/HSL), window snap/maximize/minimize/move monitor/Super Alt+F4, restart Explorer, clear clipboard, power controls, plus per-monitor **DDC/CI brightness & video input switching** (HDMI/DP/USB-C). |
| ⏱️ **Timers** | Countdown, stopwatch, pomodoro and counters with a live clock on the button. |
| 🎮 **Steam** | Pick an installed game and the button gets its cover; tap to launch it. |
| 🗂️ **Profiles & popup folders** | Android-style **popup folders** with a live 2×2 preview (link to a profile, or open ready-made **Audio/apps**, **Media**, **Camera** and **OBS** popups), classic folders, long-press and double-tap actions, automatic switching by focused app, `.droiddeck` backups and offline mode. |
| 🔊 **Audio mixer** | Mute apps, change device volume, toggle the mic. The phone also has a full per-app mixer. |
| ⏯️ **Media** | Play/pause, next, previous for whatever is playing in Windows (Spotify, browser, players). |
| 📊 **Live monitors** | CPU, GPU, RAM, disk, battery, ping and network gauges that update every second; website status monitor (HTTP code & latency). |
| 💬 **Discord** | Mute/deafen, join channels, voice volume, push-to-talk, per-user volume, native soundboard. |
| 🎥 **OBS & Streamlabs** | OBS Studio and **Streamlabs Desktop**: scenes, recording, streaming, virtual camera, replay buffer, audio mute and show/hide sources — with live state. |
| 👥 **Meetings & Slack** | **Microsoft Teams** (native local WebSocket API with live mute/camera/hand/call state), **Zoom**, **Google Meet** and **Slack** (status, Do Not Disturb, presence). |
| 🎵 **Soundboard** | Search and play sounds from MyInstants, routed to your mic through VB-Cable. |
| 💡 **Smart home** | Home Assistant, and Tuya / Smart Life lights, plugs and switches — toggles, dimmers and colours, with real state. |
| 🎧 **Spotify** | Player, like, shuffle, playlists and the album cover on the button (Premium). |
| 📡 **Twitch & YouTube** | Markers, clips, ads, polls and chat; live status and viewers. |
| 🔁 **Two states & info** | Toggle buttons with their own icon and label; digital & analog clock, monthly calendar and multi-ICS agenda, weather, now playing, notes, RSS feeds, photo frame, Windows notifications, command output and URL values on a button; record macros from the keyboard. |
| 🖱️ **Phone as PC tool** | Use a deck tile as a **trackpad**, **voice dictation** mic or **phone webcam** — native Windows virtual camera (`DroidDeck Camera`, Media Foundation + DirectShow), low-latency binary WebSocket streaming (Android & browser) and a one-tap **privacy filter**. |
| 🧠 **AI tools** | Track plan quotas & tokens across **Claude Code, Codex, OpenCode, Antigravity (`agy`), LiteLLM and FreeLLMAPI**, monitor live AI sessions, and approve tool prompts/forms from the phone (native OpenCode v2.5+ watcher + Claude Code & `agy` hooks). |
| 🎚️ **Sliders, rotary dials & big buttons** | Linear sliders and **native rotary dials** (volume, monitor/light brightness, `$(...)` variables); multi-cell buttons that **deform around other tiles in memory** (L-shapes); animated GIF icons. |
| 🤖 **Automations, steps, feedbacks & remote API** | Press buttons automatically on schedule, app open/close, wake, **Teams meeting start/end**, tally or **variable change**; multi-step cyclic buttons (`1 → 2 → 3`), decoupled visual feedbacks, live `$(...)` variables, plus **HTTP & optional OSC** remote triggers. |
| 🔒 **Local security** | Per-device API keys with one-tap revocation, OS secure storage (`flutter_secure_storage`) and local HTTPS (`4788`) with SHA-256 certificate pinning in the pairing QR. |
| 📥 **Import & share** | Import Elgato Stream Deck profiles, share a profile by link or QR, start from the [profile gallery](https://me.gf2.in/DroidDeck/gallery/). |
| 🖥️ **Several PCs** | Pair one phone with more than one PC and switch from the deck's top bar. |
| 📱 **iPhone, iPad & USB** | Use the deck in any browser (iPhone, iPad, another PC) through a QR code, or connect an Android phone over a USB cable, no Wi-Fi needed. |
| 🎨 **Themes** | Ready-made themes, light/dark mode, accent colour and three button styles. A "deck only" mode opens straight into a full-screen deck, and buttons can vibrate on tap. |

## 📸 Screenshots

<p align="center">
  <img src="website/docs/assets/screenshots/deck-neon.png" alt="Deck with the Neon theme" width="49%">
  <img src="website/docs/assets/screenshots/deck-oled.png" alt="Deck with the OLED theme" width="49%">
</p>
<p align="center">
  <img src="website/docs/assets/screenshots/appearance-top.png" alt="Appearance screen with live preview" width="49%">
  <img src="website/docs/assets/screenshots/appearance-themes.png" alt="Themes, accent colour and button style" width="49%">
</p>

## 🚀 Getting started

**You need both parts:** the desktop app (it does the work) and the phone app (the buttons). The
phone app alone does nothing. On an iPhone or iPad, use the
[deck in the browser](https://me.gf2.in/DroidDeck/docs/getting-started/browser-usb/) or sideload the unsigned `DroidDeck.ipa` (AltStore/SideStore).

**Requirements:** Windows 10 1809+ (64-bit), or Linux/macOS (cross-platform core; Windows-only features like per-app WASAPI mixer, virtual camera and Voicemeeter remain Windows-only) · Android 7.0+ (or iOS 15.5+ / any modern browser) · phone and PC on the same local network, or an Android phone on a USB cable.

1. **PC / Mac** — on **Windows**, download and run `DroidDeck-Setup.exe` from the [latest release](https://github.com/ggfto/DroidDeck/releases/latest) (lives in the system tray and updates itself; prefer portable? use `DroidDeck-win-x64.zip`). On **Linux** (`DroidDeck-linux-x64.tar.gz`) or **macOS** (`DroidDeck-osx-arm64.tar.gz` / `DroidDeck-osx-x64.tar.gz`), extract and run `./DroidDeck`. No .NET install needed.
2. **Phone** — on **Android**, install `DroidDeck.apk` from the same release (in-app update notices, or [add DroidDeck to Obtainium](https://apps.obtainium.imranr.dev/redirect?r=obtainium://add/https://github.com/ggfto/DroidDeck)). On **iPhone/iPad**, open the deck in the browser or sideload `DroidDeck.ipa` (unsigned; a free Apple ID signature lasts 7 days).
3. **Pair** — right-click the tray icon → **Parear dispositivo (QR)…** and scan the code with the app.
4. **Configure** — open `http://localhost:4787/` on the PC to edit your buttons. Changes show up on the phone instantly.

> [!NOTE]
> The app follows the phone's language (English, Portuguese, Spanish, Hindi or Hungarian; anything else gets English). The
> [documentation](https://me.gf2.in/DroidDeck/docs/) is available in English and Portuguese.

Having trouble (SmartScreen, firewall, phone not finding the PC)? See
[Installation](https://me.gf2.in/DroidDeck/docs/getting-started/installation/) and
[Troubleshooting](https://me.gf2.in/DroidDeck/docs/troubleshooting/).

## 🔌 Integrations

| Integration | Guide |
|---|---|
| Discord (uses your own Discord app — ~2 min setup) | [Discord](https://me.gf2.in/DroidDeck/docs/integrations/discord/) |
| OBS Studio (obs-websocket) | [OBS Studio](https://me.gf2.in/DroidDeck/docs/integrations/obs/) |
| Soundboard (MyInstants + VB-Cable) | [Soundboard](https://me.gf2.in/DroidDeck/docs/integrations/soundboard/) |
| Tuya / Smart Life (Nova Digital, Positivo, RSmart, Elgin…) | [Smart home](https://me.gf2.in/DroidDeck/docs/integrations/tuya/) |
| Home Assistant (long-lived token) | [Home Assistant](https://me.gf2.in/DroidDeck/docs/integrations/homeassistant/) |
| Spotify (your own Spotify app, Premium) | [Spotify](https://me.gf2.in/DroidDeck/docs/integrations/spotify/) |
| Twitch (your own Twitch app) | [Twitch](https://me.gf2.in/DroidDeck/docs/integrations/twitch/) |
| YouTube (your own Google OAuth client) | [YouTube](https://me.gf2.in/DroidDeck/docs/integrations/youtube/) |
| Streamer.bot (WebSocket Server) | [Streamer.bot](https://me.gf2.in/DroidDeck/docs/integrations/streamerbot/) |
| VTube Studio (plugin API) | [VTube Studio](https://me.gf2.in/DroidDeck/docs/integrations/vtubestudio/) |
| Voicemeeter (Standard, Banana, Potato) | [Voicemeeter](https://me.gf2.in/DroidDeck/docs/integrations/voicemeeter/) |
| vMix (TCP API, with tally) | [vMix](https://me.gf2.in/DroidDeck/docs/integrations/vmix/) |
| Bitfocus Companion (the phone as a surface) | [Companion](https://me.gf2.in/DroidDeck/docs/integrations/companion/) |
| mAirList and RadioDJ (radio automation) | [Radio](https://me.gf2.in/DroidDeck/docs/integrations/radio/) |
| Full-screen tally and ON AIR | [Tally and ON AIR](https://me.gf2.in/DroidDeck/docs/integrations/tally/) |
| OSC, TCP and UDP (mixing consoles, QLab) | [Network](https://me.gf2.in/DroidDeck/docs/integrations/network/) |
| Philips Hue (Hue Bridge) | [Philips Hue](https://me.gf2.in/DroidDeck/docs/integrations/hue/) |
| Elgato Key Light | [Elgato Key Light](https://me.gf2.in/DroidDeck/docs/integrations/elgato/) |
| Govee (LAN API) | [Govee](https://me.gf2.in/DroidDeck/docs/integrations/govee/) |
| MQTT (your broker) | [MQTT](https://me.gf2.in/DroidDeck/docs/integrations/mqtt/) |
| Per-app mixer & media | [Mixer & media](https://me.gf2.in/DroidDeck/docs/integrations/mixer-media/) |

## 🧩 How it works

```mermaid
flowchart LR
  phone["Android phone<br/>(button grid)"] -- "REST + SignalR<br/>port 4787" --> pc["DroidDeck on Windows<br/>(tray app)"]
  browser["Browser on the PC<br/>(configurator)"] -- "http://localhost:4787" --> pc
  pc --> win["Windows: keys, apps,<br/>audio, media"]
  pc --> ext["Discord · OBS · Tuya<br/>MyInstants"]
```

This is a monorepo with both halves of the project, which evolve together:

```
DroidDeck/
  DroidDeck/  C# backend (.NET 10, dual-target net10.0 + Windows: native tray without WinForms + ASP.NET Core + SignalR). Serves the API and the web configurator.
  app/        Flutter app: phone runtime + web configurator (same codebase).
  tests/      Backend tests.
  scripts/    Utilities (deploy the web build to wwwroot).
  website/    Landing page + documentation (MkDocs, EN/PT) published to GitHub Pages.
```

App and backend share a contract: **REST** (`/api/...`), **SignalR** (`/deckHub`) and **UDP discovery**
(port 7573), authenticated with an API key obtained through QR pairing.

## 🛠️ Building from source

```powershell
# Backend: tray app + web server at http://localhost:4787
dotnet run --project DroidDeck -f net10.0-windows10.0.26100.0   # or -f net10.0 on Linux/macOS

# Web configurator: flutter build web + copy to DroidDeck/wwwroot
.\scripts\deploy-web.ps1

# Android APK
cd app
flutter build apk --debug --target-platform android-arm64
```

Backend modes: default (native tray; pairing QR opens at `http://localhost:4787/pair`), `--headless` (server only), `--print-pairing` (prints the pairing URI/QR and exits).

Full details — architecture, tests, releases with semantic-release — in
[Architecture](https://me.gf2.in/DroidDeck/docs/developers/architecture/) and
[Building from source](https://me.gf2.in/DroidDeck/docs/developers/building/).

## 🤝 Contributing

Issues and pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md). Translating the app into
your language is a great first contribution, and questions and ideas go to
[Discussions](https://github.com/ggfto/DroidDeck/discussions).

If DroidDeck is useful to you, consider leaving a ⭐ — it helps the project reach more people — or [buying me a coffee on Ko-fi](https://ko-fi.com/gfive91).

[![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/gfive91)

## ⭐ Star history

<a href="https://star-history.com/#ggfto/DroidDeck&Date">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=ggfto%2Fdroiddeck&type=Date&theme=dark">
    <img alt="Star history chart" src="https://api.star-history.com/svg?repos=ggfto%2Fdroiddeck&type=Date">
  </picture>
</a>

## 📄 License

[Apache License 2.0](LICENSE).
