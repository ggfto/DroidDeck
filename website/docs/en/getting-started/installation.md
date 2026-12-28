# Installation

## You need both parts

<div class="dd-parts" markdown>

<div class="dd-part" markdown>
<p class="dd-part__text"><strong>1. DroidDeck for Windows</strong> runs the actions on your PC. It lives in the system tray.</p>

[:material-microsoft-windows: Windows app](https://github.com/ggfto/DroidDeck/releases/latest/download/DroidDeck-Setup.exe){ .md-button .md-button--primary }
</div>

<div class="dd-part" markdown>
<p class="dd-part__text"><strong>2. DroidDeck for Android</strong> is the deck: the buttons you tap. Download it on the phone.</p>

[:material-android: Android app](https://github.com/ggfto/DroidDeck/releases/latest/download/DroidDeck.apk){ .md-button .md-button--primary }
</div>

</div>

Both files are also attached to every [GitHub release](https://github.com/ggfto/DroidDeck/releases/latest), alongside portable builds for **Linux**, **macOS**, and an unsigned **iOS IPA**.
On iPhone/iPad you can also run the deck straight in [any browser](browser-usb.md#browser) with nothing to install.

## Windows

1. Download **`DroidDeck-Setup.exe`**.

    [:material-download: Download DroidDeck-Setup.exe](https://github.com/ggfto/DroidDeck/releases/latest/download/DroidDeck-Setup.exe){ .md-button .md-button--primary }

2. Run it. It installs for the current user (no administrator needed) and adds desktop and Start
   menu shortcuts.

    !!! note "Windows protected your PC?"
        It's safe to run: the installer isn't code-signed yet, so Windows SmartScreen may show
        *"Windows protected your PC"*. Click **More info → Run anyway**.

3. On first run, DroidDeck turns on **Start with Windows** and offers to open the
   [firewall](#firewall) for your local network. Say yes, so the phone can reach the PC.

The app has no window. It lives in the **system tray** (it may be behind the **^** arrow), and a
notification confirms it is running at `http://localhost:4787/`. The build is self-contained, so you
don't need to install .NET.

The installed DroidDeck **updates itself**: it checks the GitHub releases, downloads new versions in
the background and applies them the next time it starts. To update right away, use **Check for
updates** in the tray menu. To uninstall, use Windows *Settings → Apps*.

??? note "Rather not install?"
    The release also has **`DroidDeck-win-x64.zip`**. Extract it to a permanent folder and run
    `DroidDeck.exe`. That copy doesn't update itself: the tray item **Download the latest version…**
    opens the release page.

## Linux and macOS

Each release also includes self-contained tarballs (no .NET installation needed):

- **Linux (x64)**: `DroidDeck-linux-x64.tar.gz`
- **macOS (Apple Silicon)**: `DroidDeck-osx-arm64.tar.gz`
- **macOS (Intel)**: `DroidDeck-osx-x64.tar.gz`

Extract to a folder and run `./DroidDeck` (pass `--headless` for server-only mode or `--print-pairing` to print the pairing URI/QR in the terminal). The web configurator and cross-platform integrations (OBS, Discord, Spotify, Twitch, smart home, timers, HTTP/scripts) work out of the box; Windows-only features (per-app WASAPI mixer, WinRT media, virtual camera and Voicemeeter) remain Windows-only.

## Android

1. On the phone, download **`DroidDeck.apk`**.

    [:material-download: Download DroidDeck.apk](https://github.com/ggfto/DroidDeck/releases/latest/download/DroidDeck.apk){ .md-button .md-button--primary }

2. Open it and allow installing from unknown sources when Android asks.
3. Open **DroidDeck** and continue with [Pairing](pairing.md).

Android 7.0 or later is required. The app needs the camera only to scan pairing QR codes.

!!! tip "Android updates"
    The app checks the GitHub releases for a new version at most once a day and, when it finds
    one, shows a banner on top of the deck. Tapping **Update** downloads the APK and opens the
    Android installer (allow installs from this source the first time); dismissing hides only
    that version. If you prefer, [Obtainium](https://github.com/ImranR98/Obtainium) also works:
    [add DroidDeck to Obtainium](https://apps.obtainium.imranr.dev/redirect?r=obtainium://add/https://github.com/ggfto/DroidDeck).

**Next: [pair the phone with the PC](pairing.md).**

## iPhone and iPad (iOS)

You have two options on iOS:

- **Browser (fastest)**: open the deck in Safari with nothing to install — see [In the browser](browser-usb.md#browser).
- **Native app (`DroidDeck.ipa`)**: each release includes an unsigned `.ipa` (iOS 15.5+) for sideloading with **AltStore** or **SideStore**. With a free Apple ID, the signature lasts 7 days (automatically refreshed by AltStore/SideStore on your local network).

## Tray menu

Right-click the DroidDeck icon in the system tray (it may be behind the **^** arrow):

<figure class="dd-figure" markdown>
![DroidDeck's tray menu: Open in browser, Pair device (QR), Start with Windows, Allow through firewall (local network), USB connection (cable), the version, Check for updates and Exit](../../assets/screenshots/tray-menu-en.png){ .dd-shot width="440" height="412" loading="lazy" }
<figcaption>The tray menu. Ticks show the options that are on.</figcaption>
</figure>

??? note "What each tray item does"

    | Item | What it does |
    |---|---|
    | **Open in browser** | Opens the configurator at `http://localhost:4787/` (double-clicking the icon does the same). |
    | **Pair device (QR)…** | Shows the pairing QR code for the phone. |
    | **Start with Windows** | Starts DroidDeck when you sign in to Windows. |
    | **Allow through firewall (local network)** | Adds the [firewall](#firewall) rules. Ticked when they already exist. |
    | **USB connection (cable)** | Connects an Android phone over a [USB cable](browser-usb.md#usb). |
    | **Check for updates** | Checks for a new version; once one is downloaded it becomes **Restart to update**. |
    | **Exit** | Quits DroidDeck. |

## Firewall

The phone connects to the PC on **TCP 4787**, and automatic server discovery uses **UDP 7573**.
The installer offers to open both on first run. If you skipped it, use the tray item
**Allow through firewall (local network)**. Windows asks for administrator permission, and the rules
only accept devices on your local subnet, even if the Wi-Fi is marked as a Public network.

??? note "Add the rules by hand"
    In an elevated PowerShell:

    ```powershell
    New-NetFirewallRule -DisplayName "DroidDeck (TCP 4787)" -Direction Inbound -Protocol TCP -LocalPort 4787 -RemoteAddress LocalSubnet -Action Allow
    New-NetFirewallRule -DisplayName "DroidDeck discovery (UDP 7573)" -Direction Inbound -Protocol UDP -LocalPort 7573 -RemoteAddress LocalSubnet -Action Allow
    ```
