# Family Photo Screensaver

A Windows screensaver (`.scr`) that displays family photos and videos from local folders as an animated collage, built with C# / .NET 8 / WPF.

## Goals

- Smooth, GPU-accelerated display of large personal libraries (tens of thousands of files) with no stuttering.
- Videos are played as if they are an image and at random point in the video
- Multiple display styles sharing one content pipeline: **scrolling collage wall**, **shifting mosaic grid**, **photo stacks**, etc.
- Videos play muted inline; an interactive mode allows unmute, extend, full-screen, pause, hide and favorite without exiting.
- Offline, no telemetry. The only network calls are to the family calendar links the user added (`Core/Calendars/CalendarDownload`); with none, there are none. Those links are secret: never log them or show them outside Settings.
- Multiple options for sorting algorithms
- Interactive mode allows ability to rewind, pause, fast forward scrolling and select an image to make full screen, etc.
- The only way for the user to exit is to press escape twice (it also closes itself when the monitors turn off)

## Tech stack

- .NET 8, WPF, C# (nullable enabled, `LangVersion` latest).
- Video: WPF `MediaElement` (Windows Media Foundation). If codec/perf issues appear (HEVC, many concurrent videos), evaluate LibVLCSharp.WPF as a fallback — ask before switching.
- EXIF/metadata: `MetadataExtractor` NuGet package.
- Calendars: `Ical.Net` NuGet package (brings `NodaTime`).
- Offline reverse geocoding: bundled GeoNames `cities15000` dataset (or similar) with a simple nearest-neighbor lookup (KD-tree or grid bucket). No web APIs.
- Settings and index cache: JSON via `System.Text.Json`.
- Tests: xUnit for non-UI logic.

## Solution layout

See `docs/architecture.md` for the folders and how they fit together. In short: UI-free logic goes in `src/FamilyScreensaver.Core` with tests in `tests/FamilyScreensaver.Tests`; everything that touches WPF or Windows goes in `src/FamilyScreensaver`; developer-only programs go in `tools`.

## Documentation and releases

- `README.md` is for people using or building the app, `CHANGELOG.md` lists changes per version, and longer documents go in `docs/`.
- Add user-visible changes to *Unreleased* in `CHANGELOG.md` as they are made.
- Releases follow `docs/releasing.md`. Never commit build output (`bin`, `obj`, `artifacts`, `.scr`).
- Never commit personal details: real server paths, photo names, home locations or family names. Use made-up examples in tests and docs.

## Screensaver contract (must follow exactly)

Windows calls the `.scr` with these args (case-insensitive; may appear as `/c:1234`, `/p 1234`, etc.):

| Arg | Behavior |
|---|---|
| `/s` | Run full-screen on all monitors. |
| `/c` or `/c:<hwnd>` | Show settings dialog (owned by hwnd if given). |
| `/p <hwnd>` | Render a small live preview as a child of `hwnd` (use `HwndSource` with `WS_CHILD`; exit when the parent is destroyed, when our own child window is closed (the dialog reuses the parent and closes only the child), or when a newer preview starts in the same parent; `Core/PreviewLifetime`). |
| *(none)* | Treat as `/c`. |

- Only one `/s` instance at a time (named mutex).
- Hide the cursor in `/s` mode; show it in interactive mode.
- Set `ES_DISPLAY_REQUIRED` is NOT needed (Windows manages this), but do not block sleep longer than the system would. WPF's `MediaElement` holds display- and system-required while any video plays, so once Windows' idle clock (`GetLastInputInfo`) passes the power plan's display-off time (or sleep time, if shorter; `Core/Input/DisplayRest`), `VideoTileController.Rest` freezes every clip; input resumes them. Windows seems to restart its display countdown when the videos let go, so at the next check the app turns the monitors off itself (`SC_MONITORPOWER` posted to one of its own windows; never broadcast it, that makes the monitors flicker), unless another program is asking to keep the display on or the plan's display-off time is "never". This includes a full-screen video. Q (keep the screen on) never rests. When Windows reports the monitors off, whoever turned them off (`GUID_CONSOLE_DISPLAY_STATE` via `RegisterPowerSettingNotification`), the screensaver closes. Otherwise Esc twice is the only way out.
- Build output: `FamilyScreensaver.exe` → post-build copy to `FamilyScreensaver.scr`. The release is one self-contained file (`win-x64`), `FamilyScreensaverSetup.exe`: the same program, acting as setup when its name contains "Setup" (`Modes/SetupMode.cs`, `Core/Setup`). It installs to `System32\FamilyScreensaver.scr`, asking first if a version is already there. Only the file changes run as administrator; choosing the screensaver is per user.
- All file paths must be absolute; the working directory when Windows launches a `.scr` is unpredictable.

## Input behavior

**Normal mode**
- Any key, mouse click, or mouse movement beyond a threshold (~10 px from the initial position, ignore the first move event) → but then bring up the interactive mode.
- **Space** → enter interactive mode (do not exit). Show a faint "Space for controls" hint in a corner for the first few seconds.
- must press escape twice to exit the screen saver (show this as a hint on the screen when the mouse is moved or any key is pressed)

**Interactive mode** (all scrolling/animation paused, cursor visible, help overlay showing all the keyboard shortcuts for controls)

| Key | Action |
|---|---|
| Space | Resume / leave interactive mode |
| Arrow keys / mouse | Select a tile (highlight it) |
| M | Unmute selected video (only one video ever has audio) |
| F | Toggle selected item full-screen (a full-screen video starts with sound on — every other video goes quiet — and loops until closed). While full screen, ← → step through the item's own folder in date-taken order (ignoring On this day / location filters; hidden items skipped; the info bar shows "N of M"), ↑ ↓ step through the tiles on screen. A full-screen video shows a control bar (play/pause, time, scrub bar, length, sound); clicks on it go to the bar, not to tile selection |
| P | Play / pause the full-screen video |
| S | Favorite selected item |
| O | Switch to only "On this day" items |
| L | Cycle location views: Everything → Near home → Around each saved place (combines with O; keeps N's flip) |
| N | Flip the current place: Near home ↔ Away from home, Around X ↔ Not around X, a G cluster ↔ everything but it; with no place on, Away from home |
| G | The cluster around the selected item: within 15 miles, the unbroken run in time with no gap over 1 hour between photos; G again returns to everything |
| D | Next display style (Wall → Mosaic → Photo stacks → Time & Place Moments) on every screen, or just the screen under the mouse with "Each screen on its own"; lasts until exit, restarts the Rotate countdown, saved setting unchanged |
| H | Hide selected item (fade it out, persist) |
| ? or F1 | Open the guide (features, usage, installing; `Windows/GuideOverlay.xaml`) on the screen in use; while open, ↑ ↓ PgUp PgDn Home End / wheel scroll it, Esc ? F1 Space close it, and interactive mode doesn't time out. The shortcut panel is always shown in interactive mode |
| C | Exit to Settings: starts this program with `/c` (UseShellExecute=false), then closes the screensaver |
| [ ] (or , .) / mouse wheel | Rewind / fast-forward (Wall style); with a video full screen, [ ] jump back / ahead 10 s |
| Enter / double-click | Same as F |
| K | Family calendar on every screen, or back to the photos (also works on the first press in normal mode). While it shows: ↑ ↓ [ ] wheel scroll the selected pane, ← → or the mouse select calendar or agenda, click / Enter / F opens an event's box, where arrows and brackets step through events in time and Esc closes it (not counted towards exiting). Photo keys do nothing |
| Q | Override windows screen of timer and keep screensaver active for a selectable amount of time (default 2 hours) |
| Esc | Exit screensaver (Esc twice). While an item is full screen, Esc just closes full screen (like F) and doesn't count towards the two presses |

- Auto-return to normal mode after N seconds of no input (setting, default 5 s, range 3–30 s). Not while something is full screen, a video has sound, or the guide or a calendar event is open; Windows' monitor-off time still applies then.
- In interactive mode, mouse movement does not exit.

## Content pipeline

1. **MediaIndexer** scans configured folders recursively on a background thread. Allow multiple folder paths to be added. Allow folder paths to be removed. Supported: `.jpg .jpeg .png .heic .webp .bmp .gif .tif .tiff` and `.mp4 .mov .m4v .wmv .avi .3gp`. Cache results in `%AppData%\FamilyScreensaver\index.json` keyed by path + size + last-write-time; rescan incrementally on start. Display can begin from the cache immediately.
2. **Metadata**: EXIF DateTimeOriginal (fallback: file creation/modified time), GPS lat/lon, orientation. Videos use container creation date where available, and their track rotation as an EXIF-style orientation (MetadataExtractor reports the angle counter-clockwise: the usual phone portrait matrix comes out as 270 → orientation 6). When extraction changes, bump `MetadataReader.Version`; if cached items can be fixed without reading the files, do it in `Upgrade` (a full re-read of a 130k-item network library is slow).
3. **MediaPicker** (single shared instance across all monitors) chooses the next item by weight:
   - Hidden → never shown.
   - Favorite → weight × `FavoriteBoost` (default 3).
   - "On this day": items whose month/day are within ±`OnThisDayWindowDays` (default 3) of today in a prior year → weight × `OnThisDayBoost` (default 4; 1 = off).
   - Make "On this day" a mode change shortcut in the **Interactive mode**
   - Location views: "Near home" / "Away from home" (a circle: `Home` + radius), "Around <saved place>", and "around here" (G). Items without GPS are left out of every location view.
   - Recently shown (last ~200 items) → excluded, so no repeats. Use a Low-Discrepancy Sequence algorithm for selecting pictures to reduce clumping of related items. Use a similar methos for choosing the start point in a video clip.
   - Never hand the same item to two monitors at once.
4. **ImageLoader** decodes ahead (configurable, ~10 items) using `BitmapImage` with `DecodePixelWidth/Height` set to the tile's on-screen size, applies EXIF rotation, and `Freeze()`s the bitmaps. Never decode full-resolution phone images on the UI thread.
5. **VideoTileController**: videos play muted for the whole time their tile is on screen, starting at a random (low-discrepancy) offset that leaves at least 10 s, and looping to the start at the end. `MaxConcurrentVideos` optionally caps how many play at once (default: no limit); over the cap, tiles show a poster frame until another video leaves the screen. Mosaic changes video tiles on the same schedule as photos. Release `MediaElement`s promptly to avoid leaks.

## Layout engines

All implement `ILayoutEngine` (Initialize(canvas, size, picker, loader), Start, Pause, Resume, Stop, GetSelectableTiles). Use `CompositionTarget.Rendering` or storyboard animations; keep per-frame allocations at zero.

- **CollageWallLayout**: `Rows` rows (any resolution) of mixed-size tiles (respect aspect ratio, justified-gallery style) scrolling slowly in one direction; new tiles stream in at the edge, offscreen tiles are recycled.
- **MosaicGridLayout**: `Rows` rows of equal-width columns: 3:2 landscape cells, and every other column has a portrait cell two rows tall (two with 5+ rows). Each cell prefers a photo of its own shape (waits ~1 s for one, then crops whatever is ready); every few seconds a random tile flips/crossfades to a new item.
- **PhotoStackLayout** ("Photo stacks"): borderless photos at their own aspect ratio, about one row tall (`Rows`), captioned like the other styles, drop onto a dark backdrop with slight random rotation and a shadow; old ones slide off when the pile gets too big.
- **MomentsLayout** ("Time & Place Moments"): the picker's next item seeds a moment — `MediaPicker.MomentAround` gathers the eligible items around it by the G rule (15 miles, no gap over 1 h; a seed without GPS uses its own folder) via `Core/Layouts/Moments`. Up to `Moments.MaxTiles(Rows)` of them (one drawn at random from each equal stretch of the moment, seed kept, and at least one video if the moment has any) are arranged as justified rows filling the screen, titled with the place and date/time range; after `MomentSeconds` (5–120, default 20) it crossfades to the next moment. Seeds whose moment has fewer than 3 items are passed over (up to 8 tries). [ ] step back / forward through the last 30 moments.
- Open to other layouts and display styles.
- Setting `DisplayStyle` = Wall | Mosaic | Polaroid (= Photo stacks; the old name is kept so existing settings files still load) | Moments (= Time & Place Moments) | Rotate (rotate between all four every N minutes, 1–240; 0 = never, the default).

## Family calendar

- Comes up on every monitor every `EveryMinutes` for `ShowSeconds`, pausing the layouts and videos underneath (`CalendarSchedule`; both clocks stop while someone uses the controls). Never automatically without a calendar that has loaded. It doesn't stop the Rotate timer, because stopping restarts its countdown.
- Each calendar is an iCal link (`webcal://` = `https://`) or an `.ics` path. Refreshed every 30 min (2 min after a failure); the last good copy is kept in `%AppData%\FamilyScreensaver\calendars`, named by a hash of the link, and deleted with the calendar. Events cover 12 months back to 24 ahead.
- On an upright screen the agenda goes above (Left) or below (Right) the calendar.

## Captions

- Show the full date taken (e.g. "June 14, 2014"; Arial unless another font is chosen) and place (e.g. "Asheville, NC") when available. Toggle via setting; font size scales with tile size; hide on tiles too small to read.
- Reverse geocoding is offline only, and the dataset is loaded lazily on a background thread.

## Multi-monitor

- One `SaverWindow` per monitor (`System.Windows.Forms.Screen.AllScreens` or Win32 `EnumDisplayMonitors`), positioned with per-monitor DPI awareness (`PerMonitorV2` in the app manifest).
- Each monitor runs its own layout instance; all share the MediaPicker and ImageLoader.
- Setting: same style on all screens vs. different style per screen.

## Settings (`AppSettings`)

| Setting | Default |
|---|---|
| `Folders` (list) | `%USERPROFILE%\Pictures` |
| `IncludeSubfolders` | true |
| `IncludeVideos` | true |
| `DisplayStyle` | Wall |
| `RotateMinutes` (0–240, 0 = never) | 0 (never) |
| `ScrollSpeed` (1–10) | 3 |
| `MosaicFlipSeconds` | 4 |
| `MomentSeconds` (5–120) | 20 |
| `Rows` (2–6; wall and mosaic rows on any screen, photo stacks size to match) | 3 |
| `MaxConcurrentVideos` (-1 = no limit, 0 = stills only, 1–8) | -1 (no limit) |
| `ShowCaptions` | true |
| `CaptionFont` ("" = Arial; the font for the whole screensaver) | "" |
| `Calendar.Sources` (name, link, color) | empty |
| `Calendar.EveryMinutes` (0–120, 0 = only with K), `ShowSeconds` (5–300) | 10, 30 |
| `Calendar.ShowCalendar`, `ShowAgenda`, `AgendaSide` | true, true, Right |
| `Calendar.Range` (Weeks = this week + `FutureWeeks` 0–7, or Month), `WeekStart` (Sunday / Monday) | Weeks, 3, Sunday |
| `Calendar.AgendaWidthPercent` (15–50, of the screen's width; not on upright screens) | 15 |
| `Calendar.CalendarFontPercent`, `AgendaFontPercent`, `DetailFontPercent` (50–200) | 100 |
| `Calendar.*Color` (background, text, headings, lines, today, outline around today; odd-numbered months get a slightly lighter background, `OddMonthBackground`) | dark theme |
| `CaptionSizePercent` (50–200) | 100 |
| `OnThisDayBoost` | 4 |
| `OnThisDayWindowDays` | 3 |
| `FavoriteBoost` | 3 |
| `InteractiveTimeoutSeconds` (3–30) | 5 |
| `MultiMonitorMode` | SameStyle |
| `Home` (lat, lon, `RadiusKm`; Settings shows miles) | not set (25-mile radius once set; other places 20 miles) |
| `Places` (name, lat, lon, radius km) | empty |
| `StartLocation` | Everything (or NearHome / AwayFromHome / AroundPlace / NotAroundPlace, with `StartPlace` = the place's name; Settings › Places › Start with lists every place and its "except" version) |

The settings window also includes: a folder picker, a "Rescan now" button, and a **Hidden items** list with thumbnails and an Unhide button. Settings are applied on next launch.

## Robustness

- Corrupt/unreadable files: log and skip, never crash. Make the log viewable in settings when an option to reset the log. Show a running count in the interactive mode screen.
- Missing/unplugged folders (e.g. network or USB drive): use the cached index for items that still exist; show a friendly message if nothing is available. Every folder is checked at startup (5 s limit each, all at once); if any is missing, all of them are listed with "(not found)" for `InteractiveTimeoutSeconds` before the photos start, and for as long as nothing can be shown. Missing folders are left out of the picker and checked again every 5 s; one that's back is shown at once and rescanned. Show a message of any missing or unplugged folder when in the interactive mode screen.
- Wrap startup in a global exception handler that logs to `%AppData%\FamilyScreensaver\log.txt` and exits cleanly, because a crashing screensaver is confusing to the user.
- Never modify, move, or delete the user's media files. Hide/favorite are stored only in `marks.json`.

## Commands

```powershell
dotnet build
dotnet test
dotnet run --project src/FamilyScreensaver -- /s     # test full-screen
dotnet run --project src/FamilyScreensaver -- /c     # test settings
$env:FAMILYSCREENSAVER_DATA_DIR = "C:\some\test\dir"  # optional: use separate settings/index/log (absolute path)
powershell -ExecutionPolicy Bypass -File tools\publish.ps1   # tests, then publish → artifacts\FamilyScreensaverSetup.exe (-Install also starts it)
$env:FAMILYSCREENSAVER_HEALTH_SECONDS = "60"  # optional: log memory (after a full GC) every N s, for soak tests
$env:FAMILYSCREENSAVER_DISPLAY_TIMEOUT_SECONDS = "20"  # optional: pretend the display-off timeout is N s (tests the video freeze)
# Testing a .scr with arguments: start it with UseShellExecute=false; the shell's .scr "open" verb always adds /S.
```

## Build order (suggested milestones)

1. Solution skeleton, arg parsing for `/s` `/c` `/p`, blank full-screen window per monitor, exit-on-input logic.
2. Settings store and settings dialog (folders + basics).
3. MediaIndexer with cache and EXIF; MediaPicker with weights; unit tests for both.
4. ImageLoader plus MosaicGridLayout (simplest layout) working end-to-end.
5. CollageWallLayout, then PhotoStackLayout, then Rotate mode.
6. Video tiles (muted, concurrency limit).
7. Interactive mode: pause, selection, hotkeys, help overlay, hide/favorite persistence.
8. Captions and offline reverse geocoding.
9. `/p` preview mode, polish, performance pass with a 20k+ item folder, publish script.

## Working conventions for AI assistants

- This project targets Windows; WPF cannot build on Linux/macOS. If the session isn't on Windows, write code carefully and ask the user to build and run it.
- Keep UI-free logic (indexer, picker, settings, geocoder) testable and covered by xUnit tests.
- Prefer small, reviewable commits per milestone.
- Ask before adding NuGet dependencies beyond those listed above.
