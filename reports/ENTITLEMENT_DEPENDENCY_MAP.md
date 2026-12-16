# Entitlement, Integrity & Security Dependency Map

Mapped from `E:\Codes\Notch pixel\Original app\NotchPixel.dll` (`MVID: a8b4cc76-5dc0-43f8-8bdb-b344bcad3320`) and `NotchPixel.Core.dll` (`MVID: bd2592e1-5c21-4d54-b6f2-4aa0e49900b2`) via cross-type metadata token scanning (`ev_8333921e...` & `find_remaining_checks.py`).

---

## 1. Callers & Callees Across Entitlement, Guard, Integrity & Auth Components

```mermaid
flowchart LR
    subgraph EntryInit["Startup"]
        Hz["H.Hz::V (0x06000789)"]
        HpCtor["H.Hp..ctor (0x060000E7)"]
        HpU["H.Hp::U (0x060000E8)"]
        HpDisp["H.Hp::Dispose (0x06000159)"]
    end

    subgraph Commercial["Commercial Licensing & Trial"]
        Qt["Q.Qt (0x06001F7A..FAE)\nStoreContext / StoreAppLicense\nRating / CollectionId"]
        DeckLic["DeckLicenceState\n(Checking/Ok/Offline/SignIn/Refused)"]
        TrialHit["IslandHit.TrialBuy (0x04002088)\nIslandHit.TrialShelf (0x04002089)"]
    end

    subgraph GuardInt["Guard & Package Integrity"]
        Pf["P.Pf (0x06002882..288a)\nnp_k + Guard.dat + AesGcm"]
        Vf["v.vf (0x06003200..3204)\nSignedCms + X509Chain"]
        Pc["P.Pc::V/G (0x060023E4..E5)"]
    end

    subgraph AuthDPAPI["Auth & Local Protection"]
        Lw["l.lW (0x06001794..B1)\nDeck TLS/ECDsa + ProtectedData"]
        Mj["M.MJ (0x06003D08..09)\nDPAPI Protect / Unprotect"]
        CoreCert["Core: b.bB / b.bg / S.Sj\nSAN IP Self-Signed TLS & RSA/ECDsa"]
    end

    subgraph Platform["Windows Platform"]
        Vg["v.vg (0x060031D6..D8)\nStartupTask"]
        Vn["v.vn::V (0x0600323C)\nMutex TryOpenExisting"]
    end

    Hz --> Vn
    Hz -->|"P.Pf::K"| Pf
    Hz --> HpCtor
    HpCtor --> Qt
    HpCtor --> Lw
    HpDisp --> Qt
    HpDisp --> Lw
    HpU --> Vg

    HpCtor -.->|"H.Hp::Gp,Gz,Gf,Gh,V,KQ,So"| Pf
    HpCtor -.->|"H.Hp::Gh,Gq,S,x,oe,Gs,SC,RV,o"| Qt
    HpCtor -.->|"H.Hp::Gh,Gp,Gz,Gf,V,KQ,So,SC,O"| Vf
    Vf -->|"v.vf::b (0x06003204)"| Pf
    Pc -->|"P.Pf::V(i4)"| Pf
    Lw -->|"l.lW::r (0x060017A8)\nCOUPLED"| Qt
    Lw --> CoreCert
    Qt --> DeckLic
    Qt --> TrialHit
```

---

## 2. Verified Dependency Table

| Target Component | External APIs / Data Structures | Observed Callers in `NotchPixel.dll` | Coupling Note |
|---|---|---|---|
| **`Q.Qt`** (`0x06001F7A`–`0x06001FAE`) | `StoreContext`, `StoreAppLicense` (`IsActive`, `IsTrial`, `ExpirationDate`, `SkuStoreId`, `ExtendedJsonData`), `OfflineLicensesChanged`, `RequestRateAndReviewAppAsync` | `H.Hp` (`.ctor`, `Dispose`, `Gh`, `Gq`, `S`, `x`, `oe`, `Gs`, `SC`, `RV`, `o`), `KE::MoveNext`, `X::MoveNext`, **`l.lW::r`** | **Coupled to Deck** via `l.lW::r` and to UI gates (`H.Hp::Gh`/`Gq`) |
| **`P.Pf`** (`0x06002882`–`0x0600288a`) | `NotchPixel.Guard.dll!np_k` (`0x1c0000b8`), `NotchPixel.Guard.dat`, `AesGcm`, volatile `r4[]` (`GIk`), `bool` (`GIl`), `i4` (`GIQ`) | `H.Hz::V` (`K`), `H.Hp` (`Gp`, `Gz`, `Gf`, `Gh`, `V`, `KQ`, `So`), `v.vf::b`, `P.Pc::V/G` | Co-called in `H.Hp` alongside `v.vf` and `Q.Qt` |
| **`v.vf`** (`0x06003200`–`0x06003204`) | `SignedCms` (`Decode`, `CheckSignature`, `Certificates`), `X509Chain` (`Build`, `Thumbprint`, `ChainStatus`), `NotchPixel.Core.Store.BlockMatch` | `H.Hp` (`Gp`, `Gz`, `Gf`, `Gh`, `V`, `KQ`, `So`, `SC`, `O`), `v.vf::V::*` | Verifies package signature and cross-checks `P.Pf::o()` |
| **`l.lW`** (`0x06001794`–`0x060017B1`) | `ProtectedData.Protect`/`Unprotect`, `ECDsa.Create()`, `X509Certificate.Dispose`, Core `b.bB`/`b.bg`/`S.Sj` | `H.Hp` (`.ctor`, `Dispose`, `H`, `V`, `Gq`, `oN`, `os`), `R::MoveNext`, `K::V` | Legitimate TLS/pairing security **unnecessarily coupled** to `Q.Qt::V` (`l.lW::r`) |
| **`M.MJ`** (`0x06003D08`–`0x06003D09`) | `ProtectedData.Protect`/`Unprotect` (Windows DPAPI) | `H.HJ::KG/s` (`0x06000923`–`24`), `l.lc::r/B` (`0x060016DC`–`DE`) | Standalone local credential/secret encryption |
| **`v.vg`** (`0x060031D6`–`0x060031D8`) | `Windows.ApplicationModel.StartupTask` (`GetAsync`, `State`, `RequestEnableAsync`, `Disable`) | `H.Hp` (`U`, `Gv`, `oe`, `SZ`), `x::R` | Pure Store package auto-start integration |
| **`K`/`R`/`X`** (`0x06001B48`–`0x06001B4E`) | `UserNotificationListener` (`Current`, `RequestAccessAsync`, `GetNotificationsAsync`, `NotificationChanged`) | `NotchPixel.Services.NotificationAccess` consumers | Pure Windows notification mirroring capability |
