# Ghidra Project Audit — `Notch Pixel`

## 1. Open Ghidra Project Inventory

Audited directly against the live opened Ghidra project without creating a new project or modifying the existing database or target binaries:

- **Project Descriptor**: [Notch Pixel.gpr](file:///E:/Codes/Notch%20pixel/Original%20app/Notch%20Pixel.gpr)
- **Repository Directory**: `E:\Codes\Notch pixel\Original app\Notch Pixel.rep`
- **Active Lock File**: `E:\Codes\Notch pixel\Original app\Notch Pixel.lock` (active CodeBrowser session running under `javaw`, PID `16356`, Ghidra `12.0.1_PUBLIC` with `GhidraMCPPlugin` HTTP server on port `8080`).
- **Imported Program Records (`Notch Pixel.rep\idata\00\00000000.prp`)**:
  - `1` imported program: **`NotchPixel.exe`** (`CONTENT_TYPE="Program"`, `FILE_ID="1a7875ed91710714823863000"`, `PARENT="/"`, `READ_ONLY="false"`).
  - Unloaded companion binaries present in the same directory ([Original app](file:///E:/Codes/Notch%20pixel/Original%20app), `352` files including project artifacts): `NotchPixel.dll` (`14,229,504` B), `NotchPixel.Core.dll` (`3,100,672` B), `NotchPixel.Guard.dll` (`4,641,280` B), `NotchPixel.Guard.dat` (`44` B), `AppxManifest.xml`, `AppxSignature.p7x` (`12,215` B), `NotchPixel.deps.json`, and `NotchPixel.runtimeconfig.json`.

---

## 2. Memory Map of Loaded `NotchPixel.exe` (`ghidra/list_segments`)

| Region | Start Address | End Address | Role |
|---|---|---|---|
| `Headers` | `140000000` | `1400003ff` | PE32+ DOS/NT/Section headers |
| `.text` | `140001000` | `1400193ff` | Native x64 CoreCLR .NET apphost machine code (`10.0.14`) |
| `.rdata` | `14001a000` | `1400265ff` | IAT, CFG guard dispatch pointer, read-only UTF-8/UTF-16 strings |
| `.data` | `140027000` | `140028a3f` | Apphost bound managed DLL path (`NotchPixel.dll` at `140027360`), bundle flags, locks |
| `.pdata` | `140029000` | `14002a5ff` | x64 unwind exception metadata |
| `.reloc` | `14002b000` | `14002b3ff` | Base relocation table |
| `.rsrc` | `14002c000` | `14004f9ff` | Win32 resources + embedded application manifest (`14004f48c`) |
| `tdb` | `ff00000000` | `ff0000184f` | Ghidra type database overlay |

---

## 3. Exports, Cursor State & Key Verified Symbols

- **`get_current_address` / `get_current_function`**: `entry` at `0x140013ba0` (`undefined entry(void)`).
- **`list_exports`**: `entry -> 140013ba0`.
- **`list_imports` (sample of observed Windows/CRT imports)**: `KERNEL32` (`GetModuleFileNameW`, `LoadLibraryExW`, `GetProcAddress`, `FindFirstFileExW`, `CreateActCtxW`, `ActivateActCtx`, `IsDebuggerPresent`, `SwitchToThread`, `RaiseException`), `ADVAPI32` (`RegOpenKeyExW`, `RegGetValueW`, `RegCloseKey`, `RegisterEventSourceW`, `ReportEventW`), `SHELL32` (`ShellExecuteW`), `USER32` (`MessageBoxW`), CFG/CRT (`_guard_check_icall`, `_initterm`, `_initterm_e`, `__p___wargv`, `__p___argc`).
- **Embedded Manifest (`0x14004f48c`)**: Declares `NotchPixel.App` `0.1.0.0`, `requestedExecutionLevel level="asInvoker"`, `dpiAwareness=PerMonitorV2`, `longPathAware=true`.

---

## 4. Publisher Source & Signing Asset Availability Check

A read-only recursive scan across [Original app](file:///E:/Codes/Notch%20pixel/Original%20app) (`352` files) confirmed:

- `.cs`, `.csproj`, `.sln` (original publisher source `0.5.141.0`): **0 files present**
- `.pfx`, `.p12`, `.snk`, `.key`, `.cer`, `.crt`, `.pem` (publisher private signing keys): **0 files present** (only public package signature `AppxSignature.p7x`)
- `.pdb` debugging symbols for `NotchPixel` assemblies: **0 files present**
- Partner Center / Store configuration secrets (`.publishsettings`): **0 files present**

> **Database Preservation & Binary Reality**: Modifying annotations or bytes inside the Ghidra database (`Notch Pixel.gpr` / `.rep`) updates only Ghidra's analysis database; it does **not** alter `NotchPixel.exe`, `NotchPixel.dll`, or the MSIX signature (`AppxSignature.p7x`). Because `NotchPixel.exe` in Ghidra is solely a standard .NET `10.0.14` native apphost binding `NotchPixel.dll`, all application startup, Store licensing, integrity, and UI logic live inside the companion ReadyToRun/.NET assemblies (`NotchPixel.dll`, `NotchPixel.Core.dll`) and `NotchPixel.Guard.dll`.
