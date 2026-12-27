# TaskbarBeat

A free, lightweight, open-source **Windows 11 bottom-left taskbar "Now Playing" media widget** that turns the empty Widgets corner into a functional live media bar — no paywall, no API keys, no account required.

Works out of the box with **Spotify, YouTube (Chrome, Edge, Firefox, Brave, Opera), Apple Music, TIDAL, Deezer, VLC, Media Player**, and every other app that reports to Windows System Media Transport Controls (SMTC).

---

## Download & Install (Windows 10/11 x64)

Go to the **[Latest Release](https://github.com/MertLyzon/TaskbarBeat/releases/latest)** page and choose one of the two options:

1. **Windows Installer (Recommended):** Download **`TaskbarBeat-Setup-1.1.1.exe`** and double-click to install.
   - Includes the .NET 8 runtime (no extra downloads needed)
   - Installs per-user (no admin password required)
   - Supports Turkish & English setup wizard, optional *Start with Windows*, Start Menu shortcut, and clean Uninstall
2. **Portable ZIP:** Download **`TaskbarBeat-1.1.1-win-x64-portable.zip`**, extract anywhere, and run `TaskbarBeat.exe`.

---

## Features

- **Native Windows 11 Look & Feel** — Docks cleanly into the bottom-left Widgets slot with Fluent rounded corners, translucent dark/light theme auto-sync, and adaptive accent colors extracted from the current album cover.
- **Zero Setup (SMTC Powered)** — Reads directly from Windows' built-in `GlobalSystemMediaTransportControlsSessionManager`. No Spotify API key or login needed.
- **Compact & Smart Modes**
  - **On Hover (default):** Album art + track title & artist + slim bottom progress bar; Previous / Play-Pause / Next buttons glide in smoothly on hover.
  - **Always Visible:** Dedicated playback controls always visible.
  - **Minimal:** Ultra-clean cover + track display.
- **Interactive Mini Flyout Card** — Left-click the widget to open a floating player card with larger cover art, ambient album-color glow, seekable timeline slider, source switcher (when multiple media players are running), "Open Player" button, and Settings shortcut.
- **Smart Idle & Fullscreen Handling**
  - Automatically hides when nothing is playing (configurable: *Auto-hide*, *Keep paused track*, or *Show placeholder*).
  - Automatically hides during fullscreen games and videos.
  - Automatically hides when Windows taskbar auto-hide collapses.
- **Multi-Monitor & Taskbar Z-Order Hardening** — Choose which display's taskbar hosts TaskbarBeat (`Display 1`, `Display 2`, etc.), per-monitor fullscreen hiding (games/video on Display 2 won't hide Display 1!), and automatic Z-order recovery.
- **Detachable Floating Mini-Player Mode** — Click the top-right detach button on the mini card to pop it out into a draggable, topmost floating player anywhere across your monitors (with configurable opacity & saved position). Click dock to snap it right back to the taskbar.
- **Smart Idle Grace Delay** — Optional auto-hide delay (`0s`, `3s`, `5s`, `15s`, `30s`) prevents abrupt flicker on brief pauses or track changes; live preview keeps the widget visible while Settings is open.
- **Multi-Source Switching** — Scroll the mouse wheel over the widget (or use the `< 1/2 >` switcher in the flyout) to switch between open players (e.g., Spotify & YouTube).
- **Smooth Marquee & Mini Equalizer** — Long song titles scroll smoothly when overflowing, accompanied by a subtle 3-bar playing animation.
- **Focus-Safe** — Uses `WS_EX_NOACTIVATE` and `WS_EX_TOOLWINDOW` so clicking the widget never steals focus from active windows or games.
- **Bilingual Settings UI** — Full Turkish & English interface, live sliders for width/position fine-tuning, and optional *Start with Windows*.

---

## Controls

| Action | Behavior |
|---|---|
| **Left-click widget** | Toggle floating mini player flyout |
| **Middle-click widget** | Play / Pause |
| **Mouse wheel on widget** | Switch between active media apps (when 2+ are open) |
| **Right-click widget** | Quick context menu (Play/Pause, Prev, Next, Switch Source, Open App, Settings, Exit) |
| **Hover widget** | Reveal playback controls (in *On Hover* mode) |
| **Esc / Click outside flyout** | Close mini player flyout |

---

## Tip: Using the Full Bottom-Left Slot

For the cleanest look on Windows 11 when your app icons are centered:
**Settings → Personalization → Taskbar → Widgets → Off**

If you prefer to keep Windows Widgets enabled, increase **Left offset** in TaskbarBeat Settings so both sit side by side.

---

## Build & Run from Source

### Prerequisites
- Windows 10 (2004+) or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build & Run
```powershell
dotnet restore
dotnet test -c Release
dotnet run --project src/TaskbarBeat/TaskbarBeat.csproj -c Release
```

### Build Installer & Portable ZIP
```powershell
.\scripts\publish.ps1 -Version 1.1.1
```
Outputs both `publish/release/TaskbarBeat-Setup-1.1.1.exe` (via Inno Setup) and `publish/release/TaskbarBeat-1.1.1-win-x64-portable.zip`.

Configuration is persisted automatically at `%AppData%\TaskbarBeat\settings.json`.

---

## Türkçe Özet

**TaskbarBeat**, Windows 11 görev çubuğunun sol alt köşesindeki (Widgets alanı) boşluğu ücretli uygulamalara gerek kalmadan işlevsel bir **Şimdi Çalıyor** medya çubuğuna dönüştüren ücretsiz ve açık kaynaklı (MIT) bir sistem tepsisi uygulamasıdır.

### İndirme ve Kurulum
**[Son Sürüm (Releases)](https://github.com/MertLyzon/TaskbarBeat/releases/latest)** sayfasından **`TaskbarBeat-Setup-1.1.1.exe`** dosyasını indirip çift tıklayarak kurabilirsiniz:
- Ekstra .NET kurulumu gerektirmez (her şey tek kurulum dosyasının içindedir).
- Türkçe kurulum sihirbazı, *Windows ile otomatik başlatma* seçeneği ve temiz kaldırıcı içerir.
- Kurulumsuz kullanmak isterseniz aynı sayfadan **`TaskbarBeat-1.1.1-win-x64-portable.zip`** dosyasını indirip çalıştırabilirsiniz.

### Öne Çıkan Özellikler
- **Ek kurulum/API gerektirmez:** Windows SMTC üzerinden Spotify, YouTube (Chrome/Edge/Firefox/Brave), Apple Music, VLC ve diğer tüm oynatıcılarla doğrudan çalışır.
- **Esnek görünüm:** Normalde kapak resmi + şarkı/sanatçı + ince ilerleme çubuğu; fare üzerine gelince oynatma tuşları; tıklayınca gelişmiş mini kontrol kartı (ileri/geri sarılabilir zaman çubuğu + kaynak değiştirici).
- **Otomatik gizlenme:** Medya çalmıyorken, görev çubuğu gizliyken veya tam ekran oyun/video açıkken otomatik olarak gizlenir.
- **Tema ve renk uyumu:** Windows açık/koyu temasıyla otomatik senkronize olur ve albüm kapağından vurgu rengi çıkarır.
- **Canlı ayarlar (Türkçe / İngilizce):** Genişlik, sol kenar boşluğu, dikey ince ayar, kontrol modu, boşta kalma davranışı ve *Windows ile otomatik başlatma* seçenekleri anında uygulanır.

> **İpucu:** Sol alt köşeyi tamamen TaskbarBeat için kullanmak isterseniz **Ayarlar → Kişiselleştirme → Görev çubuğu → Araç takımları (Widgets)** seçeneğini kapatabilirsiniz.

---

## License

MIT License — see [LICENSE](LICENSE).
