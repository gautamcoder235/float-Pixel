# Functional QA Report — NotchPixel Permanent Free Edition

## 1. Build & Package Integrity Verification

- **Clean Release|x64 Build**:
  - Commands: `dotnet clean "E:\Codes\Notch pixel\src\NotchPixel.sln" -c Release -p:Platform=x64` followed by `dotnet build "E:\Codes\Notch pixel\src\NotchPixel.sln" -c Release -p:Platform=x64`
  - Result: **`Build succeeded. 0 Warning(s), 0 Error(s)`** (Clean `0.69 s`, Build `6.03 s`).
- **Self-Contained `win-x64` Publish**:
  - Command: `dotnet publish "E:\Codes\Notch pixel\src\NotchPixel.App\NotchPixel.App.csproj" -c Release -p:Platform=x64 -r win-x64 --self-contained true -o "E:\Codes\Notch pixel\dist\win-x64"`
  - Output: **`477` files (`204.79 MB`)** including `NotchPixel.exe` (`172,544` bytes), `NotchPixel.dll` (`9,525,248` bytes), `NotchPixel.Core.dll` (`224,768` bytes), `NotchPixel.deps.json` (`38,010` bytes).
- **Guard / Store De-gating Audit**:
  - `NotchPixel.deps.json` scan: **`0`** matches for `NotchPixel.Guard`, `StoreContext`, `Windows.Services.Store`, `StoreLicense`, `Trial`; **`0`** Guard DLLs in `dist\win-x64\`.
  - Assembly reflection audit across `43` referenced assemblies of `dist\win-x64\NotchPixel.dll` and `NotchPixel.Core.dll`: **`0`** Guard/Store references.
  - Embedded resources in `dist\win-x64\NotchPixel.dll`: **`22`** (`NotchPixel.g.resources` + `21` localization JSONs).

## 2. Automated Unit & Integration Test Suite (`QaRunner`)

Executed against `E:\Codes\Notch pixel\dist\win-x64\NotchPixel.Core.dll` and `NotchPixel.dll` (`34 / 34 passed, 0 failed`):

| # | Test Case | Result | Observed Details |
|---|---|---|---|
| 1 | `FreeEditionEntitlement` flags | **PASS** | `IsPermanentlyFree=True`, `IsTrial=False`, `HasTrialExpired=False`, `RequiresPurchase=False`, `RequiresStoreSignIn=False` |
| 2 | Feature unlock gates | **PASS** | `Widgets`, `Deck`, `Controls` all unlocked |
| 3 | `dist\win-x64` Guard/Store ref audit | **PASS** | `0` Guard/Store references across `43` assembly refs |
| 4 | `NotchPixel.dll` `ManifestResource` count | **PASS** | `22` embedded resources (`NotchPixel.g.resources` + 21 locales) |
| 5 | `LocalizationService` language count | **PASS** | `21` languages available |
| 6 | 21-language JSON load & resolution | **PASS** | `21/21` resolved `Music` & `Settings` strings |
| 7 | `SettingsStore` persistence | **PASS** | Created & read `%AppData%\NotchPixelFree\settings.json` |
| 8 | Default `WebPins` & `LaunchApps` | **PASS** | `WebPins.Count >= 3`, `LaunchApps.Count >= 6` |
| 9 | `NotchSettings` new properties round-trip | **PASS** | Persisted & reloaded `Wallpaper*`, `Taskbar*`, `TwitchChannel`, `YouTubeChannel`, `ChatEnabled`, `LyricsEnabled`, `RunAtStartup`, `StripPosition`, `StripOpacity`, `OverlayUpload`, `OverlayFrametime`, `BatteryEstimate`, `ClipboardList`, `Snippets` |
| 10–20 | `ClipboardHistoryService` (11 checks) | **PASS** | `AddText`, `Filter(Text)`, `AddText URL`, `Filter(ClipFilter.Links)`, `AddFiles`, `Filter(ClipFilter.Files)`, `TogglePin` on/off, `Filter(ClipFilter.Pinned)`, `SyncSnippets & Filter(Snippets)`, `Remove` |
| 21–22 | `ShelfService` (`AddPaths`, `Remove`) | **PASS** | Added `README.md`, verified removal from `Items` |
| 23 | `SystemMetricsService.Sample` | **PASS** | Live CPU `19.4%`, RAM `44%` / `31.9 GB`, 24-sample history buffers |
| 24–26 | `DeckServerService` HTTP (`127.0.0.1:47899`) | **PASS** | Started, served `"NotchPixel Deck"` HTML, dispatched `/cmd/playpause` |
| 27–28 | `LyricsService` (`ParseLrc`, `GetSyncedWindow`) | **PASS** | Parsed 4 timed lines with `[offset:500]`; accurate pre-start & mid-track window |
| 29–30 | `TwitchChatService` (`NormalizeChannelName`, `IsValidChannelName`) | **PASS** | Normalized URL/`@`/`#` handles; accepted valid & rejected invalid channel strings |
| 31 | `WindowEnumeratorService` | **PASS** | Enumerated `8` visible windows; `IsForegroundFullscreen` safe on zero & 1080p bounds |
| 32 | `SystemControlService.ReadSnapshotAsync` | **PASS** | `Vol=94%`, `Battery=N/A%` (desktop), `Charging=True`, `EstMin=N/A` without exceptions |
| 33 | `ObsWebSocketService` offline handling | **PASS** | `ConnectAsync(44999)` returned `false` gracefully; `GetRecordStatusAsync`/`ToggleRecordAsync` returned `IsConnected=false` + error string |
| 34 | `StartupService.IsEnabled` consistency | **PASS** | `IsEnabled=False` consistent with HKCU `Run\NotchPixelFree` registry state |

## 3. Live Application Runtime & Interactive UI QA

- **Release Binary (`src\NotchPixel.App\bin\x64\Release\...\NotchPixel.exe`, `PID=23308`)**:
  - Verified window style: `ExStyle = 0x08080088` (`WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`), bounds `(664, 0, 1256, 336)` (`592×336` @ 96 DPI).
  - Verified global hotkey `Ctrl+Alt+N` expands and collapses the island cleanly.
  - Clicked through all 11 tabs (`Media`, `Web`, `Notifications`, `Agents`, `Shelf`, `Clipboard`, `Widgets`, `Controls`, `Launcher`, `Deck`, `Call`) + `SettingsWindow` (`NotchPixel settings`, `980×680`, bounds `(470, 200, 1450, 880)`) via real mouse clicks (`SetCursorPos` + `mouse_event`).
  - Verified `%AppData%\NotchPixelFree\startup.log` had **zero new entries / zero errors** across the entire run.
- **Published `dist\win-x64\NotchPixel.exe` (`PID=24936`)**:
  - Smoke launch verified `HasExited=False`, `Responding=True`, `LogDelta=0`.

## 4. Known Scope Boundaries

1. **Unpackaged Notifications**: `Windows.UI.Notifications.Management.UserNotificationListener` requires packaged MSIX identity (`packaging\Package.appxmanifest`); unpackaged runs log local island notices only.
2. **Web Drawer**: Opens pinned URLs in the system default browser rather than an embedded `WebView2` control.
3. **DDC/CI Monitor Brightness**: Requires monitor hardware DDC/CI support (`dxva2.dll`); unsupported panels fall back gracefully without error.
