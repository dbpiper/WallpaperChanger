# Product

<!-- impeccable:product-schema 1 -->

## Platform

adaptive

<!-- Native Windows desktop utility (C# / .NET 8 NativeAOT, self-painted Win32 UI),
     not a web app or mobile shell. No other platform target exists in the repo. -->

## Users

Windows desktop users who collect wallpaper image folders and want their desktop to
change on its own. The app lives in the system tray for weeks; users interact with it
in short bursts: glance at what is showing, press "next" or a hotkey, occasionally
pause rotation, add a folder, or narrow rotation to hand-picked images.

## Product Purpose

Rotate desktop wallpapers from one or more local folders on a timer, and let the user
step to the next / previous wallpaper instantly with buttons or global hotkeys.
Success means the user never has to think about the tool for long: the current
wallpaper is obvious, switching is one click, and rotation rules (interval, order,
fit style, sources, hand-picked subset) are discoverable and take effect reliably.

## Positioning

A single small always-available window plus tray menu that combines: multiple source
folders with per-source enable/disable, six Windows wallpaper fit styles, eight
interval steps, random / newest-first / oldest-first order, a session history filmstrip
with back/forward, and a thumbnail picker for restricting rotation to a checked subset.
No account, no online wallpaper library, no background service.

## Operating Context

- Windows 10/11 x64, native shell, fixed-size window (980x668 design px, DPI-scaled),
  borderless with custom title bar; closing hides to tray.
- Light and dark theme, three UI languages (zh-CN / en / ja); changes of theme and
  language apply immediately.
- Rotation re-scans enabled folders on each switch; new files join automatically.
- Diagnostics (`/layout`, `/probe`, `/langtest`, `/dpiwindow`, `/updatewindow`, ...)
  drive the real window and take screenshots, so control names and page identity
  (page 0 overview, page 1 sources, page 2 general) are load-bearing.

## Capabilities and Constraints

- One window, three pages: Overview (current wallpaper, switch actions, rotation
  knobs, history filmstrip), Sources (folder list with switches, add/remove, pick
  wallpapers manually), General (startup, appearance/language, hotkeys, config path,
  update).
- Must keep working diagnostics hooks: fields `cmbStyle`, `cmbInterval`, `cmbOrder`,
  `cmbLang`, `btnNext`, `btnPrev`, `rail`, `footer`, `factVal0..2`; page titles must
  track `nav.sources` / `nav.general`; card titles/notes must track their Loc keys.
- Self-painted GDI+ controls, all metrics through `Gfx.S()` DPI scaling; fixed
  coordinate layout inside cards.
- Constraints: no WinForms native controls for visible UI, no external assets beyond
  `icon.ico`, no NuGet dependencies.

## Brand Commitments

Existing name: WallpaperChanger. No formal brand system; the only existing asset is
the app icon (`icon.ico`, a framed picture mark) and the "wallpaper" subject itself.

## Evidence on Hand

- `README.md` / `README.zh-CN.md` describe the feature set and UI pages.
- `docs/screenshot-overview.png` shows the previous overview design (v2).
- Current implementation lives in `native/WallpaperChanger/*.cs` (v3.0.1).

## Product Principles

1. The wallpaper is the hero; chrome recedes.
2. Switching is one obvious action; rotation state is readable at a glance.
3. Every setting applies the moment it is changed; no hidden second step.
4. Empty, loading, error and busy states say what is happening and what recovers it.
5. Native, DPI-correct, keyboard-reachable, quiet in the tray.

## Accessibility & Inclusion

- All text must clear WCAG AA contrast (4.5:1 body, 3:1 large) in both themes.
- Keyboard focus visible on interactive controls when navigating by keyboard.
- Three UI languages with identical key sets; no text clipping at 125%/150% DPI.
