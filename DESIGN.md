# WallpaperChanger Design System - "The Print Room"

<!-- Established with the 2026-12-20 UI redesign (native/WallpaperChanger v3.0.1).
     Tokens live in native/WallpaperChanger/Theme.cs; this document records the
     decisions and the measured evidence behind them. -->

## Direction

A wallpaper switcher is a frame around a picture, so the frame stays matte and neutral and the wallpaper is the only saturated thing on screen. The world is a photo gallery / darkroom: plaster wall and warm-white mount in light mode, charcoal walls in dark mode, and one warm **safelight orange** accent that does every job needing colour - primary action, current-print ring, active state, switches, focus ring, progress fill. Blue is gone; nothing else competes with the imagery.

Light and dark are two rooms of the same gallery, with the same token names in `Theme.cs`:

- **Light** - a bright room, seen all day on a work monitor: plaster-grey canvas, warm-white cards, near-black ink, deep rust accent with white label text.
- **Dark** - a dim room, often beside a bright wallpaper: near-black charcoal canvas, graphite cards, warm off-white ink, lit amber accent carrying dark ink text on filled buttons.

## Contrast evidence (WCAG AA measured)

In the current palette: `Fore` 17.0:1 light / 14.9:1 dark on `Surface`; `ForeMuted` 5.5:1 / 5.9:1; `MutedStrong` 7.0:1 / 8.2:1; `AccentFore` on `Solid` 9.1:1 dark. Body text targets ≥4.5:1, large text ≥3:1.

Text on the preview's scrim and the "Now showing" pill stay white over a dark translucent layer (`NowPill`, `ThumbGradient`); the pill's dot uses the safelight orange. `TileCheckTick` follows `AccentFore` so a checked tick stays readable on the amber fill in dark mode.

## Typography and geometry

- System stacks only, resolved at runtime with CJK fallbacks: `Segoe UI Variable Text` -> `Segoe UI Semibold` for 600 weight -> `Microsoft YaHei UI`; `Cascadia Mono` -> `Consolas` only for file paths and version/build data.
- Every control draws through `Theme.UiFont(...)` with the control's `DeviceDpi` in the cache key; no hard-coded point sizes.
- Window size, rail width, card body width, radii, control heights and type sizes are constants in `Theme.cs` (`WindowW`, `RailW`, `CardPad`, `Rad*`, `BtnH`, `Fs*`, ...). `CardPanel` placement stretching and diagnostics assume the 684px card body (720 - 2×18) and the fixed 948×668 window.

## Layout and Interaction Logic

- **Rail**: three destinations (Overview / Sources / General). Selected item = `AccentSoft` rounded fill, safelight icon, semibold ink; no side bar. The foot of the rail holds the **rotation card**: dot + state ("Rotating" / "Paused"), action hint ("Click to pause/resume") and a pause/play glyph. Rotating paints it green (`Ok`), paused paints it red (`Warn`). Clicking anywhere on the card toggles rotation; it is the single persistent rotation switch on every page.
- **Overview** (one window, no scroll): *Hero card* with the 16:9 preview (cover crop, rounded, "Now showing" pill top-left, file name over a bottom scrim), three facts, Previous (outline) / Next (filled primary) actions, current source line and hotkey hint. *Rotation rules card*: Style / Interval / Order drop-downs in three equal columns; changing one applies and saves immediately, Interval restarts the timer. *Switch history card*: five-tile filmstrip, fixed tile height, current print ringed in safelight; hover lifts other tiles.
- **Sources**: page head with Add folder action on the title line; the note truncates before the action. Source list card: title + live summary, bulk actions (Enable all / Disable all / Recount) right-aligned in the header only when rows exist; each row = switch, folder name, mono path, count, trash. Second card holds picker explanation, rule, Pick wallpapers button and manual-mode badge. Empty state keeps only the body empty line.
- **General**: each concern is its own titled card - Start with Windows, Appearance, Interface language, Global hotkeys, Config & logs, Software update, Reset settings - stacked and scrollable. Start with Windows has the master switch on the header line, then a rule and the dependent "Minimize to tray immediately on startup" row (default on; disabled palette and no input while autostart is off, keeping its checked value). Header controls reserve width so notes wrap instead of running underneath.
- **Footer**: hairline; left = state dot + next-switch line + pool caption; right = transient notice, then "Changes save automatically" or (on write failure) the Save settings retry button + unsaved chip.
- **Every setting auto-applies and auto-saves** (`MainForm.ApplyLive`): no separate save step.

## Controls and States

- Buttons: Primary filled safelight; Secondary transparent with outline, hover `Hover` + `Fore`; Ghost muted label; DangerGhost hover `WarnSoft` + `Warn`. Disabled uses `DisabledBorder`/`DisabledText`.
- Fields: recessed `InputBack` at rest, `Hover` on hover, `Subtle` while open; list is an owner-drawn borderless popup with selected row in `Fore` + safelight check.
- Toggle: off = `Border` track + paper knob; on = `Solid` track + `AccentFore` knob; disabled = `DisabledBorder` track, greyed label, knob keeps its position to show the remembered value, no hover or focus ring.
- Focus: 2px `FocusRing` outline, keyboard-only (`InputMode.Keyboard`).
- Icons: 24px-grid vector strokes drawn by `IconPainter`, never glyphs or emoji.
- Scroll: quiet 3px `PageStack` thumb right-aligned, no horizontal scrolling; pages manage vertical scroll manually.

## Focus windows

A focus window is an app-owned modal dialog - the update prompt, cloud subscription form, cloud cache confirm, per-display sources form, reset confirmation and manual picker - opened through `Form.ShowDialog(owner)`. When one is on screen:

- The window casts a drop shadow so it reads as lifted off the main window. Borderless dialogs use the `CS_DROPSHADOW` focus window class; the manual picker keeps its native frame shadow.
- The main window behind it is dimmed by the modal scrim (`WallpaperChangerModalScrim`, black at alpha 110) and cannot be used until the dialog closes.
- Transient overlays that are not focus windows - drop-down lists, hover tips - stay flat and leave the main window at full brightness.

## Hover tips

Hover tips (`HoverTip` in `UiKit.cs`) are borderless click-through overlay cards: 8px horizontal / 4px vertical padding, 8px corner radius, overlay surface (`MenuBack`) with a hairline border and a light elevation shadow, 12px theme text (`FsCardNote`), menu-like 160ms fade in and 140ms fade out (snap when reduced motion is on).

- Placement: anchored to the row/card rectangle, never the pointer; 8px below it, flipped above when there is no room, clamped into the monitor working area. Long text (more than 48 characters or wider than the 360px design column) wraps at an explicit 360px width.
- Timing: waits for the system hover time after the pointer rests; moving beyond the system drag threshold restarts the wait. Immediate under diagnostic capture.
- Dismissal: mouse down, wheel, key press, drop-down open, modal dialog, page switch, and any move/resize/deactivate of the host window hide all tips at once; a watchdog guarantees the fade-out can never leave a tip stuck on screen.
- One tip per window at a time, never accepts input, exposed to UIA as `ToolTip` with its text.

## Setting defaults and reset

- Every default comes from `ConfigDefaults`; field initialisers, load fallbacks, comparison, row reset and reset-all read the same constants.
- Changed rows show a 3px accent bar on the left. Hovering or keyboard-focusing the row reveals a ↺ button (transparent until then, but still in the Tab order and UIA tree); unchanged rows have no button. Its tip reads "Reset “{setting}” to its default", right-click / Shift+F10 opens a one-item menu written as "Reset to default: {value}", and clicking resets and saves at once, moving focus to the row's control.
- General › Reset settings shows the live count of settings that differ; the button is disabled at zero. Reset all asks for confirmation first (title with the count, what returns to defaults, what is kept, and "Export a backup first" writing the ini to Downloads), resets only preference rows, keeps user data (sources, manual picks, cloud subscriptions, hotkeys, display bindings) and Windows integration (startup), and then shows "Reset N settings" with an Undo button focused.

## Motion

- Print change (the one authored moment): the hero preview swaps behind a feathered safelight gradient band travelling in the switch direction (`+1` next left→right, `-1` previous right→left); the history filmstrip lists oldest on the left and current on the right, slides one slot and extrudes the new print from the side the switch came from (next enters from the right, previous from the left) while the safelight ring glides between slots. Rapid repeated clicks retarget every tile from its painted slot; prints leaving the window slide out and release their image. Reduced motion (Windows animations off) snaps to the settled frame with state and colour feedback intact.

## Imagery / Assets

- Only real wallpaper thumbnails (16:9, cover-cropped, rounded). The preview and history tiles share `ThumbCache` sizes; history tiles reuse a fixed 128×72 design box. App icon is the existing `icon.ico`.
- No static gradients, glass, decorative shadows, emoji, or extra fonts (the transient print-change feathered reveal is motion, not decoration; the focus-window drop shadow is elevation, not decoration).

## Don'ts

- Don't reintroduce blue or a second accent; use `Theme.Accent` for actions, selection and the current print. The only other colours are the semantic `Ok` (green = live) / `Warn` (red = paused or failed) pair.
- Don't add a save button as the default path; saving is automatic, the button only appears after a failed write.
- Don't place file paths or version strings in the UI face; paths/version use mono. Numerals use the UI semibold face.
- Don't change window, rail, card body (684) or placement widths casually; `CardPanel` placement stretching and diagnostics assume these values.
- Keep diagnostic hooks and page identity intact (`ShowPage` 0/1/2, field names in `PRODUCT.md`, `Test_*` hooks used by `/langtest`, `/probe`, `/ddtest`, `/keytest`).
