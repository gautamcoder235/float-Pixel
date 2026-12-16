# NotchPixel — Startup, Trial & Initial Check Architecture Chart Report

This report maps all initial startup, integrity, trial, Store licensing, capability, and rating checks discovered in the **Original Store Edition** ([Original app](file:///E:/Codes/Notch%20pixel/Original%20app)) via REA and ECMA-335 static inspection, contrasted with the **Permanently Free Edition** ([src](file:///E:/Codes/Notch%20pixel/src) / [dist/win-x64](file:///E:/Codes/Notch%20pixel/dist/win-x64)).

---

## 1. Summary: Is Any Trial or Guard Logic Left?

| Check / Mechanism | Original Store App (`0.5.141.0`) | Permanent Free Edition (`1.0.0`) |
|---|---|---|
| **CLI Entry & Single-Instance Mutex** | `H.Hz::V` (`0x06000789`) + `v.vn::V` (`Mutex`) | Present (`NotchPixel_FreeEdition_SingleInstance` in `App.xaml.cs`) |
| **Native Guard Binary (`np_k`)** | **Active**: `P.Pf` (`0x06002882`–`0x0600288a`) → `NotchPixel.Guard.dll!np_k` + `NotchPixel.Guard.dat` + `AesGcm.Decrypt` | **None** (`0` references in `NotchPixel.deps.json` & assemblies) |
| **Store License & Trial State Machine** | **Active**: `Q.Qt` (`0x06001F7A`–`0x06001FAE`) → `StoreContext`, `StoreAppLicense.IsActive` / `IsTrial` / `ExpirationDate`, `IslandHit.TrialBuy` (`0x04002088`) / `TrialShelf` (`0x04002089`) | **None** (replaced by `FreeEditionEntitlement`: `IsTrial=false`, `RequiresPurchase=false`) |
| **Package / Certificate Chain Check** | **Active**: `v.vf` (`0x06003200`–`0x06003204`) → `SignedCms` + `X509Chain` + `BlockMatch` + `P.Pf::o()` | **None** (standalone unpackaged / self-signed distribution) |
| **DPAPI / ECDsa Local Sealing** | **Active**: `l.lW` (`0x060017A1`, `0x060017B1`) & `M.MJ` (`0x06003D08`, `0x06003D09`) → `ProtectedData` + `ECDsa` | **None** (plain user `settings.json`, `shelf.json`, `clipboard.json`) |
| **Deck Licence Verification** | **Active**: `NotchPixel.Core.Deck.DeckLicenceState` (`None`, `Checking`, `Ok`, `Offline`, `SignIn`, `Refused`) | **None** (`DeckServerService` runs without license gating) |
| **Store Rating Prompt Logic** | **Active**: `NotchPixel.Core.Store.RatingWin` & `RatingPromptDecision` (`Show`, `TooSoon`, `AlreadyRated`, etc.) + `RequestRateAndReviewAppAsync` | **None** |
| **Startup Task & Notification Access** | **Active**: `v.vg` (`StartupTask`) & `K`/`R`/`X::MoveNext` (`UserNotificationListener`) | `StartupService` (`HKCU` Run key) + local `NotificationService` |

---

## 2. Startup & Initial Check Pipeline Flowchart

```mermaid
flowchart TD
    Entry["H.Hz::V (0x06000789, RVA 0x89C5C0) — Managed EntryPoint"]
    CLI["CLI Mode Dispatch (~10 String.Equals flag checks)"]
    Mutex["Single-Instance Check: v.vn::V TryOpenExisting & Mutex..ctor"]
    Logger["Buffered Channel Logger: H.HE::V + UnhandledException Hooks"]
    GuardQ["Async Guard Queue: P.Pf::K (ThreadPool)"]
    Host["Main Host Runner: H.Hp..ctor & H.Hp.U"]

    subgraph GuardLayer["Integrity & Guard Verification Layer"]
        GuardExec["P.Pf::S (0x06002887): Calls Guard.dll!np_k (0x1c0000b8)"]
        GuardDat["Reads NotchPixel.Guard.dat & AesGcm.Decrypt"]
        SignedCheck["v.vf (0x06003200-0x06003204): SignedCms + X509Chain + P.Pf::o"]
        DPAPI["l.lW & M.MJ: ProtectedData DPAPI + ECDsa"]
    end

    subgraph StoreTrialLayer["Store License, Trial & Rating Layer"]
        StoreCtx["Q.Qt Async Machines: StoreContext.GetDefault & GetAppLicenseAsync"]
        TrialEval["Q.Qt::V / Q.Qt::o: IsActive, IsTrial, ExpirationDate, SkuStoreId"]
        OfflineSub["OfflineLicensesChanged & GetCustomerCollectionsIdAsync"]
        DeckLic["DeckLicenceState (Ok / Offline / SignIn / Refused)"]
        TrialUI["IslandHit.TrialBuy (0x04002088) / TrialShelf (0x04002089)"]
        RatePrompt["RatingPromptDecision & RequestRateAndReviewAppAsync"]
    end

    subgraph RuntimeGates["Platform Readiness & UI Feature Gates"]
        WinOS["Environment Checks: OperatingSystem.get_Version"]
        CapStartup["v.vg::R / v.vg::G: StartupTask State & RequestEnableAsync"]
        CapNotif["0x06001B48-0x06001B4E: UserNotificationListener.RequestAccessAsync"]
        HpConsumers["H.Hp Runtime Consumers (Gp, Gz, Gf, Gh, V, KQ, So -> P.Pf::V)"]
    end

    Entry --> CLI --> Mutex --> Logger --> GuardQ --> Host
    GuardQ --> GuardExec --> GuardDat --> SignedCheck
    SignedCheck --> HpConsumers
    Host --> DPAPI
    Host --> StoreCtx --> TrialEval --> OfflineSub
    TrialEval --> TrialUI
    TrialEval --> DeckLic
    Host --> RatePrompt
    Host --> WinOS
    Host --> CapStartup
    Host --> CapNotif
    GuardExec -.->|bool / i4 / r4 gate state| HpConsumers
```

---

## 3. Initial Entitlement & Runtime Check Sequence Diagram

```mermaid
sequenceDiagram
    participant OS as Windows Loader / Appx
    participant Entry as H.Hz::V (0x06000789)
    participant Guard as P.Pf + Guard.dll (np_k)
    participant Sig as v.vf (SignedCms / X509)
    participant Store as Q.Qt (StoreContext)
    participant App as H.Hp (Main Host / UI)

    OS->>Entry: Launch NotchPixel.exe -> NotchPixel.dll
    Entry->>Entry: Parse CLI flags & acquire Mutex (0x0a000709)
    Entry->>Guard: P.Pf::K() queues background verification
    Guard->>Guard: Invoke np_k (0x06002889) + read Guard.dat + AesGcm
    Entry->>App: Construct H.Hp & enter main loop (H.Hp.U)

    par Initial Entitlement & Integrity Checks
        App->>Sig: Decode CMS signature & validate X509Chain + BlockMatch
        Sig->>Guard: Read P.Pf::o() status (0x06003204)
    and Store License / Trial Evaluation
        App->>Store: StoreContext.GetDefault() -> GetAppLicenseAsync()
        Store->>Store: Q.Qt::V / Q.Qt::o read IsActive, IsTrial, ExpirationDate
        Store-->>App: Update SkuStoreId / TrialBuy / DeckLicenceState
    end

    loop Runtime Feature Checks (H.Hp methods)
        App->>Guard: Query P.Pf::V() / P.Pf::o() / P.Pf::V(int)
        Guard-->>App: Return gate state to Gp/Gz/Gf/Gh/V/KQ/So
    end
```

---

## 4. Permanent Free Edition Architecture Comparison

```mermaid
flowchart LR
    FreeEntry["App.OnStartup (NotchPixel.App)"] --> Single["Named Mutex: NotchPixel_FreeEdition_SingleInstance"]
    Single --> Entitle["FreeEditionEntitlement.Instance (IsPermanentlyFree=true, IsTrial=false)"]
    Entitle --> Settings["SettingsStore.Load (settings.json + legacy migration)"]
    Settings --> MainWin["MainWindow (All 11+1 CardPanels Unlocked)"]
    MainWin --> Services["Core Services (GSMTC, CoreAudio, Lyrics, OBS, Twitch, Deck, Wallpaper, Taskbar)"]
```

---

## 5. Recovered Metadata Token Reference (`Original app`)

| Module | Type / Member | Token / RVA | Check Domain & APIs Observed |
|---|---|---|---|
| `NotchPixel.dll` | `H.Hz::V` | `0x06000789` (`RVA 0x89C5C0`) | Managed CLI entry point, Mutex, logger, Guard queue, `H.Hp` launch |
| `NotchPixel.dll` | `v.vn::V` | `0x0600323C` (`RVA 0xA1B204`) | Existing instance check (`Mutex.TryOpenExisting`) |
| `NotchPixel.dll` | `P.Pf::S`, `P.Pf::V`, `P.Pf::K` | `0x06002886`–`0x06002889` | Native Guard P/Invoke (`NotchPixel.Guard.dll!np_k`, `ImplMap 0x1c0000b8`), `Guard.dat`, `AesGcm` |
| `NotchPixel.dll` | `H.Hp::Gp..So`, `v.vf::b`, `P.Pc::V/G` | `0x060001C5`–`0x06003204` | Runtime callers polling `P.Pf` Guard state |
| `NotchPixel.dll` | `v.vf::V`, `v.vf::o`, `v.vf::b` | `0x06003200`–`0x06003204` | Package/CMS certificate chain verification (`SignedCms`, `X509Chain`) |
| `NotchPixel.dll` | `Q.Qt::V`, `Q.Qt::o`, `G/V/m/R/b/H/k` | `0x06001F7A`–`0x06001FAE` | `StoreContext`, `StoreAppLicense` (`IsActive`, `IsTrial`, `ExpirationDate`), `RequestRateAndReviewAppAsync` |
| `NotchPixel.dll` | `l.lW::o/j`, `M.MJ::V/o` | `0x060017A1`, `0x060017B1`, `0x06003D08`–`09` | DPAPI (`ProtectedData.Protect`/`Unprotect`) & `ECDsa` sealed state |
| `NotchPixel.dll` | `v.vg::R`, `v.vg::G` | `0x060031D6`–`0x060031D8` | `Windows.ApplicationModel.StartupTask` status & enable/disable |
| `NotchPixel.dll` | `K/R/X::MoveNext` | `0x06001B48`–`0x06001B4E` | `UserNotificationListener` permission request & notification stream |
| `NotchPixel.dll` | `IslandHit.TrialBuy`, `TrialShelf` | `0x04002088`, `0x04002089` | Trial upgrade / Store CTA UI hit targets |
| `NotchPixel.Core.dll` | `b.bB`, `b.bg`, `S.Sj` | `0x06000AFF`–`0x060016B9` | Deck self-signed cert generation (`SubjectAlternativeNameBuilder`) & RSA/ECDsa verification |

> Verification against [src](file:///E:/Codes/Notch%20pixel/src) and [dist/win-x64](file:///E:/Codes/Notch%20pixel/dist/win-x64) confirmed **0** trial checks, **0** Store SDK calls, **0** Guard dependencies, and **`34/34`** `QaRunner` passes in the Permanent Free Edition.
