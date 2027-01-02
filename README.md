<p align="center">
  <img src="docs/assets/banner.png" alt="TaskbarBeat — Windows 11 Fluent 2 Media Suite" width="100%" />
</p>

# TaskbarBeat v3.1

A **100% free, open-source (MIT)** Windows 11 **Fluent 2** media & OSD suite — combining a DPI-adaptive taskbar Now Playing widget with per-display profiles, real-time WASAPI audio visualizer, Acrylic media flyout, audio output switcher, playback history, seek hover preview, compact mini-float player, Lock Keys & Volume OSD, and app filtering with zero paywalls, zero API keys, and zero telemetry.

Works out of the box with **Spotify, YouTube (Chrome, Edge, Firefox, Brave, Opera), Apple Music, TIDAL, Deezer, VLC, Media Player**, and every app using Windows System Media Transport Controls (SMTC).

---

## Download & Install (Windows 10/11 x64)

Go to the **[Latest Release](https://github.com/MertLyzon/TaskbarBeat/releases/latest)** page and choose one of the two options:

1. **Windows Installer (Recommended):** Download **`TaskbarBeat-Setup-3.1.0.exe`** and double-click to install.
   - Self-contained (.NET 8 runtime included — no extra downloads)
   - Per-user installation (no admin UAC prompt required)
   - English & Turkish setup wizard, optional *Start with Windows*, Start Menu shortcut, and clean uninstaller
2. **Portable ZIP:** Download **`TaskbarBeat-3.1.0-win-x64-portable.zip`**, extract anywhere, and run `TaskbarBeat.exe`.

---

## Features (100% Free & Unlocked)

- **Native Windows 11 Fluent 2 Glass (Mica & Acrylic)** — Real DWM `DWMWA_SYSTEMBACKDROP_TYPE` Acrylic blur on the Media Flyout, Lock Keys OSD, and Volume OSD, plus Mica backdrop on the left-sidebar Settings window. Automatically syncs with Windows Dark/Light themes and extracts adaptive accent colors from album art.
- **Adaptive Display & DPI Scaling Engine (`PerMonitorV2`)** — True manifest-declared per-monitor V2 DPI awareness with ClearType display text formatting, calibrated **125% Windows laptop default baseline**, automatic hardware/laptop & resolution detection, per-display auto-scaling (`CompactLaptop`, `StandardLaptop`, `FullHdDesktop`, `QhdHiDpiDesktop`, `UltrawideOr4K`), manual `80%–130%` widget scale slider, one-click *Optimize for This Display*, and compact-screen Media Flyout width adaptation (`324px` on `≤1366×768` displays).
- **Taskbar "Now Playing" Widget**
  - Docks cleanly into the bottom-left Widgets slot (or bottom-right next to the tray).
  - Supports **Primary**, **Secondary**, or **All Displays simultaneously** via **interactive Fluent 2 visual display cards** with per-screen toggles, **independent per-display profiles** (e.g., *Solid Card / Standard* on Display 1 and *Seamless / Icon Only* on Display 2), and 1-click *Apply to All* / *Use Shared* actions.
  - **Zero-Overlap Geometry Engine (`TaskbarLayoutSolver`)** — Directly measures real Windows 11 taskbar child bounds (`Start`, app icons, `TrayNotifyWnd`), handles uninitialized Windows 11 secondary taskbar bounds cleanly, and reserves secondary-monitor clock space, with smart auto-flip and crowded-taskbar fallback (`Art Only`).
  - Per-monitor fullscreen hiding (fullscreen games/videos on Display 2 won't hide Display 1), automatic Windows 11 taskbar Z-order recovery after Alt+Tab/app switches, and cursor-over-slot reveal when hidden.
  - Smooth marquee scrolling for long track titles, slim live progress bar, hover/always/minimal controls, and configurable auto-hide grace delay (`0s–30s`).
- **Real-Time WASAPI Audio Visualizer (Free)** — Shared-clock 30 fps FFT spectrum bars synchronized across both the media flyout and a **dedicated non-overlapping right-side widget slot** (*Classic Bars*, *Mirrored*, *Subtle Glow* styles + adjustable sensitivity + automatic loopback restart on output device switch; slim progress bar sits strictly beside the album art in *Standard*/*Compact* modes and below with clean clearance in *Art Only*; 0% CPU when paused).
- **Acrylic Media Flyout + Detachable Floating Mini-Player**
  - Smooth slide + fade entrance from the taskbar and auto-pop on hardware Media Keys (`Play/Pause`, `Next`, `Previous`) with hover-aware auto-dismiss.
  - **Unified Fluent 2 Inline Source Switcher** — Switch between 2–3 open players with a compact segmented control (`[● Spotify | Chrome]`) right in the header (click the active tab to focus that app; `< 1/N >` fallback for 4+ players).
  - **Smart Auto-Switch Session Engine** — Pausing a pinned player (e.g., YouTube in Chrome) immediately yields back to actively playing background apps (e.g., Spotify), while honoring a brief manual pin hold when inspecting a paused app.
  - Includes **Audio Output Device Quick Switcher** (switch speakers/headphones right from the flyout), **Recent Playback History Drawer** (last 50 tracks, click to copy), **Seek Bar Hover Time Preview**, **Sleep Timer** (`15 / 30 / 45 / 60 min` auto-pause with live countdown), **Copy Track Info**, **Album Art Hover Zoom**, **Shuffle**, **Repeat (Off / All / One)**, seekable timeline (`-10s / +10s`), and **Master / Per-App Volume slider & Mute**.
  - Click the top-right **Pin / Unpin** button to pop it out into a draggable, always-on-top **Floating Mini-Player** — and collapse it further into **Compact Mini-Float Mode** (`304px` sleek horizontal strip, double-click the drag handle or click the collapse button).
- **Lock Keys OSD** — Native Windows 11 Acrylic pill indicator when toggling **Caps Lock**, **Num Lock**, or **Scroll Lock** (6 screen positions + live preview).
- **Native Windows 11 Seamless Blending (TranslucentTB / Windhawk / RoundedTB Friendly)** — Transparent-until-hovered `Seamless` style by default, plus `Glass Pill` and `Solid Card`; `Standard`, `Compact Single-Line`, and `Art Only` layouts; WinUI 3 elevation borders & full Fluent 2 Dark/Light right-click context menu.
- **100% Free Live Synced Lyrics (LRCLIB)** — Real-time 3-line synced lyrics panel inside the media flyout plus optional live lyric subtitle right on the taskbar widget (with 1-click toggle from the widget and system tray context menus).
- **Per-App + System Master Volume Control** — Toggle between controlling the active player's volume independently (e.g., Spotify or Chrome) or System Master Volume directly inside the flyout.
- **Optional Acrylic Volume OSD & Global Hotkeys** — Sleek focus-safe Volume OSD pill + optional `Ctrl+Alt+Space` (Play/Pause), `Ctrl+Alt+Left/Right` (Prev/Next), `Ctrl+Alt+M` (Flyout), `Ctrl+Alt+F` (Floating Mode) for 60%/TKL keyboards.
- **Settings Backup (JSON Export / Import)** — Back up and restore all settings from *Settings → General*.
- **Automatic Background Self-Updater (SHA-256 Verified)** — Installed and portable builds periodically check GitHub Releases in the background (every 6 hours by default, configurable toggle in *Settings → General*), verify downloads against `SHA256SUMS.txt` and binary/archive integrity, defer installation while fullscreen games/videos are running, and silently update &amp; relaunch with zero manual re-downloads.
- **App Filter (Ignore List)** — Exclude browsers or unwanted media sources (e.g., Chrome/Edge tabs) so only your preferred players appear.
- **Bilingual Windows 11 Fluent 2 Settings App** — Full English & Turkish interface with **real-time settings search**, **visual style & layout preview cards**, **clickable accent color swatches**, **status hero card**, **per-display customization**, atomic settings persistence, **relaunch-to-Settings single-instance activation** (launching `TaskbarBeat.exe` again while running brings Settings straight to the front), **retry-safe Win32 Unicode clipboard copy**, and live taskbar preview.

---

## Controls

| Action | Behavior |
|---|---|
| **Left-click widget** | Toggle Acrylic media flyout |
| **Middle-click widget** | Play / Pause |
| **Mouse wheel on widget** | Switch between active media apps (when 2+ are open) |
| **Right-click widget / flyout** | Native cursor-anchored quick menu in docked, floating, and compact modes (Play/Pause, Prev, Next, Switch Source, Sleep Timer, Taskbar Lyrics, Start with Windows, Appearance, Detach/Dock, Settings, Exit) |
| **Hover widget** | Reveal playback controls (in *On Hover* mode) |
| **Hardware Media Keys** | Auto-pop Acrylic media flyout (configurable) |
| **Caps / Num / Scroll Lock** | Show Acrylic Lock Keys OSD (configurable) |

---

## Build & Run from Source

### Prerequisites
- Windows 10 (2004+) or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
dotnet restore
dotnet test -c Release
dotnet run --project src/TaskbarBeat/TaskbarBeat.csproj -c Release
```

### Build Installer & Portable ZIP
```powershell
.\scripts\publish.ps1 -Version 3.1.0
```
Outputs `publish/release/TaskbarBeat-Setup-3.1.0.exe` (Inno Setup) and `publish/release/TaskbarBeat-3.1.0-win-x64-portable.zip`.

---

## License

MIT License — see [LICENSE](LICENSE).
