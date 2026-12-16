# Security Component Analysis — 6-Category Classification

To prepare an authorized migration to a permanently free edition **without compromising genuine application security or platform stability**, every startup, integrity, auth, and entitlement mechanism observed in [NotchPixel.dll](file:///E:/Codes/Notch%20pixel/Original%20app/NotchPixel.dll) and [NotchPixel.Core.dll](file:///E:/Codes/Notch%20pixel/Original%20app/NotchPixel.Core.dll) is classified strictly by function.

---

## Classification Matrix

### 1. Commercial Product-Model Enforcement (Remove / Replace in Authorized Free Build)
| Component | Observed Evidence | Role | Action in Authorized Migration |
|---|---|---|---|
| **Store Entitlement Engine (`Q.Qt`)** | `StoreContext.GetDefault`, `GetAppLicenseAsync`, `StoreAppLicense.IsActive`, `IsTrial`, `ExpirationDate`, `SkuStoreId`, `GetCustomerCollectionsIdAsync` (`0x06001F7A`–`0x06001FAE`) | Enforces Store trial countdown, purchase requirement, and SKU ownership | **Remove gating / return unrestricted free entitlement** (or retire paid/trial SKUs in Partner Center) |
| **Trial CTA Hit Targets** | `NotchPixel.Scene.IslandHit.TrialBuy` (`0x04002088`), `TrialShelf` (`0x04002089`), localization strings (`"{0} days left in your free trial"`, `"Your trial has ended"`) | Renders buy/upgrade overlays and restricts post-trial features | **Remove UI gates and trial notifications** |
| **Deck Licence Gate (`DeckLicenceState`)** | `NotchPixel.Core.Deck.DeckLicenceState` (`Checking`, `Ok`, `Offline`, `SignIn`, `Refused`), `l.lW::r` calling `Q.Qt::V` | Ties Phone Deck remote usage to Microsoft Store ownership | **Decouple `l.lW` from `Q.Qt::V`**; preserve device-pairing crypto while removing purchase check |
| **Store Rating Prompts** | `NotchPixel.Core.Store.RatingWin`, `RatingPromptDecision`, `StoreContext.RequestRateAndReviewAppAsync` | Prompts Store review after usage milestones (`FilesSentToPhone`, `GameSessionWithStrip`, `IslandOpens`) | Optional / non-enforcing; decouple from license state |

### 2. Application Integrity & Security (PRESERVE / Decouple from Commerce)
| Component | Observed Evidence | Role | Security Classification & Action |
|---|---|---|---|
| **Package / CMS Signature Verification (`v.vf`)** | `SignedCms.Decode`/`CheckSignature`, `X509Chain.Build` (`0x06003200`–`0x06003203`), `BlockMatch` | Detects tampering of MSIX/authenticode signature and package block integrity | **Legitimate tampering defense — PRESERVE**, but decouple `v.vf::b` (`0x06003204`) if `Guard.dll` conflates integrity with paid SKU gating |
| **Native Guard Integrity/DRM Hybrid (`P.Pf` + `Guard.dll`)** | `P.Pf::S` -> `np_k`, `NotchPixel.Guard.dat`, `AesGcm.Decrypt`, checked by `H.Hp` & `v.vf::b` | Acts as both anti-tamper guard and runtime gate (`P.Pf::V/o`) alongside `Q.Qt` | Publisher must cleanly separate anti-tamper integrity from license/trial checks at source level (never bypass in third-party binaries) |
| **DPAPI Local Data Sealing (`M.MJ`, `l.lW`)** | `ProtectedData.Protect`/`Unprotect` (`DataProtectionScope`, `0x060017A1`, `0x060017B1`, `0x06003D08`–`09`) | Encrypts local secrets/pairing keys using per-user/per-machine Windows DPAPI | **Essential credential security — PRESERVE** |
| **Cryptographic Signature Helpers (`Core: S.Sj`)** | `RSA.VerifyData`, `ECDsa.VerifyData`, `X509BasicConstraintsExtension` (`0x06000AFF`–`0x06000B02`) | Validates signatures and certificate CA constraints | **Legitimate security — PRESERVE** |
| **Apphost CFG & Exception Guards** | `NotchPixel.exe` `_guard_check_icall`, `__security_init_cookie` (`FUN_140014384`), AppDomain/Task unhandled handlers | Mitigates memory corruption / unhandled termination | **Essential stability & exploit mitigation — PRESERVE** |

### 3. Windows Platform Integration (PRESERVE)
- `v.vn::V` / `H.Hz::V` single-instance `System.Threading.Mutex`.
- `v.vg::R/G` (`Windows.ApplicationModel.StartupTask` auto-launch integration).
- `K/R/X::MoveNext` (`UserNotificationListener` access check & toast streaming, requires MSIX capability).
- `System.OperatingSystem.get_Version` checks, `DPI=PerMonitorV2` manifest (`0x14004f48c`), `WDA_EXCLUDEFROMCAPTURE`, `DirectComposition` overlay styling.

### 4. Authentication & Account Security (PRESERVE)
- **`b.bB` / `b.bg` (`NotchPixel.Core.dll`)** & **`l.lW` (`NotchPixel.dll`)**: Generates per-device self-signed TLS SAN-IP certificates (`SubjectAlternativeNameBuilder.AddIpAddress` -> `CreateSelfSigned` -> `LoadPkcs12`) and `ECDsa` pairing trust (`Allow` / `Refuse` phone in UI). Essential so LAN phones cannot spoof commands over the Deck server; **only** `l.lW::r -> Q.Qt::V` coupling should be removed.

### 5. General Application Initialization (PRESERVE)
- `NotchPixel.exe` native apphost (`FUN_1400024a0` -> `hostfxr.dll`), `H.Hz::V` CLI dispatch, `H.HE` buffered async file logger, settings JSON schema loading, and 21-language embedded localization resources.

### 6. Feature-Specific Functionality (PRESERVE)
- Dynamic Island Skia/DComp scenes (`NotchPixel.Scene`), GSMTC media session, NAudio WASAPI / CoreAudio controls, `ManagedShell` taskbar, `Vortice.MediaFoundation` live wallpaper + HLSL shaders (`chroma.ps`), `WebView2`, OBS WebSocket / Twitch chat, Widgets, and Game Strip.

---

## Summary of Misclassification Risks Avoided

Removing `ProtectedData` (`M.MJ`/`l.lW`), `SignedCms`/`X509Chain` (`v.vf`), or Phone Deck `ECDsa`/TLS certificates (`b.bB`/`b.bg`) would expose stored tokens and allow unauthenticated LAN PC control. Only **`Q.Qt` store/trial checks, `TrialBuy`/`TrialShelf` UI gates, `DeckLicenceState` Store coupling (`l.lW::r`), and commercial `Guard` flags** belong strictly to the paid/trial product model.
