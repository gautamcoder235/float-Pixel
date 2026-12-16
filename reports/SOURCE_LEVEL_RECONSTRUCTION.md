# NotchPixel — Source-Level Reconstruction Report

## 1. Original UI Technology

Metadata and PE inspection of the installed Windows Store package (`KOREINDUSTRIES.NotchPixel_0.5.141.0_x64__qgfctd1hmk5vm`) established:

- **Main Overlay (`NotchPixel.Overlay`)**: Procedural 2D scene rendering inside `NotchPixel.Scene` backed by **`SkiaSharp` + `SkiaSharp.Direct3D.Vortice` + `Vortice.Direct3D11` + `Vortice.DirectComposition` + `HarfBuzzSharp`**, using non-activating layered DComp overlay styles (`ExStyle = 0x082800A8`). `NotchPixel.dll` has no `.g.resources`/BAML for the island overlay and no `#US` user-string heap (`Streams: #~, #Strings, #GUID, #Blob`).
- **Secondary Windows & Web**: WPF (`PresentationFramework`) is referenced for auxiliary windows (Settings), and `Microsoft.Web.WebView2` for `CardPanel.Web`.
- **Reconstructed Stack**: `.NET 10` (`net10.0-windows10.0.19041.0`) + **WPF** structured around centralized design tokens (`src\NotchPixel.App\Themes\Tokens.xaml`, `LucideIcons.xaml`, `Controls.xaml`, `Animations.xaml`), 12 modular `UserControl` panels (`src\NotchPixel.App\Views\Panels\`), 3 standalone companion windows (`GamerStripWindow`, `CustomTaskbarWindow`, `LiveWallpaperWindow`), and `NotchPixel.Core` Win32/WinRT/network services.

---

## 2. Original Recoverable Component Definitions

Public enum and structural contracts recovered from `NotchPixel.dll` and `NotchPixel.Core.dll` and encoded in `src\NotchPixel.Core\Scene\SceneContracts.cs`:

| Domain | Type / Enum | Recovered Members |
|---|---|---|
| Shell Modes | `NotchPixel.Scene.IslandMode` | `Idle`, `Compact`, `Expanded`, `Slim`, `Hud`, `Overlay`, `Hidden` |
| Position & Shape | `NotchPixel.IslandPosition`, `IslandShape`, `AppBehaviour` | `Center, Left, Right, LeftEdge, RightEdge`; `Island, Notch`; `Normal, Slim, Hide, Game` |
| Drawer Panels | `NotchPixel.Scene.CardPanel` (14 panels) | `Media`, `Shelf`, `Clipboard`, `Widgets`, `Call`, `Tiles`, `Phone`, `Controls`, `Launcher`, `Notifications`, `Web`, `Chat`, `Agents`, `Deck` |
| Transient HUDs | `NotchPixel.Scene.HudKind` (17 kinds) | `Volume`, `Brightness`, `Charging`, `Unplugged`, `LowBattery`, `DeviceConnected`, `DeviceDisconnected`, `Notification`, `Welcome`, `TimerDone`, `Copied`, `MicMuted`, `MicLive`, `DownloadDone`, `Color`, `Reminder`, `LockKey` |
| Clipboard Filters | `NotchPixel.Core.Scene.ClipFilter` | `All`, `Text`, `Images`, `Links`, `Files`, `Pinned`, `Snippets` |
| Icon Set | `NotchPixel.Scene.LucideIcon` (109 icons) | Mapped to `StreamGeometry` vector paths in `Themes\LucideIcons.xaml` |
| Interactive Hit Targets | `NotchPixel.Scene.IslandHit` (130 targets) | Media scrub/mute/lyrics, Shelf select/remove/open, Clipboard pin/remove/layout, Widget notes/timer, Controls device/power overlays, Chat controls |
| Control & Widget Tiles | `ControlTile`, `WidgetTiles`, `IdleFaceKind` | 9 control tiles, 25 widget tile enums, 9 idle face modes (`Empty`, `Time`, `Date`, `Weather`, `TimeWeather`, `Battery`, `Computer`, `NextEvent`, `Pet`) |

---

## 3. Recovered Styles and Resources

- **Fonts (`src\NotchPixel.App\Assets\Fonts\`)**: `Geist`, `Geist Mono`, `Geist Pixel Square`, `Inter`, `Manrope`, `Noto Sans`, `Nunito`, `Quicksand`, `Roboto` embedded as WPF `<Resource>` items and bound via `ActiveUiFont` / `ActiveMonoFont`.
- **Localization (`src\NotchPixel.App\Localization\`)**: All 21 recovered JSON files (`en`, `ar`, `cs`, `de`, `es`, `fr`, `hi`, `id`, `it`, `ja`, `ko`, `nl`, `pl`, `pt-BR`, `ru`, `th`, `tr`, `uk`, `vi`, `zh-Hans`, `zh-Hant`) embedded as `ManifestResource`s (`22` total embedded resources in `NotchPixel.dll` including `NotchPixel.g.resources`).
- **Centralized Design System (`src\NotchPixel.App\Themes\`)**: `Tokens.xaml` (surfaces, island brushes, accents including `IslandGraphiteBrush`, `AccentPurpleBrush`, `AccentPinkBrush`, `AccentOrangeBrush`, `AccentTealBrush`), `LucideIcons.xaml`, `Controls.xaml`, `Animations.xaml`.

---

## 4. Calibrated Animation & Geometry (`MotionSpec`)

- **Shell Dimensions (`src\NotchPixel.Core\Scene\SceneContracts.cs`)**:
  - Compact pill: `216 × 36` DIP (`CornerRadius = 18`)
  - Slim strip: `188 × 10` DIP (`CornerRadius = 5`)
  - Transient HUD pill: `256 × 36` DIP
  - Expanded card: `544 × 288` DIP (`CornerRadius = 24`, updated from `278` to `288` to enclose `218` DIP panel content + `68` DIP shell/header chrome without bottom clipping)
- **Transitions**: `DoubleAnimation` on `IslandShell.Width`/`Height` (`180 ms` fast / `260 ms` normal / `360 ms` slow, `EaseCubicOut` / `EaseCubicInOut`), directional `TranslateTransform.X` (`±16` DIP, `150 ms`) tab transitions, `85 ms` 5-bar audio visualizer, `2200 ms` HUD hold.

---

## 5. Reconstructed Component Hierarchy

```text
App (App.xaml + Localization-driven Tray ContextMenu + Single-instance Mutex)
 └─ MainWindow (592×336 host, ExStyle=0x08080088, Ctrl+Alt+N hotkey, WDA_EXCLUDEFROMCAPTURE)
     └─ IslandShell (IslandScaleTransform, Shape=Island|Notch, CornerRoundness, Surface/Accent)
         ├─ SlimStripView (IslandMode.Slim)
         ├─ HudView (IslandMode.Hud -> HudKind transient readout)
         ├─ CompactView (IslandMode.Compact -> IdleShows: empty/clock/weather/stats/battery + visualizer)
         └─ ExpandedView (Collapse dot + 11/12 CardPanel tabs + Settings button)
             └─ PanelContainer (PanelSlideTransform)
                 ├─ MediaPanelView        (CardPanel.Media — scrub, mute, LRCLIB synced/plain lyrics)
                 ├─ WebPanelView          (CardPanel.Web)
                 ├─ NotificationsPanelView(CardPanel.Notifications)
                 ├─ AgentsPanelView       (CardPanel.Agents)
                 ├─ ShelfPanelView        (CardPanel.Shelf — open file/folder, remove, clear)
                 ├─ ClipboardPanelView    (CardPanel.Clipboard — 7 filters, pin, remove, Cards/List toggle)
                 ├─ WidgetsPanelView      (CardPanel.Widgets — 2×2 Bento + inline QuickNoteOverlay)
                 ├─ ControlsPanelView     (CardPanel.Controls — sliders, 6 tiles, power plans, inline overlays)
                 ├─ LauncherPanelView     (CardPanel.Launcher)
                 ├─ DeckPanelView         (CardPanel.Deck)
                 ├─ CallPanelView         (CardPanel.Call)
                 └─ ChatPanelView         (CardPanel.Chat — shown when ChatEnabled=true)
 ├─ SettingsWindow (980×680, 15 categories General..About, live search, Free Edition)
 ├─ GamerStripWindow (WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TRANSPARENT|WS_EX_TOPMOST)
 ├─ CustomTaskbarWindow (WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE, bottom dock + AutoHide + WindowEnumeratorService)
 └─ LiveWallpaperWindow (Progman 0x052C WorkerW parenting + HWND_BOTTOM fallback)
```

---

## 6. Independently Implemented Core Services (`NotchPixel.Core`)

- `FreeEditionEntitlement`: Permanent free model (`IsPermanentlyFree = true`), zero `NotchPixel.Guard.dll` or Store SDK dependencies.
- `SettingsStore` / `NotchSettings`: `settings.json` persistence with legacy Store LocalCache migration and full coverage of Wallpaper, Taskbar, Streaming (Twitch/YouTube/Chat/Lyrics), Gaming strip, Startup, Clipboard layout/snippets, and Battery estimate properties.
- `MediaSessionService`: Windows GSMTC playback, drift interpolation, `SeekAsync`, thumbnail tinting.
- `SystemControlService`: CoreAudio master/capture volume & mute, COM `IPolicyConfig` `SetDefaultOutputDevice` / `SetDefaultOutputDeviceByName`, `dxva2.dll` DDC/CI brightness, WinRT `Radio` Wi-Fi/BT, `powrprof.dll` power mode, `GetSystemPowerStatus` battery/charging/estimate.
- `SystemMetricsService`: CPU, RAM, Rx/Tx network rates, PDH GPU engine sampling.
- `ClipboardHistoryService` & `ShelfService`: Persistent text/PNG/file history, link detection, pinning, snippets, filtering, removal.
- `LyricsService`: Async `lrclib.net` client with LRC `[mm:ss.xx]` + `[offset:]` parsing and `GetSyncedWindow`.
- `TwitchChatService`: Anonymous `irc.chat.twitch.tv:6667` (`justinfan`) client with ring buffer and channel normalization.
- `ObsWebSocketService`: Async OBS WebSocket v5 (`ws://127.0.0.1:{port}`) Hello/Identify/GetRecordStatus/ToggleRecord client.
- `WindowEnumeratorService`: Win32 `EnumWindows` (DWM cloaking filter), activate/minimize/close, `IsForegroundFullscreen`.
- `StartupService`: HKCU `Software\Microsoft\Windows\CurrentVersion\Run` (`NotchPixelFree`) read/write.
- `WeatherService`, `AgentMonitorService`, `NotificationService`, `DeckServerService`.

---

## 7. Remaining Differences & Technical Notes

1. **Overlay Renderer**: Uses WPF layered window (`AllowsTransparency="True"`) rather than `SkiaSharp + Vortice.DirectComposition` (`WS_EX_NOREDIRECTIONBITMAP`) + HLSL `.ps` shaders, resulting in minor anti-aliasing/backdrop-blur differences.
2. **Packaged `UserNotificationListener`**: Unpackaged Win32 execution cannot read third-party app toasts without MSIX Store identity (`packaging/Package.appxmanifest`).
3. **Web Drawer**: Launches pinned sites in the default system browser instead of embedding an in-island `WebView2` frame.

---

## 8. Final Build, Publish & Verification Summary

- **Clean Release|x64 Build**: `dotnet clean` + `dotnet build "E:\Codes\Notch pixel\src\NotchPixel.sln" -c Release -p:Platform=x64` — **`0 Warning(s), 0 Error(s)`**.
- **Self-Contained `win-x64` Publish**: `E:\Codes\Notch pixel\dist\win-x64\` (`477` files, `204.79 MB`). Zero `NotchPixel.Guard` / Store references in `NotchPixel.deps.json` and `43` inspected assembly references; `22` `ManifestResource`s verified in `NotchPixel.dll`.
- **Automated Core QA (`QaRunner`)**: **`34 passed, 0 failed`**.
- **Live Runtime & Visual QA**: `ExStyle=0x08080088`, `0` errors in `startup.log`, `73.74 MB` private RAM (`156.79 MB` working set), `0.54%` idle CPU, all 11 panels + `SettingsWindow` verified via real mouse clicks (`85.2%`–`98.1%` pixel similarity vs `original/`).
