<p align="center">
  <img src="src/WolarinAudio/Assets/WolarinAudio.png" width="96" alt="Wolarin Audio logo" />
</p>

<h1 align="center">Wolarin Audio</h1>

<p align="center">
  <strong>Spatial soft-glass audio switcher, per-app volume mixer &amp; smart profiles for Windows 11.</strong><br/>
  Free, open-source companion utility from the <a href="https://wolarin.com">Wolarin</a> ecosystem.
</p>

<p align="center">
  <a href="https://github.com/WolarinAI/wolarin_audio/releases"><img src="https://img.shields.io/github/v/release/WolarinAI/wolarin_audio?style=flat-square&color=7F8EC9" alt="Release" /></a>
  <a href="https://apps.microsoft.com/detail/9NKCRN1V0TMG"><img src="https://img.shields.io/badge/Microsoft%20Store-Wolarin%20Audio-5B7BFF?style=flat-square" alt="Microsoft Store" /></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011%20x64-2A3560?style=flat-square" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/license-MIT-7BE3B8?style=flat-square" alt="MIT License" />
</p>

---

### Screenshots

<p align="center">
  <img src="docs/screenshots/wolarin-outputs.png" width="760" alt="Wolarin Audio — Outputs" />
</p>

<p align="center">
  <img src="docs/screenshots/wolarin-flyout.png" width="315" alt="Wolarin Audio — Control Center Flyout with Per-App Mixer &amp; BT Battery" />
  &nbsp;&nbsp;
  <img src="docs/screenshots/wolarin-profiles.png" width="425" alt="Wolarin Audio — Smart Audio Profiles" />
</p>

<p align="center">
  <img src="docs/screenshots/wolarin-aurora.png" width="440" alt="Wolarin Audio — Aurora Theme" />
  &nbsp;&nbsp;
  <img src="docs/screenshots/wolarin-osd.png" width="300" alt="Wolarin Audio — Glass OSD Capsule with Battery Pill" />
</p>

---

## Features / Возможности

- **Per-App Volume Mixer (EarTrumpet-style in Wolarin Glass):** Expand the **App Volume Mixer** right inside the tray Control Center to adjust individual application volumes and mute/unmute apps (Chrome, Discord, games, players) cleanly grouped by app with native icons.
- **Bluetooth Headphone Battery Level (`🔋 XX%`):** Fast (~15 ms) native Win32 SetupAPI reader displays live Bluetooth headset battery right on device cards, in the tray Control Center, and on the floating Glass OSD capsule.
- **Audio Profiles + Auto-Profiles by Game/App:** Switch output, microphone, volumes, and mic mute state in one click, via global hotkey, or **automatically when a game or app starts** (e.g., `cs2`, `dota2`, `Discord`) — with automatic restore when it closes.
- **Live Audio VU-Meter:** Smooth real-time signal level bar in the tray Control Center (stops automatically when hidden — 0% CPU in background).
- **Volume Cap & Microphone Lock (Event-Driven):**
  - **Max Volume Cap** on outputs to protect your ears from sudden 100% volume spikes.
  - **Microphone Volume Lock (Mic Lock)** so games, Steam, or Discord can never silently change your mic gain.
- **Global Microphone Mute Hotkey (`Ctrl+Alt+M`):** Mute/unmute your active microphone from any fullscreen game with instant Glass OSD confirmation.
- **Never Loses Disconnected Devices (Bluetooth / USB):** Real-time Core Audio `IMMNotificationClient` tracking keeps powered-off headphones or unplugged USB DACs in your list as *Offline* while preserving their cycle toggle, drag-and-drop order, color, alias, guard rules, and remembered volume.
- **Wolarin Spatial Soft-Glass UI + Auto System Theme:** Native Windows 11 Acrylic & Mica Alt glass surfaces, embedded `Manrope` typography, **Auto (Follow Windows)** theme with selectable preferred dark style, plus 6 curated Wolarin themes (**Dark**, **Light**, **Aurora**, **Ember**, **Mint**, **Ocean**), drag-and-drop card reordering (`⋮⋮`), and configurable mouse-wheel volume step (2/4/5/10%).
- **Multi-DPI Tray Icons (3 styles):** **Wolarin Glass**, **Wolarin Wave**, and **Minimal Glow**, with auto-detected device glyphs and red mute badge.
- **Built-in GitHub Update Checker:** Zero-telemetry check against GitHub Releases (on startup or manually from Settings).
- **Russian & English UI** built in. No account, no telemetry, no admin rights required.

---

## Tray Controls / Управление в трее

| Action | Behavior |
| --- | --- |
| **Left click** | Instantly cycle to the next online device in your list |
| **Right click** | Open the Wolarin Glass Control Center (profiles, volume, VU-meter, devices & per-app mixer) |
| **Middle click** | Instant Mute / Unmute active device |
| **Mouse wheel (in flyout)** | Smooth volume adjustment (configurable 2% / 4% / 5% / 10% step) |
| **`Ctrl+Alt+F11` / `F12` / `M`** | Cycle Output / Cycle Microphone / Global Microphone Mute (fully customizable) |

---

## Download & Install / Установка

### Microsoft Store / WinGet (Recommended)

- **Microsoft Store:** [Wolarin Audio on Microsoft Store](https://apps.microsoft.com/detail/9NKCRN1V0TMG)
- **WinGet (via Microsoft Store):**
  ```powershell
  winget install 9NKCRN1V0TMG
  ```
- **WinGet (`microsoft/winget-pkgs`):**
  ```powershell
  winget install Wolarin.WolarinAudio
  ```

### GitHub Releases (Standalone)

1. Go to [**Releases**](https://github.com/WolarinAI/wolarin_audio/releases).
2. Download either:
   - **`WolarinAudioSetup-x64.exe`** — standard per-user Windows installer (no admin required), or
   - **`WolarinAudio-win-x64-portable.zip`** — standalone portable single-file build (includes .NET 8 runtime, unpack and run).
3. Settings are stored cleanly in `%APPDATA%\WolarinAudio\settings.json`.

---

## Build from Source / Сборка из исходников

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows:

```powershell
git clone https://github.com/WolarinAI/wolarin_audio.git
cd wolarin_audio
dotnet build src\WolarinAudio\WolarinAudio.csproj -c Release
```

To build the standalone portable `.zip` (and Inno Setup installer if `ISCC.exe` is installed):

```powershell
.\scripts\build-release.ps1 -Version 1.1.0
```

---

## Wolarin Ecosystem

**Wolarin Audio** is part of the [Wolarin](https://wolarin.com) ecosystem. Released under the [MIT License](LICENSE).
