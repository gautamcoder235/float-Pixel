# Float Pixel

Independent `.NET 10` (WPF + WinRT) Windows 11 Dynamic Island application — permanently free, zero trial limits, zero subscriptions, and zero proprietary guard binaries.

---

## Key Features & Enhancements

- **Dynamic Island Shell**: Top-mounted pill/notch with **240 Hz asymmetric spring physics** (`SpringPhysics.cs`: arrival springs, fast departure, shape leads / content follows, and Reduced Motion snap), slim-when-covered detection across multi-monitor setups, fullscreen auto-hide, mouse-wheel compact volume control, tab-strip scroll switching, `Left`/`Right`/`Esc` navigation, and `Ctrl+Alt+N` global hotkey.
- **Media & Lyrics**: Windows SMTC integration (artwork extraction, adaptive accent color, timeline seekbar, mute/volume slider, 5-bar animated visualizer) + automatic LRCLIB synced & plain lyrics.
- **Clipboard History + WinRT OCR**: Monitors text, links, files, snippets, and PNG screenshots with pin/filter/cards/list views and **one-click native WinRT OCR** (`Windows.Media.Ocr`) on captured image cards.
- **File Shelf & Downloads Watcher**: Drag-and-drop transient shelf plus live `DownloadsWatcherService` tracking active browser partial downloads (`.crdownload`, `.part`, `.download`, etc.), live speed pill, completion notifications, and optional auto-add to Shelf.
- **Privacy Sensor Indicator**: Monitors Windows `CapabilityAccessManager\ConsentStore` registry keys to light up the compact pill privacy dot when a microphone or camera is active.
- **Quick Launcher & RAM Cleaner**: 6 customizable app/shortcut slots, Screenshot, Snip, Record, and **Clean RAM** (`MemoryTrimmer`) deep working-set compaction.
- **Widgets, Controls & Companions**: Pomodoro focus timer, 7-day calendar strip, live CPU/GPU/RAM/Network/Battery sparklines, Open-Meteo weather, CoreAudio & DDC/CI brightness controls, OBS WebSocket v5 integration, Local Phone Deck HTTP server, Twitch chat overlay, Gamer Telemetry Strip, Custom Taskbar, Live Wallpaper, and 21-language localization.

---

## Directory Structure

- `src/FloatPixel.Core/` — Core domain services, 240 Hz `SpringPhysics`, `NotchSettings` (auto-migrating from `%APPDATA%\NotchPixelFree` and Store settings), `LocalizationService` (21 languages), `PrivacySensorService`, `DownloadsWatcherService`, `MemoryTrimmer`, `OcrService`, `MediaSessionService`, `SystemMetricsService`, `SystemControlService`, `ObsWebSocketService`, `DeckServerService`, `TwitchChatService`, `AgentMonitorService`.
- `src/FloatPixel.App/` — WPF UI shell (`MainWindow.xaml`, `SettingsWindow.xaml`, 12 modular card panels, companion windows, Lucide vector icon dictionary).
- `recovered/` — Reference fonts, logos, and 21 localization JSON bundles used by the project.
- `packaging/` — `Package.appxmanifest` configured with `FloatPixel.Desktop` identity.
- `dist/win-x64/` — Self-contained Release x64 output (`FloatPixel.exe`, generated locally on publish).

---

## Build & Run Instructions

### Prerequisites
- Windows 10 (19041+) or Windows 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/)

### Build (Release x64)
```powershell
dotnet build "src\FloatPixel.sln" -c Release -p:Platform=x64
```

### Publish (Self-Contained x64)
```powershell
dotnet publish "src\FloatPixel.App\FloatPixel.App.csproj" -c Release -r win-x64 --self-contained true -o "dist\win-x64"
```
