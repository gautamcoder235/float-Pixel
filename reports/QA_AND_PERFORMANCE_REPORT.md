# QA, Performance & Known Limitations Report

## 1. Build Verification
- **Command**: `dotnet clean "e:\Codes\Notch pixel\src\NotchPixel.sln" -c Release -p:Platform=x64` followed by `dotnet build ... -c Release -p:Platform=x64` and `dotnet publish ... -r win-x64 --self-contained true -o "e:\Codes\Notch pixel\dist\win-x64"`.
- **Result**: **Passed** — `0 Warning(s)`, `0 Error(s)`.
- **REA MCP Binary Audit**: Verified `NotchPixel.dll` (`22` embedded `ManifestResource`s: `NotchPixel.g.resources` + 21 localization JSONs; zero `NotchPixel.Guard.dll` / Store licensing dependencies).

## 2. Automated Functional & Localization Tests (`QaRunner`)
Executed on `.NET 10` against `dist\win-x64\NotchPixel.Core.dll` and `dist\win-x64\NotchPixel.dll`:
- **Passed**: `13 / 13` assertions (`0 failed`):
  - `FreeEditionEntitlement`: Permanently free (`IsPermanentlyFree = true`, `IsTrial = false`, `RequiresPurchase = false`, `RequiresStoreSignIn = false`).
  - **21-Language Localization**: All 21 recovered JSON files (`en`, `ar`, `cs`, `de`, `es`, `fr`, `hi`, `id`, `it`, `ja`, `ko`, `nl`, `pl`, `pt-BR`, `ru`, `th`, `tr`, `uk`, `vi`, `zh-Hans`, `zh-Hant`) loaded and resolved cleanly (`21 / 21`).
  - `SettingsStore`: Verified `settings.json` persistence and legacy Store migration.
  - `ClipboardHistoryService` & `ShelfService`: Verified add/filter/remove persistence.
  - `SystemMetricsService`: Verified live CPU (`11.9%`), RAM (`41%` / `31.9 GB`), and 24-sample history buffers.
  - `DeckServerService`: Verified `HttpListener` startup on port `47899`, HTTP `200 OK` HTML companion page, and `/cmd/playpause` command dispatch.

## 3. Runtime & Performance Verification
- **Executable**: `e:\Codes\Notch pixel\dist\win-x64\NotchPixel.exe`
- **Startup & Responsiveness**: Launched cleanly (`PID=28528`, `Alive=True`, `Responding=True`, `WorkingSet=133 MB` self-contained WPF + .NET 10 runtime).
- **Windowing**: Topmost non-activating (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`), `Ctrl+Alt+N` global hotkey verified, `SlimWhenCovered` verified, `SettingsWindow` (`980×680`) verified.
- **Crash Fix Verified**: Fixed `Mutex.ReleaseMutex()` `ApplicationException` observed in `%APPDATA%\NotchPixelFree\startup.log` when a second instance exits cleanly.

## 4. Known Limitations
1. **Unimplemented Advanced Modules**: Custom Taskbar (`ManagedShell`), Live Wallpaper (`MediaFoundation` + `chroma.ps`), OBS WebSocket client, and ETW FPS Game Strip are not implemented in this build.
2. **Windows Store `UserNotificationListener`**: Requires packaged MSIX identity (`packaging/Package.appxmanifest`) to read system toast notifications from other apps; unpackaged execution records local app notices only.
3. **Web Drawer**: Opens pinned sites in the default browser rather than an in-island embedded WebView2 frame.
4. **Hardware-Dependent Controls**: DDC/CI brightness (`dxva2.dll`) only adjusts monitors that support DDC/CI; built-in laptop panels without DDC/CI fall back gracefully without crashing.
5. **MSIX Signing**: Distributing under `packaging/Package.appxmanifest` requires `makeappx.exe` + signing with your own certificate (or Partner Center identity for Store submission).
