# Visual Parity Report — NotchPixel Permanent Free Edition

Side-by-side pixel comparisons were executed on the rebuilt Release `x64` binary between live captures of the Windows Store original (`reports/screenshots/original/`) and our final captures (`reports/screenshots/final/`), after expanding `MotionSpec.ExpandedHeight` to `288.0` DIPs and tightening `SettingsWindow` sidebar item padding (`12,7,12,7`) to resolve bottom clipping observed in initial QA.

## Measured Card-Region Comparison (`550×290` crop at `x=145..695, y=4..294`)

| Panel | Original Capture | Final Capture | MAE (0–255) | Pixel Similarity | Key Visual Alignment |
|---|---|---|---|---|---|
| **Notifications** | `original/06_notifications.png` | `final/06_notifications.png` | `4.91` | **98.1%** | Centered Lucide bell, localized headline & subtitle |
| **Apps & Capture** | `original/12_apps.png` | `final/12_apps.png` | `8.78` | **96.6%** | 3 capture pills (`Screenshot`, `Snip`, `Record`) + 6 dashed `+ Add` slots |
| **Web** | `original/05_web.png` | `final/05_web.png` | `11.13` | **95.6%** | 3 colored pin cards (`YT Music`, `YouTube`, `Spotify`), `+ Add a site`, unclipped bottom hint |
| **Agents** | `original/07_agents.png` | `final/07_agents.png` | `11.28` | **95.6%** | `0 working` status pill + empty state alignment |
| **File Shelf** | `original/08_files.png` | `final/08_files.png` | `15.74` | **93.8%** | `Shelf` header, white `Send to phone` + `Clear` pills, unclipped `16px` dashed dropzone |
| **Widgets** | `original/10_widgets.png` | `final/10_widgets.png` | `17.55` | **93.1%** | 2×2 Bento grid (Calendar week strip, Focus ring, Weather + note button, CPU/GPU/RAM sparklines + Rx/Tx) + center Bell |
| **Calls** | `original/14_calls.png` | `final/14_calls.png` | `17.62` | **93.1%** | Circular Mic mute toggle, dark matte output/input ComboBoxes, `Test` & `Check camera` pills |
| **Deck** | `original/13_deck.png` | `final/13_deck.png` | `18.42` | **92.8%** | Headline, companion description, white `Turn on` + `Get the app` pills |
| **Clipboard** | `original/09_clipboard.png` | `final/09_clipboard.png` | `21.27` | **91.7%** | All 7 filter pills (`All`..`Snippets`), `Clear`, Cards/List layout toggle, per-card Pin/Remove buttons *(MAE reflects live clipboard content difference)* |
| **Music** | `original/04_music.png` | `final/04_music.png` | `34.01` | **86.7%** | `96×96` album art + badge + blurred backdrop, vector `⏮ ⏸ ⏭` + lyrics toggle, 48-dot progress bar, timestamps, thin volume slider *(MAE reflects live song/art difference)* |
| **Controls** | `original/11_controls.png` | `final/11_controls.png` | `37.62` | **85.2%** | Dual rounded vertical `Brightness` & `Volume` pills, 2×3 quick tiles with `>` overlay triggers, 3-segment Power Mode bar |

- **Mean across all 11 card panels**: `MAE = 18.03`, **Pixel Similarity = 92.9%**.

## Layout Bugs Identified & Verified Fixed During Visual QA

1. **Bottom 8 DIP Panel Clipping (Fixed & Re-verified)**:
   - *Initial defect*: `MotionSpec.ExpandedHeight = 278.0` left `210` DIPs inside `PanelContainer` while panels declared `Height="218"`, slicing `"Add a site: any page, signed in, one click away."` in `WebPanelView` (`05_web.png`: MAE `17.22` / `93.2%`), clipping the bottom dashed border in `ShelfPanelView`, and clipping the bottom Bento borders in `WidgetsPanelView`.
   - *Fix verified*: `MotionSpec.ExpandedHeight` raised to `288.0` (`MainWindow` `Width="592" Height="336"`). Re-captured `05_web.png` (`MAE=11.13`, `95.6%`), `08_files.png` (`MAE=15.74`, `93.8%`), and `10_widgets.png` (`MAE=17.55`, `93.1%`) show complete unclipped borders and text.
2. **Settings Sidebar 15th Category Fold (Fixed & Re-verified)**:
   - *Initial defect*: `About` (15th sidebar item) sat below the visible fold in `SettingsWindow` (`980×680`).
   - *Fix verified*: Tightening sidebar item padding to `Thickness(12, 7, 12, 7)` made all 15 categories (`General` through `About`) visible simultaneously in `final/15_settings_window.png`.

## Remaining Visual Differences

- **Compositor Pipeline**: Original uses `SkiaSharp + Vortice.DirectComposition` (`WS_EX_NOREDIRECTIONBITMAP`) with native GPU acrylic/HLSL shaders; reconstruction uses hardware-accelerated WPF (`AllowsTransparency="True"`), causing slight sub-pixel anti-aliasing and translucent backdrop differences.
- **Compact Mode Under Maximized Windows**: `final/01_compact.png` reflects live `SlimWhenCovered = true` activation (`188×10` slim strip) when a maximized window covers top-center.
- **Settings Sidebar Icons**: `SettingsWindow` sidebar categories (`final/15_settings_window.png`) render clean text labels without left-side category icons.
