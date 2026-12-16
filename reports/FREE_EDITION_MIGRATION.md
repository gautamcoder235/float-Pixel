# Authorized Free-Edition Migration Plan & Blocker Assessment

## 1. Existing-Product Modification vs. Available Artifacts

Per project policy, transforming the existing `KOREINDUSTRIES.NotchPixel` (`0.5.141.0`) product into a permanently free release requires modifying the **publisher-controlled source codebase**, rebuilding signed binaries, and updating the Microsoft Store Partner Center submission.

### Current Availability & Exact Blockers

| Required Asset / Access | Present in `Original app\`? | Blocker Impact |
|---|---|---|
| **Original C# Source Repository (`0.5.141.0`)** | **No** (`0` `.cs` / `.csproj` / `.sln` files) | `NotchPixel.dll` & `NotchPixel.Core.dll` are ReadyToRun obfuscated assemblies (`k.*`, `l.*`, `Q.*`, `H.*`, `v.*`) with no `#US` string table. |
| **Publisher Signing Key (`.pfx` / Trusted Root Cert)** | **No** (only public `AppxSignature.p7x`) | Modifying any byte in `NotchPixel.dll` / `NotchPixel.exe` invalidates `AppxSignature.p7x` and `SignedCms` (`v.vf`), preventing MSIX installation under `KOREINDUSTRIES.NotchPixel`. |
| **Microsoft Store Partner Center Access** | **No** | Changing pricing/SKU (`StoreAppLicense`) for existing `KOREINDUSTRIES.NotchPixel` Store users requires publisher Partner Center configuration. |
| **Ghidra Database Reality** | `Notch Pixel.gpr` (`NotchPixel.exe`) open | Ghidra only stores database annotations for `NotchPixel.exe` (native `hostfxr` apphost). **Ghidra DB edits do NOT modify the executable on disk**, and binary-patching compiled Store/Guard DRM (`P.Pf` / `NotchPixel.Guard.dll`) is disallowed and insecure. |

**Conclusion**: Direct modification and re-signing of the original compiled [Original app](file:///E:/Codes/Notch%20pixel/Original%20app) binaries is **blocked** without the publisher's original source repository, private signing certificate, and Store Partner Center credentials.

---

## 2. Exact Source-Level Changes Required in the Publisher Pipeline

When executed inside the original publisher repository, the authorized migration cleanly separates commercial gates from legitimate security:

1. **Replace `Q.Qt` (`StoreContext` Entitlement Layer)**:
   - Update `Q.Qt::V` (`IsActive` / `IsTrial` / `ExpirationDate` evaluation) and `m::MoveNext` (`GetAppLicenseAsync`) to resolve a permanent free entitlement model (`IsActive = true`, `IsTrial = false`, `ExpirationDate = DateTimeOffset.MaxValue`) without blocking offline startups or showing expiration notices.
2. **Decouple `l.lW` (`Deck` Security) from Store Checks**:
   - Remove the call edge `l.lW::r` (`0x060017A8`) -> `Q.Qt::V` and treat `DeckLicenceState.Ok` unconditionally when local Wi-Fi/Private-network & Phone pairing security passes.
   - **Keep intact**: `ProtectedData` (`M.MJ`, `l.lW`), `ECDsa` keys, and `b.bB` SAN-IP TLS certificate generation so unauthorized phones on LAN still require explicit user pairing approval (`DeckAllow` / `DeckRefuse`).
3. **Retire Trial UI Gates**:
   - Remove `IslandHit.TrialBuy` (`0x04002088`) and `IslandHit.TrialShelf` (`0x04002089`) conditional branches from `H.Hp` (`Gh`, `Gq`, `SC`) so Shelf, Clipboard, Widgets, and Deck remain unlocked for every user.
4. **Decouple Native Guard (`P.Pf`) Commercial Coupling**:
   - In the publisher build, ensure `P.Pf` / `v.vf` (`SignedCms`, `X509Chain`, `BlockMatch`) validate **publisher Authenticode / package integrity only**, without gating features on commercial license SKUs; update `H.Hp` callers (`Gp`, `Gz`, `Gf`, `Gh`, `V`, `KQ`, `So`) accordingly.
5. **Preserve Platform & Stability Layers**:
   - Keep `NotchPixel.exe` apphost (`10.0.14`), `H.Hz::V` Mutex/logger (`H.HE`), `v.vg` (`StartupTask`), `UserNotificationListener` (`0x06001B48`–`4E`), and crash handlers untouched.
6. **Store Configuration & Packaging**:
   - Set product price to **Free (Permanent)** without trial in Microsoft Partner Center, or sign an updated MSIX with the publisher's official Store / EV certificate and updated `AppxBlockMap.xml`.

*(Note: For independent offline evaluation where original publisher assets are unavailable, a separate clean-room permanently-free build already exists in [src](file:///E:/Codes/Notch%20pixel/src) / [dist/win-x64](file:///E:/Codes/Notch%20pixel/dist/win-x64), kept completely separate from [Original app](file:///E:/Codes/Notch%20pixel/Original%20app).)*
