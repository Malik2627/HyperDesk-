<p align="center">
  <img src="docs/banner.jpg" width="100%" alt="HyperDesk Banner">
</p>

<p align="center">
  <img src="logo/image.png" width="76" alt="HyperDesk Logo">
</p>

<h1 align="center">HyperDesk</h1>

<p align="center">
  <b>Turn your Android phone into a full-screen PC Command Center, Touchpad, Screen Mirror &amp; Stream Deck.</b><br>
  Real-time PC telemetry, Dynamic Island Control Center, Touch &amp; Sign trackpad, Live Screen &amp; Camera Mirror,<br>
  Capture Center, Biometric Windows Unlock, AI coding monitors &amp; <b>117 widgets</b> across <b>30 templates</b> — over USB or Wi-Fi, with zero cloud.
</p>

<p align="center">
  <a href="https://github.com/Malik2627/HyperDesk-/releases/latest"><img src="https://img.shields.io/github/v/release/Malik2627/HyperDesk-?label=release&color=0ea5e9" alt="Latest Release"></a>
  <img src="https://img.shields.io/badge/Windows%20%C2%B7%20Linux%20%C2%B7%20macOS-.NET%2010-512bd4" alt="Windows, Linux, macOS; .NET 10">
  <img src="https://img.shields.io/badge/Android-9%2B-3ddc84" alt="Android 9+">
  <img src="https://img.shields.io/badge/Widgets-117-8b5cf6" alt="117 Widgets">
  <img src="https://img.shields.io/badge/Templates-30-ec4899" alt="30 Templates">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT License"></a>
</p>

<p align="center">
  <img src="docs/hero.png" width="900" alt="HyperDesk running on Android devices">
</p>

---

## Table of Contents

- [Overview](#overview)
- [Key Highlights & Core Features](#key-highlights--core-features)
  - [1. Command Center & Dynamic Island](#1-command-center--dynamic-island)
  - [2. Touch & Sign (Trackpad, Keyboard, Signature, Whiteboard & Clipboard)](#2-touch--sign-trackpad-keyboard-signature-whiteboard--clipboard)
  - [3. Capture Center (Screenshot & Screen Recording)](#3-capture-center-screenshot--screen-recording)
  - [4. Live Screen & PC Camera Mirror](#4-live-screen--pc-camera-mirror)
  - [5. Remote Power & Biometric Windows Unlock](#5-remote-power--biometric-windows-unlock)
  - [6. Files & Media Transfer + Custom Shortcut Dock](#6-files--media-transfer--custom-shortcut-dock)
  - [7. QR Code Pairing, Multi-PC Switching & Security](#7-qr-code-pairing-multi-pc-switching--security)
  - [8. PC Monitoring, AI Coding Quotas, Control Deck & Rules](#8-pc-monitoring-ai-coding-quotas-control-deck--rules)
- [All App Screenshots](#all-app-screenshots)
  - [HyperDesk 2.0 Command Center & Remote Control Views](#hyperdesk-20-command-center--remote-control-views)
  - [Dashboard Pages, Widgets & Templates](#dashboard-pages-widgets--templates)
- [Installation & Loading Guide](#installation--loading-guide)
  - [Option A: Install from GitHub Release (EXE, APK, ZIP) — Recommended](#option-a-install-from-github-release-exe-apk-zip--recommended)
  - [Option B: Build & Install from Source](#option-b-build--install-from-source)
  - [Pairing & First-Time Connection (Wi-Fi QR & USB)](#pairing--first-time-connection-wi-fi-qr--usb)
- [Widgets & Templates Catalog](#widgets--templates-catalog)
- [Layout Editor, Webhooks & Automation Rules](#layout-editor-webhooks--automation-rules)
- [How It Works (Architecture)](#how-it-works-architecture)
- [Security & Privacy](#security--privacy)
- [FAQ & Troubleshooting](#faq--troubleshooting)
- [Development](#development)
- [License](#license)

---

## Overview

**HyperDesk (v2.0)** consists of two tightly integrated components that communicate directly over your local network or USB cable—with **no external servers, accounts, or cloud telemetry**:

1. **HyperDesk Desktop Agent (`HyperDesk.exe` / .NET 10)** — Runs silently in your Windows system tray (and supports Linux/macOS CLI/service builds), serving the local visual layout editor (`http://127.0.0.1:8765`), capturing system/GPU/AI metrics, executing remote input/power/capture commands, and hosting a pinned-TLS HTTPS endpoint (`:8766`) for Wi-Fi / Tailscale connections.
2. **HyperDesk Android App (`HyperDesk.apk` / Android 9+)** — A full-screen, immersive command panel (`com.phynex.hyperdesk`) with native Android WebView acceleration, hardware camera QR pairing, biometric unlock integration, volume-key page navigation, proximity wake, and an encrypted local proxy (`AgentLink`).

---

## Key Highlights & Core Features

### 1. Command Center & Dynamic Island
- **Global Command Center Header**: Shows active host name, connection route (`USB` or `Wi-Fi`), laptop battery level, internet & Bluetooth status indicators, phone battery badge, quick PC switcher, and **Your Space** settings.
- **Interactive Dynamic Island**:
  - **Collapsed Pill**: Displays live *Now Playing* track title, artist, album art, and instant play/pause button.
  - **Expanded Control Center**: One tap reveals **Files & Media**, **Touch & Sign**, **Capture**, and **Power** pills alongside live **Brightness** and **Volume / Mute** sliders and a full media card.
- **Your Space On-Device Settings**: Customize dock density (`4`, `6`, `8`, or `12` icons), **Immersive Mode**, **App Names**, **Performance Mode** (`Balanced`, `High Quality`, `Battery Saver`), **Glass Style** (`Frosted`, `Clear`, `Smoked`), screen sleep timeout, **Biometric Unlock PIN**, and linked devices.

### 2. Touch & Sign (Trackpad, Keyboard, Signature, Whiteboard & Clipboard)
- **Precision Dot-Matrix Trackpad**: Full multi-touch gesture support—single tap to click, two-finger scroll, pinch-to-zoom, dedicated **Left Click / Right Click / Drag** lock buttons, radial warp touch visual feedback, and live **DPI Speed slider (`0.5x` – `3.0x`)**.
- **Floating PC Keys Overlay**: Translucent quick-access edge buttons for `Esc`, `Tab`, `Shift`, `Ctrl`, `Win`, `Alt`, `Del`, `Home`, `End`, `Pg Up`, and `Pg Dn`.
- **Digital Signature Pad**: Sign directly on your phone screen, save as PNG, or tap **Paste in PC** to insert the signature straight into your desktop workflow.
- **Live Whiteboard**: Draw on your phone and mirror strokes live onto your PC with Undo, Redo, and Clear controls.
- **Remote Keyboard**: Live keystroke streaming directly into your laptop plus quick shortcuts (`Win`, `Ctrl`, `Alt`, `Shift`, `Copy`, `Paste`, `Select All`, arrow keys).
- **Universal Clipboard History**: View and sync copied text items between your PC and Android device.

### 3. Capture Center (Screenshot & Screen Recording)
- **Instant Screenshot**: Captures full-resolution PNG screenshots of your PC display directly to `Downloads\HyperDesk\ScreenShot` and automatically copies the image to the Windows clipboard.
- **PC Screen Recording**: Start, pause, resume, and stop MP4 screen recordings (up to 60 minutes with automatic safety cutoff) saved to `Downloads\HyperDesk\ScreenRecord`, tracked via a floating live recording timer HUD.

### 4. Live Screen & PC Camera Mirror
- **Split-Pane Live Mirror**: Stream your entire PC desktop screen on the left pane and your laptop/PC webcam on the right pane in real time—with independent Start/Stop controls and dedicated Fullscreen toggles.

### 5. Remote Power & Biometric Windows Unlock
- **Remote Power Sheet**: Confirmation-protected **Lock**, **Sleep**, **Restart**, **Shut down**, **Wake Up**, and **Hibernate** actions.
- **Biometric Unlock**: Authenticate with your Android fingerprint/face biometric prompt to securely wake and unlock your locked Windows lockscreen using your saved Windows PIN.

### 6. Files & Media Transfer + Custom Shortcut Dock
- **Files & Media Upload**: Pick multiple photos, videos, or documents on your phone and push them straight to `Downloads\HyperDesk` on your PC with native notifications and automatic filename conflict resolution.
- **Add to Your Dock**: Interactive 4-tab launcher picker to pin **PC Apps** (automatically discovered from Windows), **Folders** (selected via native Windows folder dialog), **Controls** (Volume, Media, Display presets), and **Web Links**.
- **Edit Mode**: Long-press any shortcut tile to reorder (`Move earlier` / `Move later`) or remove it from the dock.

### 7. QR Code Pairing, Multi-PC Switching & Security
- **Zero-Config QR Pairing**: On launch, the desktop web UI displays a rotating real-time QR code and 6-character pairing code. Scan with the Android camera or paste the code once to pair.
- **Pinned Self-Signed TLS**: Over Wi-Fi / Tailscale (`https://<pc>:8766`), the Android app pins the exact SHA-256 certificate fingerprint (`HyperDesk-Certificate.cer`) and authenticates requests with per-device tokens.
- **Devices & Activity Log**: Monitor online status, connection route, IP address, and a real-time audit log of every pairing, file transfer, power, and security event; unlink devices anytime.
- **Legacy Migration**: Automatically migrates existing `PhoneBox` config and TLS certificates into `%APPDATA%\HyperDesk` with Wi-Fi enabled by default.

### 8. PC Monitoring, AI Coding Quotas, Control Deck & Rules
- **System & GPU Telemetry**: Real-time CPU, GPU (NVIDIA `nvidia-smi`, Windows GPU counters, AMD/Intel via LibreHardwareMonitor), RAM, VRAM, disk, network throughput, ping, open windows switcher (`WindowManager`), and process manager (`End one` / `End all`).
- **AI Coding Companion**: Monitor **Claude Code**, **Codex**, and native **Antigravity** (`agy` CLI / local hub) quotas with burn-rate forecasts, inspect active session token/context/tool usage, and respond to **Claude Code Permission Prompts** (**Allow** / **Deny**) right from your phone.
- **58 Control Deck Widgets & Appearance Engine**: Per-app audio faders, microphone/PTT, media/Spotify controls, OBS Studio scenes/mixer, Docker/Podman containers, build/test task runners, MIDI/OSC pads, soundboard, and customizable global/page/widget appearance presets.
- **Automation Rules & Webhooks**: Trigger calm countdown page switches, notifications, shortcuts, or Battery Care smart-plug rules from PC events or HTTP webhooks.

---

## All App Screenshots

### HyperDesk 2.0 Command Center & Remote Control Views

| Command Center & Dynamic Island (Collapsed) | Dynamic Island Control Center (Expanded) |
|---|---|
| ![HyperDesk Command Center](docs/screenshots/hyperdesk-command-center.png) | ![HyperDesk Control Center](docs/screenshots/hyperdesk-control-center.png) |
| **Touch & Sign Dot-Matrix Trackpad** | **Remote Keyboard & Quick Modifiers** |
| ![Touch and Sign Trackpad](docs/screenshots/hyperdesk-touch-sign.png) | ![Remote Keyboard](docs/screenshots/hyperdesk-remote-keyboard.png) |
| **Digital Signature Pad** | **Live Whiteboard (Reflects on PC)** |
| ![Digital Signature](docs/screenshots/hyperdesk-signature.png) | ![Live Whiteboard](docs/screenshots/hyperdesk-whiteboard.png) |
| **Capture Center (Screenshot & Screen Record)** | **Remote Power & Biometric Unlock** |
| ![Capture Center](docs/screenshots/hyperdesk-capture-center.png) | ![Power Sheet](docs/screenshots/hyperdesk-power-sheet.png) |
| **Live PC Screen & Camera Mirror** | **Add to Your Dock (Apps, Folders, Controls, Links)** |
| ![Live Mirror](docs/screenshots/hyperdesk-mirror.png) | ![Add to Dock](docs/screenshots/hyperdesk-add-dock.png) |
| **Your Space Settings Modal** | **QR Code Pairing Screen (Phone)** |
| ![Your Space Settings](docs/screenshots/hyperdesk-your-space.png) | ![QR Pairing](docs/screenshots/hyperdesk-pairing.png) |

**HyperDesk Desktop Settings & 12 × 6 Visual Layout Editor:**

<p align="center">
  <img src="docs/screenshots/hyperdesk-settings-editor.png" width="900" alt="HyperDesk Desktop Settings and Visual Layout Editor">
</p>

---

### Dashboard Pages, Widgets & Templates

<p align="center">
  <a href="docs/tour.gif"><img src="docs/tour.gif" width="780" alt="HyperDesk Live Tour"></a><br>
  <sub>Interactive tour through pages, notifications, Claude Code permission prompts, and calm rule switching.</sub>
</p>

| Page / View | Screenshot | Page / View | Screenshot |
|---|---|---|---|
| **Home** — Clock, weather, media, CPU/GPU/RAM/Net | ![Home](docs/screenshots/home.png) | **Dashboard** — Gauges, clock, media & shortcuts | ![Dashboard](docs/screenshots/dashboard.png) |
| **AI Quotas** — Claude & Codex limits + burn rate | ![AI Quotas](docs/screenshots/ai.png) | **Sessions** — AI coding sessions & GitHub PRs | ![Sessions](docs/screenshots/work.png) |
| **Session Details** — Model, timing, tokens & tool | ![Session Details](docs/screenshots/session-details.png) | **Smart Stack** — Multi-widget rotating slot | ![Smart Stack](docs/screenshots/smart-stack.png) |
| **System** — CPU, GPU, RAM, disks, network & ping | ![System](docs/screenshots/system.png) | **Processes** — Heavy apps + End one / End all | ![Processes](docs/screenshots/procs-sheet.png) |
| **Status** — Quota rings, battery, volume & sessions | ![Status](docs/screenshots/status.png) | **Ambient** — Analog clock, sun/moon, AQI & quote | ![Ambient](docs/screenshots/ambient.png) |
| **Markets** — Exchange rates, crypto & Hacker News | ![Markets](docs/screenshots/markets.png) | **Feeds** — Webhook-pushed values & alerts | ![Feeds](docs/screenshots/feeds.png) |
| **Daily** — Checklist, progress, timer & stopwatch | ![Daily](docs/screenshots/daily.png) | **World** — World clocks, forecast & calendar | ![World](docs/screenshots/world.png) |
| **Music** — Full now-playing deck & controls | ![Music](docs/screenshots/music.png) | **Shortcuts** — Stream Deck–style action keys | ![Shortcuts](docs/screenshots/deck.png) |
| **Planner** — Next up, month calendar & agenda | ![Planner](docs/screenshots/planner.png) | **Automation** — Rules, on-air & batteries | ![Automation](docs/screenshots/automation.png) |
| **Nightstand** — Word clock, moon & battery care | ![Nightstand](docs/screenshots/nightstand.png) | **Deep Work** — Pomodoro, sessions & rules | ![Deep Work](docs/screenshots/deepwork.png) |

| All Pages Overview | Visual Layout Editor (Full Grid) |
|---|---|
| ![Page Overview](docs/screenshots/overview.png) | ![Layout Editor](docs/screenshots/settings-editor.png) |

---

## Installation & Loading Guide

### Option A: Install from GitHub Release (EXE, APK, ZIP) — Recommended

Download the latest release assets from **[Releases](https://github.com/Malik2627/HyperDesk-/releases/latest)**:

| Release Asset | Description |
|---|---|
| `HyperDesk-Windows-x64-Standalone.zip` | Complete Windows x64 standalone package with `HyperDesk.exe`, `Install.bat`, `Unblock.bat`, `HyperDesk-Certificate.cer`, templates & runtimes (recommended for full setup). |
| `HyperDesk.exe` | Self-contained single-file Windows x64 executable (run directly with no separate .NET install required). |
| `HyperDeck-Windows-x64.zip` | Lightweight framework-dependent Windows x64 archive (requires [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)). |
| `HyperDesk.apk` / `HyperDeck.apk` | Signed Android app (`com.phynex.hyperdesk`) for **Android 9+**. |
| `SHA256SUMS.txt` | SHA-256 verification checksums for all release files. |

#### Step 1 — Install & Load on Windows PC

**Method 1: Automated Setup (`HyperDesk-Windows-x64-Standalone.zip`) — Recommended**
1. Download **`HyperDesk-Windows-x64-Standalone.zip`** and extract it to a folder.
2. *(Optional if Windows blocks downloaded files)* Double-click **`Unblock.bat`**.
3. Right-click **`Install.bat`** and select **Run as administrator** (or double-click and accept the UAC prompt). `Install.bat` automatically:
   - Unblocks all files for SmartScreen / Smart App Control.
   - Installs `HyperDesk-Certificate.cer` into Trusted Root & Trusted Publisher stores.
   - Copies the app to `%LOCALAPPDATA%\HyperDesk\app`.
   - Creates **Desktop** and **Windows Startup** shortcuts.
   - Enables Wi-Fi/LAN pairing on port `8766` in `%APPDATA%\HyperDesk\config.json`.
   - Adds Windows Firewall allow rules for `HyperDesk.exe` and TCP port `8766`.
   - Starts HyperDesk in your system tray and opens `http://127.0.0.1:8765/`.

**Method 2: Portable Single-File Run (`HyperDesk.exe`)**
1. Download **`HyperDesk.exe`**.
2. Right-click `HyperDesk.exe` → **Properties** → check **Unblock** (if present) → **OK**.
3. Double-click **`HyperDesk.exe`** to start the tray agent, then open **`http://127.0.0.1:8765/`** (or double-click the HyperDesk tray icon).

#### Step 2 — Install & Load on Android Phone (Android 9+)

**Method 1: Direct APK Install on Phone**
1. Download **`HyperDesk.apk`** onto your Android phone (or transfer it via USB).
2. Open the APK file in your phone's file manager and allow **Install unknown apps** if prompted.
3. Launch **HyperDesk** from your app drawer.

**Method 2: Install via USB with ADB**
1. Enable **Developer Options** → **USB Debugging** on your Android phone and connect via USB.
2. Run:
   ```powershell
   adb install -r HyperDesk.apk
   ```

#### Step 3 — Pair & Load the Connection (Wi-Fi QR or USB)

1. Make sure your PC and Android phone are on the **same Wi-Fi network** (or connected via **Tailscale** / **USB cable**).
2. On your PC, open **`http://127.0.0.1:8765/`** (it opens automatically after install). The **Scan QR to Connect Your Phone** gate will display a live rotating QR code and a **6-character manual code**.
3. On your Android phone, open **HyperDesk**:
   - Tap **Scan QR code**, allow camera permission, and scan the QR code on your PC screen — **or** enter the 6-character code / copied payload manually and tap `→`.
4. Once paired, both devices unlock immediately and reconnect automatically over Wi-Fi whenever they are on the same network (or instantly switch to USB when plugged in with USB debugging enabled).

---

### Option B: Build & Install from Source

**Prerequisites:**
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [JDK 17](https://adoptium.net/) + **Android SDK Platform 35** (`ANDROID_HOME` or `android/local.properties`)
- `adb` (`winget install Google.PlatformTools`)

**Windows 10/11:**
```powershell
git clone https://github.com/Malik2627/HyperDesk-.git
cd HyperDesk-

# Build & install agent + APK + Windows autostart
.\scripts\install.ps1 -Apk -Autostart

# Or build release artifacts into dist/
.\scripts\build.ps1

# Or run the desktop agent directly from source
dotnet run --project agent/PhoneBox.Agent -f net10.0-windows10.0.19041.0

# Or build only the Android APK
cd android
.\gradlew.bat assembleRelease
```

**Linux & macOS:**
```sh
# Linux (Ubuntu/Debian): sudo apt install adb playerctl
# macOS: brew install android-platform-tools nowplaying-cli
git clone https://github.com/Malik2627/HyperDesk-.git
cd HyperDesk-
./scripts/install.sh --apk --autostart
```

To uninstall:
```powershell
.\scripts\uninstall.ps1 -Purge -Apk   # Windows
./scripts/uninstall.sh --purge --apk  # Linux / macOS
```

---

## Widgets & Templates Catalog

HyperDesk includes **117 widgets** across 8 categories and **30 templates** ready to drop onto any `12 × 6` page:

| Category | Count | Included Widgets |
|---|---|---|
| **Time** | 11 | Clock, Analog clock, World clocks, Calendar, Time progress, Countdown, Pomodoro, Quick timer, Stopwatch, Word clock, Next up |
| **Personal** | 9 | Agenda, Note, Checklist, Counter, Breathe, Quote, Title, Phone battery, Computers |
| **Weather & sky** | 5 | Weather, Forecast, Sun & moon, Air quality, Moon |
| **Computer** | 20 | Metric tile, Gauge, Chart, Memory & disks, GPU details, Top processes, Processes, Now playing, Volume, Shortcut grid, Open apps, Wake PC Screen, Big button, Docker, OBS Studio, Command, Device batteries, On air, Rules, Battery care |
| **Web & data** | 8 | Custom HTML, Home Assistant, Pushed value, Notifications, Hacker News, Exchange rates, Crypto prices, Image |
| **AI & code** | 5 | AI quotas, CodexBar, Quota ring, AI sessions, GitHub |
| **Layout** | 1 | Smart Stack (rotates up to 12 widgets in a single slot) |
| **Control Deck** | 58 | Application mixer, Application volume, Device volume, Channel balance, Audio levels, Emergency mute, Microphone, Microphone selection, Output selection, Push to talk, Audio profiles, Audio ducking, Media sources, Media remote, Playback position, Shuffle and repeat, Music sleep timer, Display brightness, Power plans, Virtual desktops, Lock and displays, Power controls, Listen to PC audio, Application dock, Keyboard shortcuts, Macro pad, Window layouts, Project launcher, Text snippets, Presentation remote, Display profiles, Focus profiles, Meeting controls, Discord controls, Meeting profiles, Build and test, Development servers, Computer services, GitHub workflows, Script pad, Soundboard, Internet radio, Playlists, Application routing, External mixer, MIDI pad, OSC pad, Meeting status, OBS mixer, OBS scenes, OBS sources, OBS recording and stream, OBS replay buffer, OBS transition, OBS virtual camera, Spotify queue, Spotify favorites, Meeting timer |

**30 Built-in Templates:** `home`, `ai`, `codexbar`, `work`, `system`, `procs`, `deck`, `music`, `clock`, `focus`, `world`, `dashboard`, `devops`, `feeds`, `ambient`, `markets`, `daily`, `status`, `calm`, `nightstand`, `planner`, `automation`, `weekend`, `focuswork`, `audio-deck`, `stream-deck`, `meeting-deck`, `development-deck`, `music-deck`, `system-deck`.

See [docs/CONTROL-DECK.md](docs/CONTROL-DECK.md) and [docs/APPEARANCE.md](docs/APPEARANCE.md) for deep dives on Control Deck integrations and Appearance presets.

---

## Layout Editor, Webhooks & Automation Rules

### Visual Editor (`http://127.0.0.1:8765`)
- **Pages**: Drag & resize widgets on a live `12 × 6` phone canvas, toggle **Live preview**, import/export pages as JSON, and set per-page idle sleep behavior.
- **Shortcuts**: Bind programs, URLs, `shell:AppsFolder` UWP apps, key combinations, text snippets, and multi-step macros.
- **Devices & Activity**: View the paired phone, rotating QR code, manual pairing code, and live security/transfer activity feed.
- **General & Advanced**: Configure weather, ICS calendars, Home Assistant, OBS WebSocket, Claude Code permission hooks, Battery Care, theme (`Pure Dark` / `Pure White`), and raw JSON (`%APPDATA%\HyperDesk\config.json`).

### Webhooks API
Push custom metrics, alerts, and page switches from scripts, CI pipelines, or Home Assistant:

```sh
curl -X POST http://127.0.0.1:8765/api/push/temperature -d 21.5
curl -X POST http://127.0.0.1:8765/api/push/build -H "Content-Type: application/json" \
     -d '{"value":"passed","sub":"main · 3m 12s"}'
curl -X POST "http://127.0.0.1:8765/api/push/door?ttl=600" -d open
curl -X POST http://127.0.0.1:8765/api/notify -H "Content-Type: application/json" \
     -d '{"title":"Deploy","text":"Production is live","level":"ok","page":"feeds"}'
curl -X POST "http://127.0.0.1:8765/api/goto/music?countdown=0"
curl -X POST http://127.0.0.1:8765/api/refresh
```

From another device on your LAN or Tailscale, target `https://<pc>:8766` with `Authorization: Bearer <webhookToken>` (or `?token=<webhookToken>`).

### Automation Rules
Create *when → then* rules reacting to AI sessions waiting/working, active media players, running apps, mic/camera status, calendar events, OBS recording/streaming, CPU spikes, away-from-keyboard timers, time windows, webhook thresholds, AI quota alerts, or GitHub CI/review events—with configurable priorities, cooldowns, and calm countdowns.

---

## How It Works (Architecture)

```mermaid
flowchart LR
  subgraph Phone["Android Phone (HyperDesk.apk)"]
    UI["Command Center UI<br/>(WebView, assets/www)"] -->|"/agent/*"| Proxy["Native Proxy<br/>(AgentLink + AgentStream)"]
    UI -->|weather, rates, HN| Web(("Public APIs"))
  end
  subgraph PC["PC Agent (HyperDesk.exe · .NET 10)"]
    Agent["ASP.NET Core Kestrel<br/>:8765 HTTP / :8766 HTTPS"]
    Agent --- Mon["System, GPU, Media, Audio,<br/>AI Quotas, GitHub, OBS, Docker"]
    Agent --- Remote["Touch & Sign, Mirror, Capture,<br/>Power, Files, Clipboard, Pairing"]
    Agent --- Set["Visual Layout Editor<br/>& QR Pairing Gate"]
  end
  Proxy -->|"USB: adb reverse → 127.0.0.1:8765"| Agent
  Proxy -.->|"Wi-Fi / Tailscale: Pinned TLS :8766"| Agent
  Hooks["Scripts, CI,<br/>Home Assistant"] -->|Webhooks| Agent
```

- **No CORS or Mixed-Content Issues**: The WebView sends API calls to `/agent/*`, which `AgentLink.kt` intercepts natively and forwards over the active USB `adb reverse` tunnel or pinned HTTPS Wi-Fi socket.
- **Real-Time Events**: Server-sent events (`/api/stream`) deliver instant updates for notifications, permission prompts, page switches, clipboard updates, and live controls.

---

## Security & Privacy

- **Loopback-Only Settings**: The configuration and pairing UI binds strictly to `127.0.0.1:8765` with Host-header and Origin CSRF checks.
- **Pinned-Certificate Wi-Fi**: Port `8766` accepts only paired devices carrying a valid pairing token and pinned SHA-256 certificate match. Unlinking a device immediately revokes access.
- **ID-Only Shortcut Execution**: The phone sends shortcut IDs only; actual executable commands stay exclusively in local PC configuration.
- **No Cloud or Telemetry**: Zero accounts, zero analytics, zero crash uploads. Weather, air quality, exchange rates, crypto, and Hacker News widgets query public APIs directly only when active on screen. See [PRIVACY.md](PRIVACY.md) and [SECURITY.md](SECURITY.md).

---

## FAQ & Troubleshooting

<details>
<summary><b>SmartScreen / Smart App Control warns when running HyperDesk.exe or Install.bat</b></summary>

Extract `HyperDesk-Windows-x64-Standalone.zip`, double-click `Unblock.bat`, and then run `Install.bat` as Administrator (which trusts `HyperDesk-Certificate.cer` and unblocks the binaries).
</details>

<details>
<summary><b>Phone won't pair or connect over Wi-Fi</b></summary>

1. Verify both devices are on the **same Wi-Fi subnet** (avoid AP/client isolation or guest Wi-Fi) or both connected to **Tailscale**.
2. Ensure Windows Firewall allows `HyperDesk.exe` and TCP port `8766` (handled automatically by `Install.bat`).
3. Click **Regenerate QR** in `http://127.0.0.1:8765/` and re-scan, or paste the 6-character manual code.
</details>

<details>
<summary><b>USB connection says "PC not connected"</b></summary>

Ensure **USB Debugging** is enabled on the phone, run `adb devices` to confirm the phone shows as `device` (not `unauthorized`), and use a data-capable USB cable directly connected to the PC.
</details>

<details>
<summary><b>CPU temperature or AMD/Intel GPU wattage shows "—"</b></summary>

Run [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) with its web server enabled on port `8085`. NVIDIA GPUs use `nvidia-smi` automatically.
</details>

<details>
<summary><b>Where are screenshots, recordings, transferred files, and settings saved?</b></summary>

- **Screenshots**: `Downloads\HyperDesk\ScreenShot`
- **Screen Recordings**: `Downloads\HyperDesk\ScreenRecord`
- **Transferred Files**: `Downloads\HyperDesk`
- **PC Config & Certs**: `%APPDATA%\HyperDesk\config.json` (Linux: `~/.config/HyperDesk`, macOS: `~/Library/Application Support/HyperDesk`)
</details>

---

## Development

```powershell
python tools/demo-server.py                  # Run live web demo at http://127.0.0.1:8790/panel/ and /settings/
python tools/check-release.py                # Validate versions & 117 widgets / 30 templates catalog
dotnet test agent/PhoneBox.Agent.Tests       # Run .NET agent unit tests
.\scripts\build.ps1                          # Build APK + agent packages into dist/
```

---

## License

Released under the [MIT License](LICENSE).
