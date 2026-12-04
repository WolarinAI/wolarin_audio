<p align="center">
  <img src="src/WolarinAudio/Assets/WolarinAudio.png" width="96" alt="Wolarin Audio logo" />
</p>

<h1 align="center">Wolarin Audio</h1>

<p align="center">
  <strong>Spatial soft-glass audio output &amp; microphone switcher for Windows 11.</strong><br/>
  Free, open-source companion utility from the <a href="https://wolarin.com">Wolarin</a> ecosystem.
</p>

<p align="center">
  <a href="https://github.com/WolarinAI/wolarin_audio/releases"><img src="https://img.shields.io/github/v/release/WolarinAI/wolarin_audio?style=flat-square&color=7F8EC9" alt="Release" /></a>
  <img src="https://img.shields.io/badge/platform-Windows%2011%20x64-2A3560?style=flat-square" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/license-MIT-7BE3B8?style=flat-square" alt="MIT License" />
</p>

---

### Screenshots

<p align="center">
  <img src="docs/screenshots/wolarin-outputs.png" width="760" alt="Wolarin Audio — Outputs" />
</p>

<p align="center">
  <img src="docs/screenshots/wolarin-flyout.png" width="320" alt="Wolarin Audio — Control Center Flyout" />
  &nbsp;&nbsp;
  <img src="docs/screenshots/wolarin-aurora.png" width="420" alt="Wolarin Audio — Aurora Theme" />
</p>

<p align="center">
  <img src="docs/screenshots/wolarin-osd.png" width="360" alt="Wolarin Audio — Glass OSD Capsule" />
</p>

---

## Features / Возможности

- **Never loses disconnected devices (Bluetooth / USB):** Real-time Core Audio `IMMNotificationClient` tracking keeps powered-off headphones or unplugged USB DACs in your list as *Offline* while preserving their cycle toggle, order, color, alias, and volume. As soon as they power back on, they light up instantly.
- **Wolarin Spatial Soft-Glass UI:** Native Windows 11 Acrylic & Mica Alt glass surfaces, embedded `Manrope` typography, 6 curated Wolarin themes (**Dark**, **Light**, **Aurora**, **Ember**, **Mint**, **Ocean**), and zero-lag responsiveness.
- **Control Center Tray Flyout:** Right-click the tray icon for a floating glass control center with master volume slider, mouse-wheel volume scroll, mute button, instant output/mic switching, and one-click re-enable for Windows-disabled devices.
- **Multi-DPI Tray Icons (3 styles):** Choose between **Wolarin Glass**, **Wolarin Wave** (signature W wave tinted to your active device), and **Minimal Glow**, with auto-detected device glyphs (speakers, headphones, earbuds, monitor, USB DAC, microphone) and red mute badge.
- **Smart Automation:**
  - **Glass OSD Capsule** (Bottom or Top / Dynamic Island) on switch or mute.
  - **Per-device volume memory** (saves volume before switching away, restores it when switching back).
  - **Auto-switch on Bluetooth / USB connect** with automatic fallback to your previous output when disconnected.
  - **Interactive Hotkey Recorder** for global cycle hotkeys and **direct per-device hotkeys**.
  - **Optional Communications role switching** (Discord / voice calls) and **Middle-click Mute** on the tray icon.
- **Russian & English UI** built in. No account, no telemetry, no admin rights required.

---

## Tray Controls / Управление в трее

| Action | Behavior |
| --- | --- |
| **Left click** | Instantly cycle to the next online device in your list |
| **Right click** | Open the Wolarin Glass Control Center flyout |
| **Middle click** | Instant Mute / Unmute active device |
| **Mouse wheel (in flyout)** | Smooth ±4% volume adjustment |

---

## Download & Install / Установка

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
.\scripts\build-release.ps1 -Version 1.0.0
```

---

## Wolarin Ecosystem

**Wolarin Audio** is part of the [Wolarin](https://wolarin.com) ecosystem. Released under the [MIT License](LICENSE).
