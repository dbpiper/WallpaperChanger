# WallpaperChanger Design System - "The Print Room"

<!-- Established with the 2026-12-20 UI redesign (native/WallpaperChanger v3.0.1).
     Source of truth for tokens is native/WallpaperChanger/Theme.cs; this
     document records the decisions and the measured values behind them. -->

## Direction

A wallpaper switcher is a frame around a picture, so the frame stays matte and
neutral and the wallpaper is the only saturated thing on screen. The world is a
photo gallery / darkroom: plaster wall and warm-white mount in light mode,
charcoal walls in dark mode, and one warm **safelight orange** accent that does
every job needing colour - primary action, current-print ring, active state,
switches, focus ring, progress fill. Blue is gone; nothing else competes with
the imagery.

Light and dark are two rooms of the same gallery:
- **Light** - in a bright room, seen all day on a work monitor. Plaster-grey
  canvas (`#F0F1EE`), warm-white cards (`#FBFBF9`), near-black ink (`#17191B`),
  deep rust accent (`#B53D12`) with white label text.
- **Dark** - in a dim room, often beside a bright wallpaper. Near-black
  charcoal canvas (`#0F1113`), graphite cards (`#171A1D`), warm off-white ink
  (`#ECEDEE`), lit amber accent (`#F2A65A`) carrying dark ink text on filled
  buttons (`#1E1408`, 9.1:1).

## Palette (WCAG AA measured)

| Token | Light | Dark | Use |
|---|---|---|---|
| FormBack | `#F0F1EE` | `#0F1113` | window canvas, rail, footer |
| Surface | `#FBFBF9` | `#171A1D` | cards, preview ground, menus |
| InputBack | `#F4F4F1` | `#1E2226` | drop-down fields / text inputs |
| Border | `#DDDDD7` | `#2B3036` | hairline cards, dividers, field outline |
| Fore | `#17191B` | `#ECEDEE` | primary text (17.0:1 / 14.9:1 on Surface) |
| ForeMuted | `#5F6469` | `#8F969D` | captions, secondary lines (5.5:1 / 5.9:1) |
| MutedStrong | `#454A50` | `#B6BCC2` | idle labels on tinted planes (7.0:1 / 8.2:1) |
| AccentText / Accent | `#B53D12` | `#F2A65A` | links, active icons, current-print ring, dot |
| Solid / SolidHover / SolidActive | `#B53D12` / `#9C3410` / `#832B0D` | `#F2A65A` / `#FFB86C` / `#D98C42` | filled primary buttons, progress fill |
| AccentFore | `#FFFFFF` | `#1E1408` | label ink on Solid fill, switch knob when on |
| AccentSoft | `#FBE9DF` | `#33251A` | selected rail item background |
| Subtle | `#E8E8E3` | `#1E2226` | segmented track, preview ground |
| Hover | `#E1E2DD` | `#23282D` | hover fills |
| Ok | `#1E7A4B` | `#5BBF8A` | rotating / healthy / saved notices |
| Warn | `#B42318` | `#F27A72` | paused, errors, failed applies |
| FocusRing | `#B53D12` | `#F2A65A` | keyboard-only 2px outline |

Text on the preview's scrim and the "Now showing" pill stay white over a dark
translucent layer (`NowPill`, `ThumbGradient`); the pill's dot uses the safelight
orange. `TileCheckTick` follows `AccentFore` so a checked tick stays readable
on the amber fill in dark mode.

## Geometry (design px at 96 DPI, scaled once through `Gfx.S`)

- Window: `948 x 668` fixed, non-resizable, non-maximisable.
- Title bar 46; status bar 46; rail 184; page margins 22; page top 22; bottom
  16; card gap 12; card padding 18 (rotation strip: 13 vertical / 16 horizontal).
  `948 = 184 + 22 + 720 + 22`; `720 - 2*18 = 684` card body, which every card
  placement is built against. The overview fits without scrolling: 22 + 258
  hero + 12 + 86 rules + 12 + 160 history + 16 = 566 <= 576 viewport.
- Radii: window 12, card 14, rail item 9, buttons 10 (compact 8), inputs 10,
  segmented 10/7, tile 10, preview 10, switch fully rounded.
- Controls: button 38 (hero actions 44, compact 30), input 38, rail item 42,
  segmented item 28, toggle 40x22 (knob 16).

## Typography

- System stacks only, resolved at runtime with CJK fallbacks:
  `Segoe UI Variable Text` -> `Segoe UI Semibold` for 600 weight ->
  `Microsoft YaHei UI`; `Cascadia Mono` -> `Consolas` only for file paths and
  version/build data.
- Type roles: page title 20 semibold; hero preview caption 13 semibold white;
  card title 13.5 semibold; body 13.5; sub 12.5; caption 11.5; stat numerals 18
  semibold in the UI face (not mono); config path 11.5 mono.
- Every control draws through `Theme.UiFont(...)` with the control's `DeviceDpi`
  folded into the cache key; no hard-coded point sizes.

## Layout and Interaction Logic

- **Rail**: three destinations (Overview / Sources / General). Selected item =
  `AccentSoft` rounded fill, safelight icon, semibold ink; no side bar. The
  foot of the rail holds the **rotation card**: dot + state ("Rotating" /
  "Paused"), action hint ("Click to pause/resume") and a pause/play glyph.
  Rotating paints it green (`Ok`), paused paints it red (`Warn`) - dot, label,
  glyph, border and a faint wash. Clicking anywhere on the card toggles
  rotation; it is the single persistent rotation switch on every page.
- **Overview** (one window, no scroll):
  1. *Hero card*: 384x216 16:9 preview (cover crop, rounded 10, 1px border,
     "Now showing" pill top-left, file name over a bottom scrim) beside a 276px
     column: three facts (value above label), 1px rule, equal Previous (outline)
     and Next wallpaper (filled primary, trailing arrow) buttons 44 high, the
     current source line (`From - <folder>`), and a compact hotkey hint.
  2. *Rotation rules card*: Style / Interval / Order drop-downs in three equal
     columns, each with a caption above the field. Changing one applies and
     saves immediately; Interval restarts the timer.
  3. *Switch history card*: titled card with a five-tile filmstrip. Tiles are
     fixed 128x72 design px with 11px gaps (five fill the 684 body exactly;
     height never changes with count), the current print has a 2px safelight
     ring + light wash; hover lifts other tiles; caption under the strip.
- **Sources**: page head with Add folder action on the title line; the note
  truncates with an ellipsis before the action. Source list card: title + live
  summary note, bulk actions (Enable all / Disable all / Recount) right-aligned
  in the header only when rows exist; each row = switch, folder name, mono path,
  count, trash. Second card holds the picker explanation, rule, Pick wallpapers
  button and manual-mode badge. Empty state keeps only the body empty line (no
  repeated note).
- **General**: each concern is its own titled card - Start with Windows,
  Appearance (Light/Dark segmented), Interface language, Global hotkeys, Config
  & logs, Software update - stacked and scrollable. Header controls reserve
  width so notes wrap instead of running underneath. The Start with Windows
  card holds two rows: the master autostart switch sits on the header line,
  then a 1px rule, then the dependent "Minimize to tray immediately on
  startup" row (semibold body label, muted caption below, switch pinned to the
  same right edge as the header switch). It is on by default. While autostart
  is off, that row's label, caption and switch all use the disabled palette
  and ignore pointer/keyboard, but keep their checked value so re-enabling
  autostart restores the choice.
- **Footer**: hairline; left = state dot (green when rotation is live, red
  when paused) + next-switch line + middle dot + pool caption; right = transient
  notice, then either "Changes save automatically" or (on write failure) the
  Primary Save settings retry button + unsaved chip.
- **Every setting auto-applies and auto-saves** (`MainForm.ApplyLive`): style,
  interval, order, sources add/remove/toggle, auto-start, update check, theme,
  language, hotkeys, and manual picker. No separate save step.

## Controls and States

- Buttons: Primary filled safelight; Secondary transparent with Border outline,
  hover Hover + Fore; Ghost muted label, hover Hover + Fore; DangerGhost hover
  WarnSoft + Warn. Disabled uses DisabledBorder/DisabledText.
- Fields: recessed `InputBack` at rest, Hover on hover, Subtle while open;
  outline Border (hover ForeMuted). List is an owner-drawn borderless popup with
  selected row in Fore + safelight check.
- Toggle: off = Border track + paper knob; on = Solid track + AccentFore knob;
  hover brightens the track. Disabled = DisabledBorder track, greyed caption
  and note (DisabledText), knob keeps its position to show the remembered
  value, no hover or focus ring.
- Focus: 2px `FocusRing` outline, keyboard-only (`InputMode.Keyboard`).
- Icons: 24px-grid vector strokes drawn by `IconPainter` at 1.5-1.8 stroke,
  never glyphs or emoji.
- Scroll: quiet 3px PageStack thumb right-aligned, no horizontal scrolling;
  pages manage vertical scroll manually.

## Imagery / Assets

- Only real wallpaper thumbnails (16:9, cover-cropped, rounded 10). The preview
  and history tiles share `ThumbCache` sizes; history tiles reuse a fixed
  128x72 design box. App icon is the existing `icon.ico`.
- No gradients, glass, decorative shadows, emoji, or extra fonts.

## Don'ts

- Don't reintroduce blue or a second accent; use `Theme.Accent` for actions,
  selection and the current print. The only other colours are the semantic
  `Ok` (green = live) / `Warn` (red = paused or failed) pair.
- Don't add a save button as the default path; saving is automatic, the button
  only appears after a failed write.
- Don't place file paths or version strings in the UI face; paths/version use
  mono. Numerals use the UI semibold face.
- Don't change window, rail, card body (684) or placement widths casually;
  `CardPanel` placement stretching and diagnostics assume these values.
- Keep diagnostic hooks and page identity intact (`ShowPage` 0/1/2, field names
  `cmbStyle/cmbInterval/cmbOrder/cmbLang/btnNext/btnPrev/rail/footer/factVal`,
  `Test_*` hooks used by `/langtest`, `/probe`, `/ddtest`, `/keytest`).
