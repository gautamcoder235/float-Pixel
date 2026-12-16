# NotchPixel — Startup Architecture (Function-Level Map)

## 1. End-to-End Boot Sequence

1. **Windows MSIX Activation (`AppxManifest.xml`)**:
   - Launches `NotchPixel.exe` (`KOREINDUSTRIES.NotchPixel_0.5.141.0_x64__qgfctd1hmk5vm`, capabilities: `runFullTrust`, `userNotificationListener`, `graphicsCaptureWithoutBorder`, `location`, `microphone`, `webcam`).
2. **Native .NET 10.0.14 Apphost (`NotchPixel.exe`, Verified in Ghidra)**:
   - **`entry` (`0x140013ba0`)**: Calls `__security_init_cookie` (`FUN_140014384`) followed by CRT startup `FUN_140013a1c`.
   - **`FUN_140013a1c` (`__scrt_common_main_seh`)**: Acquires CRT startup lock, executes `_initterm_e` / `_initterm`, fetches environment & wide argv (`__p___wargv`, `__p___argc`), and invokes `FUN_140003270` (`wmain`).
   - **`FUN_140003270` (`wmain`)**: Checks diagnostic tracing (`FUN_14000f7d0`), sets custom TLS error writer `FUN_140004320`, and delegates to `FUN_1400024a0(argc, wargv)`.
   - **`FUN_1400024a0` (Hostfxr Launcher)**:
     - Resolves current executable full path (`FUN_14000b2d0` + `FUN_14000ca80`).
     - Decodes bound managed DLL path from `.data` at **`&DAT_140027360`** (`"NotchPixel.dll"`) via `MultiByteToWideChar(65001)`.
     - Checks single-file bundle header indicator (`DAT_140027138`, unbundled in this MSIX).
     - Calls **`FUN_140001670`** (using `FUN_140001300`, `FUN_140009890`, `FUN_14000e470` `"hostfxr.dll"`, `FUN_14000b510`) to resolve and load `hostfxr.dll`.
     - Resolves **`hostfxr_main_startupinfo`** (`0x14001f340`) and **`hostfxr_set_error_writer`** (`0x14001f320`) via `GetProcAddress`, invoking CoreCLR (`NotchPixel.runtimeconfig.json` -> `.NET 10.0.14`) via `_guard_dispatch_icall_14001a458` into `NotchPixel.dll`.
3. **Managed Entry Point (`NotchPixel.dll`, Verified via REA `ev_c3eb...` / `ev_24b7...`)**:
   - **`H.Hz::V` (`0x06000789`, `RVA = 0x89C5C0`)**:
     - Dispatches ~10 CLI string comparisons (`String.Equals`) for helper launch flags.
     - Single-instance check: `v.vn::V` (`0x0600323C` -> `Mutex.TryOpenExisting`) and `System.Threading.Mutex..ctor` (`0x0a000709`).
     - Initializes async channel file logger **`H.HE::V`** (`0x0600077e`) using `BoundedChannel` -> `StreamWriter` / `FileStream.Flush` and `AppDomain.ProcessExit`.
     - Queues native Guard verification asynchronously on `ThreadPool` via **`P.Pf::K`** (`0x06002886`).
     - Attaches `AppDomain.UnhandledException` and `TaskScheduler.UnobservedTaskException` global handlers (`o.V` `0x0600078e`, `V.V` `0x0600078c`).
     - Constructs main desktop coordinator **`H.Hp..ctor`** (`0x060000e7`) and runs `H.Hp.K` (`0x060000e3`), `H.Hp.G` (`0x060000e5`), and `H.Hp.U` (`0x060000e8`) alongside background monitor thread `G.V` (`0x06000790`).

---

## 2. Startup Call-Graph Diagram

```mermaid
flowchart TD
    NativeEntry["NotchPixel.exe: entry (0x140013ba0)"] --> SecCookie["FUN_140014384 (__security_init_cookie)"]
    NativeEntry --> ScrtMain["FUN_140013a1c (__scrt_common_main_seh)"]
    ScrtMain --> WMain["FUN_140003270 (wmain) -> Trace FUN_14000f7d0"]
    WMain --> Launcher["FUN_1400024a0 (Bound DLL &DAT_140027360 = NotchPixel.dll)"]
    Launcher --> LoadHostfxr["FUN_140001670 -> FUN_140009890 -> FUN_14000e470 (hostfxr.dll)"]
    LoadHostfxr --> HostfxrCall["hostfxr_main_startupinfo (0x14001f340)"]
    HostfxrCall --> ManagedEntry["NotchPixel.dll: H.Hz::V (0x06000789)"]

    ManagedEntry --> CLIDispatch["CLI Mode Checks (~10 String.Equals)"]
    ManagedEntry --> MutexCheck["v.vn::V TryOpenExisting & Mutex..ctor"]
    ManagedEntry --> LoggerInit["H.HE::V (0x0600077e) BoundedChannel Logger"]
    ManagedEntry --> GuardAsync["P.Pf::K (0x06002886) -> ThreadPool -> P.Pf::S"]
    ManagedEntry --> HostCtor["H.Hp..ctor (0x060000e7) -> Q.Qt / l.lW / v.vf / v.vg"]
    HostCtor --> HostRun["H.Hp.U (0x060000e8) Runtime Loop"]
```

---

## 3. Verified External Native & WinRT Startup Dependencies

| Boundary Target | Caller Location | Purpose |
|---|---|---|
| `hostfxr.dll` (`hostfxr_main_startupinfo`) | `NotchPixel.exe::FUN_1400024a0` (`0x1400024a0`) | Boots CoreCLR `.NET 10.0` runtime & `NotchPixel.dll` |
| `NotchPixel.Guard.dll!np_k` (`ImplMap 0x1c0000b8`) | `NotchPixel.dll::P.Pf::S` (`0x06002887`) | Guard verification + `NotchPixel.Guard.dat` + `AesGcm` |
| `Windows.Services.Store.StoreContext` | `NotchPixel.dll::Q.Qt` (`0x06001F7A`–`0x06001FAE`) | Store license & trial evaluation (`IsActive`, `IsTrial`, `ExpirationDate`) |
| `Windows.ApplicationModel.StartupTask` | `NotchPixel.dll::v.vg` (`0x060031D6`–`0x060031D8`) | Packaged MSIX auto-start status & enablement |
| `Windows.UI.Notifications.Management.UserNotificationListener` | `NotchPixel.dll` `0x06001B48`–`0x06001B4E` | Windows notification mirror permission & event subscription |
