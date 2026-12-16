# Performance Report — NotchPixel Permanent Free Edition

All measurements were recorded directly on Windows 11 (`x64`, `1920×1080`, `96 DPI / 1.00×` scale) during live execution of the Release `x64` build and self-contained `win-x64` published executable.

## 1. Build & Footprint Metrics

| Metric | Observed Measurement | Notes |
|---|---|---|
| Clean Release\|x64 solution clean | `0.69 s` | `dotnet clean NotchPixel.sln -c Release -p:Platform=x64` |
| Release\|x64 solution build | `6.03 s` | `0 Warning(s), 0 Error(s)` |
| Self-contained `dist\win-x64\` size | `204.79 MB` (`477` files) | Includes bundled `.NET 10` Windows Desktop runtime |
| `NotchPixel.exe` (apphost) | `172,544` bytes (`~168.5 KB`) | `dist\win-x64\NotchPixel.exe` |
| `NotchPixel.dll` | `9,525,248` bytes (`~9.08 MB`) | Includes embedded fonts & 21 localization JSONs |
| `NotchPixel.Core.dll` | `224,768` bytes (`~219.5 KB`) | Core services, scene contracts, settings |

## 2. Live Runtime Memory & Idle CPU

| Target Binary | PID | Alive / Responding | Working Set (`WorkingSet64`) | Private Memory (`PrivateMemorySize64`) | Idle CPU % (2 s window) | `startup.log` Errors |
|---|---|---|---|---|---|---|
| Release `NotchPixel.exe` (`bin\x64\Release\...`) | `23308` | `True` / `True` | `156.79 MB` | `73.74 MB` | `0.54%` | `0` |
| Published `dist\win-x64\NotchPixel.exe` | `24936` | `True` / `True` | `151.90 MB` | `75.20 MB` | N/A (2 s smoke) | `0` |

## 3. UI Timing & Telemetry Characteristics

- **Tick Loop**: `DispatcherTimer` at `1000 ms` intervals updating clock, fullscreen/covered checks, focus countdown, and live system telemetry.
- **Animation Pacing (`MotionSpec`)**: Expand/collapse durations `180 ms` (`fast`), `260 ms` (`normal`), `360 ms` (`slow`); directional tab slide `150 ms`; visualizer tick `85 ms` (disabled automatically when `ReduceMotion` is enabled or `Visualizer == "off"`).
- **Audio / Video / Network Isolation**:
  - `LyricsService` caches fetched LRCLIB responses in memory (`ConcurrentDictionary`) with `6 s` HTTP timeout.
  - `ObsWebSocketService` uses a `4 s` connection timeout and fails gracefully when OBS is offline without blocking the UI thread.
  - `TwitchChatService` bounds chat history to a `10..500` message ring buffer (default `100`).
