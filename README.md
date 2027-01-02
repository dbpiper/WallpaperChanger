# WallpaperChanger

> 🌐 **简体中文** | 中文用户请阅读：[**中文版 README**](README.zh-CN.md) (Chinese version)

A lightweight Windows desktop wallpaper rotation tool that lives in the system tray. Pick one or more folders as your wallpaper source, choose a fit style and an interval, and let it cycle — or save multiple scenes that switch by time range, foreground app, or power state, and flip wallpapers on demand with global hotkeys.

Built with C# / .NET 8 NativeAOT as a single self-contained executable, no runtime needed. Designed for Windows 8 and later.

| ![WallpaperChanger overview](docs/screenshot-overview.png) | ![WallpaperChanger general settings](docs/screenshot-general.png) |
|---|---|
| ![WallpaperChanger scenes](docs/screenshot-scenes.png) | ![WallpaperChanger display setup](docs/screenshot-displays.png) |

## The window

One window, five pages in the left rail:

| Page | What is on it |
|---|---|
| **Overview** | A large preview of the current wallpaper (file name over the picture, source noted beside it); three facts (in rotation / images scanned / mode); the Previous and Next buttons with the hotkey hint; three drop-downs for fit style / interval / order (changes save themselves); a strip of the last five wallpapers below |
| **Sources** | The source list (enable switch / name / path / image count / remove), add-folder, and the manual picker |
| **Display setup** | Share one wallpaper across all displays or give each its own; update together or one by one; preview each usable display's current wallpaper. Greyed out when only one usable display exists |
| **Scenes** | Scene list (default / current badges, expandable trigger and snapshot summary, missing-source or conflict warnings), create / edit / duplicate / delete scenes; scenes switch manually or by trigger |
| **General** | Start with Windows (and its "minimize to tray immediately on startup" sub-option), light / dark theme, interface language, global hotkeys, config and log location, software update |

The card at the bottom of the rail is the **rotation status card**: it shows the state (**Rotating** / **Paused**) and what a click will do (**Click to pause** / **Click to resume**); click anywhere on it to toggle automatic rotation.

The palette is a "print room": neutral plaster walls and warm-white mounts, with one safelight-orange accent doing every job that needs colour (primary action, current-print ring, switches), so the wallpaper stays the brightest thing on screen.

## Features

- **Multi-folder sources, individually switchable** — images from all *enabled* sources are merged into one rotation pool. The Sources page lists every source with its wallpaper count (recursive, subfolders included) and lets you add, remove, or turn a single source off without losing it — a disabled source simply stops contributing and comes back with one tick
- **6 fit styles** — Fill, Fit, Stretch, Tile, Center, Span (multi-monitor span supported)
- **8 switch intervals** — 1 / 5 / 10 / 30 minutes, 1 / 6 / 12 / 24 hours. The next switch time is shown in the status bar, with its day attached when the interval crosses midnight ("tomorrow 22:00")
- **Random or by modification time (newest or oldest first)**
- **Multi-monitor** — all screens share one wallpaper by default; **Display setup** shows compact previews of every usable display across the top and can give each display its own wallpaper, updating them together or one at a time (sequential mode changes only one display per Next/Previous, cycling through the list). Independent mode adds one history track per display on the overview while the main preview stays on the primary display; the setup entry is disabled when only one usable display exists
- **Desktop scenes** — save a whole wallpaper setup (enabled sources, fit style, interval, order, orientation fit, colour rhythm, display bindings) as a scene. Switch manually from the Scenes page or the tray menu, or trigger automatically by time range (overnight ranges supported), foreground app, or power state (plugged in / on battery), combining conditions with AND or OR. The default scene catches everything when no auto scene matches; validation and conflict hints appear when creating, editing, duplicating, or deleting scenes
- **Smooth scrolling** — the scene list, scene dialog, and general settings pages use eased wheel scrolling, so continuous scrolling no longer stutters
- **Smooth switches** — the installer and app turn off Windows' automatic accent color from the background (`AutoColorization`), which otherwise makes the shell re-extract an accent color on every switch and briefly stall input with the device chime
- **Light / dark theme** — one switch on the General page, remembered immediately; the window and the tray menu follow
- **Global hotkeys** (main keyboard **and** numpad), rebindable by clicking the key box on the General page:
  - `Ctrl+9` — next wallpaper
  - `Ctrl+8` — previous wallpaper (steps back through this session's history; a following `Ctrl+9` returns to the wallpaper you stepped away from)
- **History strip** — the overview keeps the **last 5** wallpapers as thumbnails: pictures only, no file names, with the one on screen ringed in accent. Click a tile to go back to it
- **Manual wallpaper picker** — curate exactly which wallpapers rotate: **Pick wallpapers** on the Sources page opens the 16:9 grid (live file-name filter plus select-all / select-none / invert acting on the filtered set, and a source filter when several sources feed it; reopening starts on the checked view). Checking any wallpaper turns manual mode on; unchecking all of them turns it off. While active, auto rotation and "next" only draw from the checked set. Selections persist across restarts; newly added images default to unchecked
- **Tray resident** — right-click the tray icon to see the scene list at the top (click to switch), followed by pause / next / previous / manual picker / open / exit; closing the window just minimizes to tray
- **Auto start with Windows** (optional) — when enabled, a **Minimize to tray immediately on startup** sub-option appears below it, checked by default. Leave it on to boot straight into the tray with no window; turn it off to open the main window at sign-in. Switching autostart off greys out the sub-option without losing its choice, so re-enabling autostart restores it. Launching the app yourself always opens its window; launching it again while it is running just brings the existing window to the front
- **Built-in auto-update** — reads the static `latest.json` manifest from the latest GitHub Release at startup (can be switched off on the General page). A newer version opens a prompt with the changelog and *Install update* / *Skip this version* / *Later*; skipped versions stay quiet until a newer release appears. Installed copies download the installer through a fallback list of public GitHub mirrors, verify its exact size and SHA-256 against the manifest, then upgrade silently after one UAC prompt. Portable copies open the download page instead
- **Supported formats** — jpg / png / jfif / bmp / webp / gif / tiff; `Thumbs.db` and corrupt images are skipped automatically
- Chinese, English and Japanese interface. **Every setting applies and saves itself the moment you change it** — drop-downs, switches, source edits, theme, language and hotkeys alike; there is no separate save step. Only if writing the config fails does a **Save settings** retry button appear at the right of the footer
- The window is a fixed 948x668: it neither maximizes nor resizes, because the layout follows the design's fixed coordinates

## Install

Grab the latest installer from the [Releases](https://github.com/tiny-andr/WallpaperChanger/releases) page (`WallpaperChanger-v<version>-win-x64.exe`, Chinese wizard, works on Windows 10/11 x64). Re-running the installer upgrades in place and keeps your existing config.

No .NET runtime needed — the app is self-contained.

> Current version: **v3.0.6**

## Usage

1. Launch WallpaperChanger — the window opens on Overview. Closing it only hides it back in the tray; click the tray icon or launch the app again to bring it back.
2. On the **Sources** page, press **Add folder** and pick an image folder; each row can be toggled or removed.
3. Back on **Overview**, press **Next wallpaper** beside the big preview to switch right away; the three drop-downs below it set fit style, interval and order, and save themselves.
4. To use different settings for different times, foreground apps, or power states, open the **Scenes** page, press **New scene**, and add auto triggers as needed.

New images added to a source folder are picked up on the next switch — every rotation re-scans the folders, so you never have to restart the app.

Config and logs live next to the exe when the directory is writable, otherwise in `%LocalAppData%\WallpaperChanger\`. The path can be opened from **General → Config & logs**.

## Build from source

Requires the .NET 8 SDK, the MSVC C++ build tools (for the NativeAOT linker), Inno Setup 6 and Python 3:

```bash
python tools/build_dist.py --notes-file release-notes.txt
```

The script publishes the NativeAOT build, compiles the installer from `tools/WallpaperChanger.iss`, and writes the update manifest. The final deliverables live only in the top-level `dist/` directory:

- `dist/WallpaperChanger-v<version>-win-x64.exe` — the versioned installer
- `dist/latest.json` — the manifest read by the built-in updater (version, notes, download URL, exact size and SHA-256); supply the notes with `--notes-file` or `--notes "text"`, otherwise `notes` is empty

Each build replaces older installers and manifests in `dist/`; any unrelated file there stops the build with an error and is left untouched. The intermediate `dotnet publish` output stays in `native/WallpaperChanger/bin/Release/net8.0-windows/win-x64/publish/` and never enters `dist/`; the tracked Inno Setup source lives in `tools/`, not in the repo root. `--skip-publish` reuses the existing publish output to rebuild just the installer and manifest. Pass `--iscc <path to ISCC.exe>` or set `ISCC` when Inno Setup is not in a common install location.

The built-in updater reads the fixed manifest `https://github.com/tiny-andr/WallpaperChanger/releases/latest/download/latest.json` (a plain release asset, not the REST API). Each release that should be offered must attach both the installer and `latest.json`:

- `version`: dotted version, e.g. `3.0.3`
- `notes`: changelog text shown in the update prompt
- `assets["windows-x64"]`: `name`, `url`, exact `size` in bytes, and `sha256` (64 hex chars; `sha256:<hex>` also accepted)

The manifest is the only trusted source for the version, URL, size and checksum; its `name` must be the canonical `WallpaperChanger-v<version>-win-x64.exe` for that `version`. Installer downloads may fall back to mirrors, but a missing SHA-256 or size refuses automatic download.

## License

MIT




