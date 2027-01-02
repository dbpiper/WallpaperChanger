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

- **Rail**: five destinations in fixed order: Overview / Sources / Display configuration / Scenes / General. **General always stays at the bottom below every feature page**; future feature pages must be inserted before General so it never moves up. Selected item = `AccentSoft` rounded fill, safelight icon, semibold ink; no side bar. The foot of the rail holds the **rotation card**: dot + state ("Rotating" / "Paused"), action hint ("Click to pause/resume") and a pause/play glyph. Rotating paints it green (`Ok`), paused paints it red (`Warn`). Clicking anywhere on the card toggles rotation; it is the single persistent rotation switch on every page.
- **Overview** (one window, no scroll): *Hero card* with the 16:9 preview (cover crop, rounded, "Now showing" pill top-left, file name over a bottom scrim), three facts, Previous (outline) / Next (filled primary) actions, current source line and hotkey hint. *Rotation rules card*: Style / Interval / Order drop-downs in three equal columns; changing one applies and saves immediately, Interval restarts the timer. *Switch history card*: five-tile filmstrip, fixed tile height, current print ringed in safelight; hover lifts other tiles.
- **Sources**: page head with Add folder action on the title line; the note truncates before the action. Source list card: title + live summary, bulk actions (Enable all / Disable all / Recount) right-aligned in the header only when rows exist; each row = switch, folder name, mono path, count, trash. Second card holds picker explanation, rule, Pick wallpapers button and manual-mode badge. Empty state keeps only the body empty line.
- **General**: each concern is its own titled card - Start with Windows, Appearance, Interface language, Global hotkeys, Config & logs, Software update, Reset settings - stacked and scrollable. Start with Windows has the master switch on the header line, then a rule and the dependent "Minimize to tray immediately on startup" row (default on; disabled palette and no input while autostart is off, keeping its checked value). Header controls reserve width so notes wrap instead of running underneath.
- **Scenes**: page head with the note and the primary "New scene" action; one card holds the scene list. Each row (64px) shows the expand chevron, name, badges (Default / Current / Drifted / Needs attention), trigger summary in muted small text, the 3px accent bar on the current row and an always-visible `···` action button; its menu starts with `Activate scene` (clickable on every row; on the current scene it re-applies the snapshot and clears the drift badge) then Duplicate, Edit and Delete. Expanding a row (only by clicking its header/chevron; clicking the detail grid does not collapse it) reveals a compact read-only detail grid: sources, style, interval, order, aspect-aware, color rhythm, display mode/update/bindings with fallback warnings, and the trigger summary. The `···` menu lists Activate (always enabled; on the current scene it re-applies the scene snapshot over the live settings and clears the drift badge), Duplicate (copies the snapshot as a new scene named `New scene`, then `New scene (1)`, `New scene (2)`, localized, and runs the same cross-scene conflict validation as creation, so duplicating a scene whose triggers conflict with its source is rejected with the conflict message), Edit and Delete. Default scene is the first row and its delete menu item is disabled (greyed, not clickable, skipped by keyboard). The `···` menu and the add-condition picker are flat self-drawn popup cards (`SceneMenuForm`), not focus windows.
- **Scene form and delete confirmation**: focus windows opened with `ShowDialog(owner)` on a uniform `FormBack` canvas. The scene dialog follows the user's Fluent 2 / Windows 11 direction and is deliberately as wide as the main window — `920x780` max (clamped to the work area; content scrolls), 32px gutter, 24px card padding, 4px spacing grid. Header: 20px semibold title + muted 12px subtitle, 32px close button; header drags the window. Name block sits on the canvas: bold `名称` label with a right-aligned `n/40` counter at the field's edge, a rounded input sized to fit 40 widest characters of the body font (min 280px, clamped to content width; focused accent border, placeholder hidden on focus, note swaps to inline `Warn` error after touch/save; default scene name read-only with no note). Opening a new scene focuses the empty name field; editing an existing named scene leaves it unfocused so the accent border only appears after the user clicks or tabs into it. Three `Surface` `ScenePanel` cards (8px radius, hairline dividers) with 15px semibold section titles and muted 12px descriptions: **Auto triggers** first (one full-width 36px secondary `+ 时间段` button; after adding, the button stays visible but disabled with a quiet `每个场景只能添加一个时间段条件` note — no foreground-app or power-state condition exists in the form; `InputBack` well plate with a 36px header and right-aligned `DangerGhost` trash button; 7 equal-height day chips, Start/End time inputs as two native digit fields per time with a drawn colon between hour and minute — no calendar or grid popup — plus compact quick-day ghost buttons with adaptive two-line fallback; an `AccentText` `次日` hint marks overnight ranges), **Wallpaper settings** (header `Fill from current settings`, source chips as Fluent checkbox+icon toggles in a flow layout with a live `n/total selected` count, never tall bordered cards; 3-column style/interval/order dropdowns; hairline-separated 48px settings rows for aspect / colour rhythm with 44px indented sub-option rows), and **Displays** (two 36px settings rows — `显示模式` and `更新方式` — with a 440px two-option segmented control each, so all four options read as two labelled pairs; independent-only per-monitor source binding rows via a nested `DisplaySourceForm`, mode-specific hint). A visible quiet right-edge scrollbar thumb (drag or track-page plus wheel/Tab auto-scroll) lives in the outer margin lane; non-name validation errors pin in a `WarnSoft` banner with a warning icon above the footer (never buried inside scroll content) while scrolling brings the failing row/name into view. Footer: `取消` (standard) left of the accent `保存` action, right-aligned (Fluent DialogButtons order). Delete confirmation is a 520x232 focus dialog with a DangerGhost delete button.
- **Footer**: hairline; left = state dot + next-switch line + pool caption; right = transient notice, then "Changes save automatically" or (on write failure) the Save settings retry button + unsaved chip.
- **Every setting auto-applies and auto-saves** (`MainForm.ApplyLive`): no separate save step.
- **Tray scenes at top**: the tray menu lists scenes flat at the top of the first-level menu (default scene first, then user scenes, no submenu and no separator between them), with the current scene checked and the trigger summary as the item tooltip. A separator splits this scene list from the original action block (Next, Previous, Pause/Resume, Manual selection, Open settings, separator, Exit). Picking a scene applies it immediately. The scene block rebuilds on menu open and on scene/language changes.

## Controls and States

- Buttons: Primary filled safelight; Secondary transparent with outline, hover `Hover` + `Fore`; Ghost muted label; DangerGhost hover `WarnSoft` + `Warn`. Disabled uses `DisabledBorder`/`DisabledText`.
- Fields: recessed `InputBack` at rest, `Hover` on hover, `Subtle` while open; list is an owner-drawn borderless popup with selected row in `Fore` + safelight check.
- Toggle: off = `Border` track + paper knob; on = `Solid` track + `AccentFore` knob; disabled = `DisabledBorder` track, greyed label, knob keeps its position to show the remembered value, no hover or focus ring.
- Focus: 2px `FocusRing` outline, keyboard-only (`InputMode.Keyboard`).
- Icons: 24px-grid vector strokes drawn by `IconPainter`, never glyphs or emoji.
- Scroll: quiet 3px `PageStack` thumb right-aligned, no horizontal scrolling; pages manage vertical scroll manually.

## Focus windows

A focus window is an app-owned modal dialog - the update prompt, cloud subscription form, cloud cache confirm, per-display sources form, scene form, scene delete confirmation, reset confirmation and manual picker - opened through `Form.ShowDialog(owner)`. When one is on screen:

- A focus window is application-modal, never system-topmost: neither the dialog nor the owner is put in the `TopMost` band. The dialog is owned by the owner and sits directly above the scrim, with the owner below it in the normal z-order band, so other applications can come to the foreground and cover the app normally; closing returns focus to the owner only while this app still owns the foreground.
- The window casts a drop shadow so it reads as lifted off the main window. Borderless dialogs use the `CS_DROPSHADOW` focus window class; the manual picker keeps its native frame shadow.
- The main window behind it is dimmed by the modal scrim (`WallpaperChangerModalScrim`, black at alpha 110). Its content cannot be clicked until the dialog closes, but its top title band still drags the window: the scrim moves the disabled owner (and follows it) without taking foreground (`MA_NOACTIVATE`); all other clicks on the scrim are swallowed.
- Borderless focus windows have no system title bar, so every one of them attaches its header area (`FocusWindowDrag.Attach`, delegating to `WM_NCLBUTTONDOWN/HTCAPTION`) — the dialog can always be dragged by its title area while the owner stays locked behind the scrim; the owner's draggable band height is `Form.ModalDragBandDesign` (`-1` = `Theme.TitleBarH`, `SceneForm` = `HeaderH`).
- Text fields are native `EDIT` controls wrapped by `Shim.TextBox`: Ctrl+A/C/X/V/Z, Shift+F10/Apps and a right-click Cut/Copy/Paste/Select-all menu work, IME stays available for text fields only (the shim detaches the default IME context from every self-drawn window), and `MaxLength` is enforced for typing, paste, programmatic `Text` and UIA `SetValue`.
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
- Keep diagnostic hooks and page identity intact (`ShowPage` 0..4, field names in `PRODUCT.md`, `Test_*` hooks used by `/langtest`, `/probe`, `/ddtest`, `/keytest`).
