# Original Application Forensics Report — NotchPixel (`0.5.141.0`)

## 1. Package & Installation Metadata
- **Package Identity**: `KOREINDUSTRIES.NotchPixel` (`KOREINDUSTRIES.NotchPixel_0.5.141.0_x64__qgfctd1hmk5vm`)
- **Publisher**: `KORE INDUSTRIES` (`CN=188B0999-CD83-4750-9BC2-D7BDE437B5CB`)
- **Install Location**: `C:\Program Files\WindowsApps\KOREINDUSTRIES.NotchPixel_0.5.141.0_x64__qgfctd1hmk5vm`
- **Local User Cache**: `C:\Users\sharm\AppData\Local\Packages\KOREINDUSTRIES.NotchPixel_qgfctd1hmk5vm\LocalCache\Roaming\NotchPixel\` (`settings.json`, `notchpixel.log`, `clipboard.dat`, `clipboard-images\`, `partner.txt`, `surface-safety.json`)
- **Distribution Format**: Windows 11 MSIX (`Windows.FullTrustApplication`), x64.

---

## 2. Architecture & Technology Stack (REA MCP Verified)
| Component | Details | REA Evidence ID |
|---|---|---|
| `NotchPixel.exe` | `306,688` B native x64 .NET apphost; 12 PE resources (9 icon sizes in group `32512`, version info, manifest) | `ev_10983fae46c69f61a7ebd4505b8f3fda67af357e3fd76d1ec5a1f9cce0dd82e6` |
| `NotchPixel.dll` | `14,229,504` B `.NETCoreApp,Version=v10.0` (`cil-and-ready-to-run`); `1,900` TypeDefs, `22,917` MethodDefs, `90` AssemblyRefs, `30` ModuleRefs, `608` ImplMap P/Invokes, `24` ManifestResources | `ev_9e48c7aa53fda7e9bf559cc8ed2e4fb71f3ce856fac6330c4e049b9c4c1935d2` |
| `NotchPixel.Core.dll` | `3,100,672` B `.NETCoreApp,Version=v10.0` (`cil-and-ready-to-run`); `952` TypeDefs, `9,716` MethodDefs, `35,044` call edges, `13,437` field accesses, `2` ManifestResources | `ev_26223100ff9cd4d39389ca7bbfc261c9087bdb5264bf16a0f4a7429e7b245390` |
| `NotchPixel.Guard.dll` | `4,641,280` B native x64 PE32+ (`not-managed`, 6 sections); paired with `NotchPixel.Guard.dat` (44 B); invoked via P/Invoke `np_k` (`0x06002889`) | `ev_aedc3e68ae041a3a088047621bb66a7c01054831501f5044275c0dfdfd5e358c` |

### Rendering & Windowing Forensics (Live UIA + Win32 Probe)
- **Overlay Window**: `Class='NotchPixel.Overlay'`, `Title='NotchPixel'`, `Size=814x396`, `Rect=(553,0,1367,396)` on 1920x1080.
- **Extended Window Styles**: `ExStyle=0x82800A8` (`WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_TOPMOST`).
- **UIA Tree**: `Descendants count: 0` — the overlay is a custom GPU-composited **SkiaSharp + Vortice DirectComposition (`D3D11`)** canvas rather than standard WPF XAML controls, while the separate **Settings** window uses standard desktop controls.
- **Key Managed Dependencies** (`ev_7a5d9d19c54c2fc3eb8ff05f2fa33cdf60b224565c022e40a2adfd1676405390` + `NotchPixel.deps.json`):
  - `SkiaSharp` `4.152.1`, `SkiaSharp.Direct3D.Vortice`, `HarfBuzzSharp` `14.2.1.201`
  - `Vortice.Direct3D11/12/DirectComposition/DXGI/MediaFoundation` `3.8.3`
  - `Microsoft.Web.WebView2` `1.0.4191.47`
  - `ManagedShell` `0.0.374` (`AppBar`, `WindowsTasks`, `WindowsTray`)
  - `NAudio.Core` `2.2.0` / `NAudio.Wasapi` `22.0.0`, `QRCoder` `1.8.0`, `Velopack` `1.2.0`

---

## 3. Discovered Modules & Feature Inventory (Live Screenshots + Enum Forensics)
From live captures (`reports/screenshots/original/01_compact.png` .. `15_settings_window.png`) and REA `NotchPixel.Core.dll` type/field inspection:
1. **Dynamic Island Pill**: Top-center matte `#0D0D10` rounded pill, shrinks to slim strip when covered by a maximized window (`SlimWhenCovered`), expands smoothly on hover or `Ctrl+Alt+N`.
2. **11 Island Tabs + Settings Gear**:
   - **Music**: Album artwork + source app badge, title/artist, prev/play-pause/next, segmented green pixel progress bar with timestamps, master volume slider.
   - **Web**: Quick-pin site cards (`YT Music`, `YouTube`, `Spotify`, `+ Add a site`) backed by WebView2.
   - **Notifications**: Mirror & island notice log (`Nothing yet` empty state).
   - **Agents**: Live coding-agent tracker (`Claude`, `Codex`, `Hermes`, `Antigravity`, `Custom`) showing active count, project folder, and elapsed timer.
   - **Files (Shelf)**: Drag-and-drop stash area + `Send to phone` pill button + folder action.
   - **Clipboard**: Filter pills (`All`, `Text`, `Images`, `Snippets`), `Clear`, Grid/List toggle, horizontal preview cards (`Text` char count / `Image` resolution thumbnail).
   - **Widgets**: 2x2 Bento Grid (Calendar week strip, Circular Focus Timer `25 + 5 min`, Weather card, Live CPU/GPU/RAM sparklines + Net ↓/↑) with center floating Bell button.
   - **Controls**: Vertical `Brightness` & `Volume` pill sliders, 2x3 quick-toggle grid (`Wi-Fi`, `Bluetooth`, `Night light`, `Focus`, `Mute`, `Sound`), bottom Power Mode bar (`Battery`, `Balanced`, `Performance`).
   - **Apps**: `Screenshot`, `Snip`, `Record` action pills + 6 `+ Add` app launcher slots.
   - **Deck**: Phone companion local server (`Turn on` + `Get the app`).
   - **Calls**: Mic mute circle button, Output/Input device selectors + `Test` buttons, `Check camera` toggle.
   - **Settings Window**: 15 sidebar categories (`General`, `Accessibility`, `Appearance`, `Island`, `Taskbar`, `Panels`, `Widgets`, `Wallpaper`, `Calls`, `Streaming`, `Gaming`, `AI agents`, `Tools`, `Keys`, `About`).

---

## 4. Technical Limitations & Reconstruction Strategy
- **Not directly recoverable**: Original XAML/C# method bodies in `NotchPixel.dll` / `NotchPixel.Core.dll` (ReadyToRun + symbol obfuscation `V.*`, `o.*`, etc., `0` `#US` strings in `NotchPixel.Core.dll`).
- **Commercially gated / proprietary**: `NotchPixel.Guard.dll` (`np_k`) and `NotchPixel.Core.Store` trial/purchase/Store-rating prompts, plus the private `KOREINDUSTRIES.NotchPixel` signing identity.
- **Strategy (Approach D — Hybrid Clean-Room Reconstruction)**:
  - Reuse all 21 recovered localization JSONs, `logo-128.png`, `Geist` / `Geist Mono` fonts, and `settings.json` schema.
  - Reconstruct the exact matte `#0D0D10` island shell, 11-tab icon header with accent dot, 1:1 panel layouts, and full 15-section Settings window in `.NET 10` WPF + Win32/WinRT APIs, permanently free with zero Guard/Store dependencies.
