# Implementation & Migration Verification Report

## 1. Direct Modification & Build Status (Existing Store Product)

| Verification Gate | Status | Details & Exact Blocker |
|---|---|---|
| **Open Ghidra Project Inspected** | **Passed (Verified)** | Inspected [Notch Pixel.gpr](file:///E:/Codes/Notch%20pixel/Original%20app/Notch%20Pixel.gpr) (`NotchPixel.exe` loaded at `0x140000000`, entry `0x140013ba0`) read-only; DB left completely intact (`0` edits). |
| **Target Package Preserved Unmodified** | **Passed (Verified)** | [Original app](file:///E:/Codes/Notch%20pixel/Original%20app) retains all `339` original package files (+ Ghidra DB files) untouched, preserving `AppxSignature.p7x`. |
| **Authorized Source-Level Build of `0.5.141.0`** | **Blocked** | Publisher C# source repository (`0` `.cs`/`.sln`/`.csproj` files in `Original app\`), private code-signing credentials (`0` `.pfx`/`.snk`), and Microsoft Partner Center credentials are unavailable in this environment. |
| **Authorized MSIX Re-Signing** | **Blocked** | Cannot re-sign `KOREINDUSTRIES.NotchPixel_0.5.141.0_x64__qgfctd1hmk5vm` without publisher signing keys; unsigned/unverified tampering would violate Windows integrity and `v.vf` `SignedCms`/`BlockMatch` verification. |

---

## 2. Verification Checklist for Publisher Release Execution

Once the authorized publisher executes the changes in [FREE_EDITION_MIGRATION.md](file:///E:/Codes/Notch%20pixel/reports/FREE_EDITION_MIGRATION.md) inside the official source repository and Partner Center, the resulting release build must pass these verification checks:

1. **Startup & Single-Instance Parity**:
   - `NotchPixel.exe` -> `hostfxr_main_startupinfo` -> `H.Hz::V` acquires single-instance `Mutex`, initializes `H.HE` logger without unhandled exceptions, and launches `H.Hp`.
2. **Unrestricted Feature Availability**:
   - Launch offline and with a non-purchasing Microsoft Account: confirm Shelf (`TrialShelf` removed), Clipboard, Widgets, Controls, Deck (`DeckLicenceState` decoupled from `Q.Qt::V`), Custom Taskbar, and Live Wallpaper all operate with zero trial expiration banners (`TrialBuy`).
3. **User Data & Settings Continuity**:
   - Existing `%LocalAppData%\Packages\KOREINDUSTRIES.NotchPixel_qgfctd1hmk5vm\LocalCache\Roaming\NotchPixel\settings.json`, shelf files, and DPAPI-sealed (`M.MJ` / `l.lW`) credentials load cleanly after upgrade.
4. **Genuine Security Preservation**:
   - Verify `SignedCms` / `X509Chain` (`v.vf`) accepts the publisher's validly re-signed MSIX package and rejects tampered files.
   - Verify Phone Deck (`l.lW`, `b.bB`, `b.bg`) still requires explicit user pairing (`Allow` / `Refuse`) and uses self-signed TLS SAN-IP certs.
   - Verify `Windows.ApplicationModel.StartupTask` (`v.vg`) and `UserNotificationListener` capabilities function cleanly under Store MSIX identity.
5. **Signed MSIX & Store Submission**:
   - Valid `signtool` / Store signing signature (`AppxSignature.p7x`) and regenerated `AppxBlockMap.xml`; free SKU published cleanly in Partner Center.
