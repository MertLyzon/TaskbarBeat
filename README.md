# TaskbarBeat v2.1

A **100% free, open-source (MIT)** Windows 11 **Fluent 2** media & OSD suite — combining a native taskbar Now Playing widget, real-time WASAPI audio visualizer, Acrylic media flyout, track change toast, Lock Keys OSD, multi-monitor support, app filtering, and a detachable floating mini-player with zero paywalls, zero API keys, and zero telemetry.

Works out of the box with **Spotify, YouTube (Chrome, Edge, Firefox, Brave, Opera), Apple Music, TIDAL, Deezer, VLC, Media Player**, and every app using Windows System Media Transport Controls (SMTC).

---

## Download & Install (Windows 10/11 x64)

Go to the **[Latest Release](https://github.com/MertLyzon/TaskbarBeat/releases/latest)** page and choose one of the two options:

1. **Windows Installer (Recommended):** Download **`TaskbarBeat-Setup-2.1.0.exe`** and double-click to install.
   - Self-contained (.NET 8 runtime included — no extra downloads)
   - Per-user installation (no admin UAC prompt required)
   - Turkish & English setup wizard, optional *Start with Windows*, Start Menu shortcut, and clean uninstaller
2. **Portable ZIP:** Download **`TaskbarBeat-2.1.0-win-x64-portable.zip`**, extract anywhere, and run `TaskbarBeat.exe`.

---

## Features (100% Free & Unlocked)

- **Native Windows 11 Fluent 2 Glass (Mica & Acrylic)** — Real DWM `DWMWA_SYSTEMBACKDROP_TYPE` Acrylic blur on the Media Flyout, Track Change Toast, and Lock Keys OSD, plus Mica backdrop on the left-sidebar Settings window. Automatically syncs with Windows Dark/Light themes and extracts adaptive accent colors from album art.
- **Taskbar "Now Playing" Widget**
  - Docks cleanly into the bottom-left Widgets slot (or bottom-right next to the tray).
  - Supports **Primary**, **Secondary**, or **All Displays simultaneously** (`Tüm Ekranlar`).
  - Per-monitor fullscreen hiding (fullscreen games/videos on Display 2 won't hide Display 1) & automatic Windows 11 taskbar Z-order recovery.
  - Smooth marquee scrolling for long track titles, slim live progress bar, hover/always/minimal controls, and configurable auto-hide grace delay (`0s–30s`).
- **Real-Time WASAPI Audio Visualizer (Free)** — Live FFT spectrum bars reacting to system audio in both the taskbar widget and media flyout (*Classic Bars*, *Mirrored*, *Subtle Glow* styles + adjustable sensitivity; 0% CPU when paused).
- **Acrylic Media Flyout + Detachable Floating Mini-Player**
  - Auto-pops on hardware Media Keys (`Play/Pause`, `Next`, `Previous`) with hover-aware auto-dismiss.
  - Includes **Shuffle**, **Repeat (Off / All / One)**, seekable timeline, **Master Volume slider & Mute**, and multi-source switcher (`< 1/2 >`).
  - Click the top-right **Detach (`↗`)** button to pop it out into a draggable, always-on-top **Floating Mini-Player** anywhere across your monitors (with saved position and configurable opacity).
- **"Now Playing" Track Change Toast** — Focus-safe Acrylic notification sliding in whenever a new track starts (6 screen positions + custom duration + live preview).
- **Lock Keys OSD** — Native Windows 11 Acrylic pill indicator when toggling **Caps Lock**, **Num Lock**, or **Scroll Lock** (6 screen positions + live preview).
- **App Filter (Ignore List)** — Exclude browsers or unwanted media sources (e.g., Chrome/Edge tabs) so only your preferred players appear.
- **Bilingual Sidebar Settings App** — Full Turkish & English interface with live taskbar preview while configuring.

---

## Controls

| Action | Behavior |
|---|---|
| **Left-click widget** | Toggle Acrylic media flyout |
| **Middle-click widget** | Play / Pause |
| **Mouse wheel on widget** | Switch between active media apps (when 2+ are open) |
| **Right-click widget** | Quick menu (Play/Pause, Prev, Next, Switch Source, Open App, Detach, Settings, Exit) |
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
.\scripts\publish.ps1 -Version 2.1.0
```
Outputs `publish/release/TaskbarBeat-Setup-2.1.0.exe` (Inno Setup) and `publish/release/TaskbarBeat-2.1.0-win-x64-portable.zip`.

---

## Türkçe Özet

**TaskbarBeat v2.0**, Windows 11 için tamamen ücretsiz ve açık kaynaklı (MIT) **Fluent 2** medya & OSD paketidir. Ücretli/Pro kısıtlamaları olmadan:

- **Gerçek Windows 11 Acrylic & Mica Cam Efekti:** Medya kartı, şarkı değişim bildirimi, kilit tuşları OSD ve sol menülü Ayarlar penceresi.
- **Çoklu Ekran Görev Çubuğu Widget'ı:** Ana ekran, ikinci ekran veya **Tüm Ekranlar** modunda aynı anda çalışma; yalnızca aynı ekrandaki tam ekran uygulama/oyunlarda gizlenme; Z-order koruması.
- **Ücretsiz Canlı WASAPI Ses Görselleştirici:** Çalan müziğe anlık tepki veren FFT spektrum çubukları (*Klasik*, *Ayna*, *Hafif Parlama*).
- **Gelişmiş Medya Kartı & Yüzer Mini Oynatıcı:** Klavye medya tuşlarıyla otomatik açılma, **Shuffle**, **Repeat (Tümü/Tek)**, **Ses Düzeyi & Sessize Alma**, kaynak değiştirici ve tek tıkla sürüklenebilir **Yüzer Pencere** modu.
- **Şarkı Değişim Bildirimi & Kilit Tuşları OSD:** Yeni şarkıda Acrylic bildirim ve Caps/Num/Scroll Lock göstergesi.
- **Uygulama Filtresi:** İstenmeyen tarayıcı veya uygulamaları görev çubuğundan gizleme.

### İndirme ve Kurulum
**[Son Sürüm (Releases)](https://github.com/MertLyzon/TaskbarBeat/releases/latest)** sayfasından **`TaskbarBeat-Setup-2.1.0.exe`** dosyasını indirip kurabilirsiniz (ekstra .NET kurulumu gerektirmez). Kurulumsuz sürüm için **`TaskbarBeat-2.1.0-win-x64-portable.zip`** dosyasını kullanabilirsiniz.

---

## License

MIT License — see [LICENSE](LICENSE).
