# Family Photo Screensaver

A Windows screensaver (`.scr`) that displays family photos and videos from local folders as an animated collage, built with C# / .NET 8 / WPF.

## Goals

- Smooth, GPU-accelerated display of large personal libraries (tens of thousands of files) with no stuttering.
- Videos are played as if they are an image, starting at a random point in the video
- Multiple display styles sharing one content pipeline: **scrolling collage wall**, **shifting mosaic grid**, **photo stacks**, etc.
- Videos play muted inline; an interactive mode allows unmute, full-screen, pause, hide and favorite without exiting.
- Offline, no telemetry. The only network calls are to the family calendar links the user added (`Core/Calendars/CalendarDownload`); with none, there are none. Those links are secret: never log them or show them outside Settings.
- Interactive mode allows ability to rewind, pause, fast forward scrolling and select an image to make full screen, etc.
- The only ways for the user to exit are Esc twice, or C to go to Settings (it also closes itself when the monitors turn off or Windows shuts down)

## Tech stack

- .NET 8, WPF, C# (nullable enabled, `LangVersion` latest).
- Video: WPF `MediaElement` (Windows Media Foundation). If codec/perf issues appear (HEVC, many concurrent videos), evaluate LibVLCSharp.WPF as a fallback — ask before switching.
- EXIF/metadata: `MetadataExtractor` NuGet package.
- Calendars: `Ical.Net` NuGet package (brings `NodaTime`).
- Offline reverse geocoding: bundled GeoNames `cities5000` data (towns of 5,000+ people, rebuilt with `tools/GeoDataBuilder`) with a grid-bucket nearest-neighbor lookup, up to 40 km away. No web APIs.
- Settings and index cache: JSON via `System.Text.Json`.
- Tests: xUnit for non-UI logic.

## Solution layout

See `docs/architecture.md` for the folders and how they fit together. In short: UI-free logic goes in `src/FamilyScreensaver.Core` with tests in `tests/FamilyScreensaver.Tests`; everything that touches WPF or Windows goes in `src/FamilyScreensaver`; developer-only programs go in `tools`.

## Documentation and releases

- `README.md` is for people using or building the app, `CHANGELOG.md` lists changes per version, and longer documents go in `docs/`.
- Add user-visible changes to *Unreleased* in `CHANGELOG.md` as they are made.
- Releases follow `docs/releasing.md`. Never commit build output (`bin`, `obj`, `artifacts`, `.scr`).
- Never commit personal details: real server paths, photo names, home locations, family names or calendar links. Use made-up examples in tests and docs. The repository is public.
- README screenshots use only public-domain or CC0 photos (credited in `THIRD-PARTY-NOTICES.md`) and made-up events, and no real file paths.
- When a key or setting changes, update the shortcut panel (`Windows/SaverWindow.xaml`), the guide (`Windows/GuideOverlay.xaml`), the README and this file with it.
- `CLAUDE.md` only points here; edit this file.

## Screensaver contract (must follow exactly)

Windows calls the `.scr` with these args (case-insensitive; may appear as `/c:1234`, `/p 1234`, etc.):

| Arg | Behavior |
|---|---|
| `/s` | Run full-screen on all monitors. |
| `/c` or `/c:<hwnd>` | Show settings dialog (owned by hwnd if given). |
| `/p <hwnd>` | Render a small live preview as a child of `hwnd` (use `HwndSource` with `WS_CHILD`; exit when the parent is destroyed, when our own child window is closed (the dialog reuses the parent and closes only the child), or when a newer preview starts in the same parent; `Core/PreviewLifetime`). |
| *(none)* | Treat as `/c`, unless the program is an `.exe` with "Setup" in its name: then run setup. |
| `/install-files`, `/uninstall`, `/uninstall-files` | Ours, not Windows': used by setup and the Installed apps entry (`Modes/SetupMode.cs`). |

- Only one `/s` instance at a time (named mutex).
- Hide the cursor in `/s` mode; show it in interactive mode.
- Don't set `ES_DISPLAY_REQUIRED` except for Q (keep the screen on), and do not block sleep longer than the system would. WPF's `MediaElement` holds display- and system-required while any video plays, so once Windows' idle clock (`GetLastInputInfo`) passes the power plan's display-off time (or sleep time, if shorter; `Core/Input/DisplayRest`), `VideoTileController.Rest` freezes every clip; input resumes them. Windows seems to restart its display countdown when the videos let go, so at the next check the app turns the monitors off itself (`SC_MONITORPOWER` posted to one of its own windows; never broadcast it, that makes the monitors flicker), unless another program is asking to keep the display on or the plan's display-off time is "never". This includes a full-screen video. Q (keep the screen on) never rests. When Windows reports the monitors off, whoever turned them off (`GUID_CONSOLE_DISPLAY_STATE` via `RegisterPowerSettingNotification`), the screensaver closes. Otherwise only Esc twice, C and Windows shutting down close it.
- Build output: `FamilyScreensaver.exe` → post-build copy to `FamilyScreensaver.scr`. The release is one self-contained file (`win-x64`), `FamilyScreensaverSetup.exe`: the same program, acting as setup when its name contains "Setup" (`Modes/SetupMode.cs`, `Core/Setup`). It installs to `System32\FamilyScreensaver.scr`, asking first if a version is already there. Only the file changes run as administrator; choosing the screensaver is per user. After installing, it checks (as the user, offline) that HEIC photos and HEVC videos can be decoded and offers the Microsoft Store page of whatever is missing (`Interop/CodecCheck`, `Core/Setup/CodecPlan`); it never installs them itself, and says nothing when all is well. A second copy, `Program Files\FamilyScreensaver\Uninstall.exe`, serves the Installed apps entry; uninstalling finishes at the next restart and leaves the user's settings.
- All file paths must be absolute; the working directory when Windows launches a `.scr` is unpredictable.

## Input behavior

**Normal mode**
- Any key, mouse click, or mouse movement beyond a threshold (~10 px from the initial position, ignore the first move event) → but then bring up the interactive mode.
- **Space** → enter interactive mode (do not exit). Show a faint "Space for controls" hint in a corner for the first few seconds.
- must press escape twice, within 3 seconds, to exit the screen saver (show this as a hint on the screen when the mouse is moved or any key is pressed)
- The mouse is ignored for the first 1.5 seconds. An arrow key pressed first also selects a tile.

**Interactive mode** (all scrolling/animation paused, cursor visible, help overlay showing all the keyboard shortcuts for controls)

| Key | Action |
|---|---|
| Space | Resume / leave interactive mode |
| Arrow keys / mouse | Select a tile (highlight it) |
| M | Unmute selected video (only one video ever has audio); it plays with sound to its end, then carries on muted |
| F | Toggle selected item full-screen (a full-screen video starts with sound on — every other video goes quiet — and loops until closed). While full screen, ← → step through the item's own folder in date-taken order (ignoring On this day / location filters; hidden items skipped; the info bar shows "N of M"), ↑ ↓ step through the tiles on screen. A full-screen video shows a control bar (play/pause, time, scrub bar, length, sound); clicks on it go to the bar, not to tile selection |
| P | Play / pause the full-screen video |
| S | Favorite selected item |
| O | Switch to only "On this day" items |
| L | Cycle location views: Everything → Near home → Around each saved place (combines with O; keeps N's flip) |
| N | Flip the current place: Near home ↔ Away from home, Around X ↔ Not around X, a G cluster ↔ everything but it; with no place on, Away from home |
| G | The cluster around the selected item: within 15 miles, the unbroken run in time with no gap over 1 hour between photos; G again returns to everything |
| D | Next display style of those ticked in Settings, or of all six if only one is (Wall → Mosaic → Photo stacks → Time & Place Moments → Splitting Cascade Random → Splitting Cascade Time & Place Moments) on every screen, or just the screen under the mouse with "Each screen on its own"; lasts until exit, restarts the rotation countdown, saved setting unchanged |
| H | Hide selected item (fade it out, persist) |
| ? or F1 | Open the guide (features, usage, installing; `Windows/GuideOverlay.xaml`) on the screen in use; while open, ↑ ↓ PgUp PgDn Home End / wheel scroll it, Esc ? F1 Space close it, and interactive mode doesn't time out. The shortcut panel is shown throughout interactive mode, except while something is full screen or the guide or calendar is up |
| C | Exit to Settings: starts this program with `/c` (UseShellExecute=false), then closes the screensaver |
| [ ] (or , .) / mouse wheel | Rewind / fast-forward (Wall), or earlier / later moments (Time & Place Moments); the other styles say it doesn't apply; with a video full screen, [ ] jump back / ahead 10 s |
| Enter / double-click | Same as F |
| K | Family calendar on every screen, or back to the photos (also works on the first press in normal mode). While it shows: ↑ ↓ [ ] wheel scroll the selected pane, ← → or the mouse select calendar or agenda, click / Enter / F opens an event's box, where arrows and brackets step through events in time and Esc closes it (not counted towards exiting). Photo keys do nothing |
| Q | Override windows screen of timer and keep screensaver active for a selectable amount of time: each press steps through 2 h, 4 h, 8 h, off, 30 min, 1 h |
| Esc | Exit screensaver (Esc twice). While an item is full screen, Esc just closes full screen (like F) and doesn't count towards the two presses |

- Auto-return to normal mode after N seconds of no input (setting, default 5 s, range 3–30 s). Not while something is full screen, a video has sound, or the guide or a calendar event is open; Windows' monitor-off time still applies then.
- In interactive mode, mouse movement does not exit.

## Content pipeline

1. **MediaIndexer** scans configured folders recursively on a background thread. Allow multiple folder paths to be added. Allow folder paths to be removed. Supported: `.jpg .jpeg .png .heic .webp .bmp .gif .tif .tiff` and `.mp4 .mov .m4v .wmv .avi .3gp`. Cache results in `%AppData%\FamilyScreensaver\index.json` keyed by path + size + last-write-time; rescan incrementally on start. Display can begin from the cache immediately. Skipped: hidden and system files, online-only cloud files (opening one would download it), and macOS `._` files.
2. **Metadata**: EXIF DateTimeOriginal (fallback: the earlier of the file's created and modified times, `TakenFromMetadata` = false), GPS lat/lon, orientation. Videos use container creation date where available, and their track rotation as an EXIF-style orientation (MetadataExtractor reports the angle counter-clockwise: the usual phone portrait matrix comes out as 270 → orientation 6). When extraction changes, bump `MetadataReader.Version`; if cached items can be fixed without reading the files, do it in `Upgrade` (a full re-read of a 130k-item network library is slow).
3. **MediaPicker** (single shared instance across all monitors) chooses the next item by weight:
   - Hidden → never shown.
   - Favorite → weight × `FavoriteBoost` (default 3).
   - "On this day": items whose month/day are within ±`OnThisDayWindowDays` (default 3) of today in a prior year → weight × `OnThisDayBoost` (default 4; 1 = off). Only dates from the file's own metadata count, because file dates usually show when it was copied.
   - Make "On this day" a mode change shortcut in the **Interactive mode**
   - Location views: "Near home" / "Away from home" (a circle: `Home` + radius), "Around <saved place>", and "around here" (G). Items without GPS are left out of every location view.
   - Recently shown (last ~200 items, at most half of what's eligible) → excluded, so no repeats. Use a Low-Discrepancy Sequence algorithm for selecting pictures to reduce clumping of related items. Use a similar methos for choosing the start point in a video clip.
   - Never hand the same item to two monitors at once.
4. **ImageLoader** decodes ahead (4–12 items, fixed per layout; Moments loads a whole moment) using `BitmapImage` with `DecodePixelWidth/Height` set to the tile's on-screen size, applies EXIF rotation, and `Freeze()`s the bitmaps. Never decode full-resolution phone images on the UI thread.
5. **VideoTileController**: videos play muted for the whole time their tile is on screen, starting at a random (low-discrepancy) offset that leaves at least 10 s, and looping to the start at the end. `MaxConcurrentVideos` optionally caps how many play at once (default: no limit); over the cap, tiles show a poster frame until another video leaves the screen. Mosaic changes video tiles on the same schedule as photos. Release `MediaElement`s promptly to avoid leaks. A video that can't be played shows its poster frame (a Windows thumbnail) and isn't picked again until the next start.

## Layout engines

All implement `ILayoutEngine`: Initialize(canvas, size, `LayoutServices`), Start, Pause, Resume, Stop, GetSelectableTiles, RemoveItem (hidden items), Scrub (rewind / fast-forward; false if it doesn't apply), HasContent and Dispose. Use `CompositionTarget.Rendering` or storyboard animations; keep per-frame allocations at zero.

- **CollageWallLayout**: `Rows` rows (any resolution) of mixed-size tiles (respect aspect ratio, justified-gallery style) scrolling slowly in one direction; new tiles stream in at the edge, offscreen tiles are recycled.
- **MosaicGridLayout**: `Rows` rows of equal-width columns: 3:2 landscape cells, and every other column has a portrait cell two rows tall (sometimes two with 5+ rows). Each cell prefers a photo of its own shape (waits ~1 s for one, then crops whatever is ready); every few seconds a tile, drawn at random from the three shown longest, flips/crossfades to a new item.
- **PhotoStackLayout** ("Photo stacks"): borderless photos at their own aspect ratio, about one row tall (`Rows`), captioned like the other styles, drop (more often at higher `ScrollSpeed`) onto a dark backdrop with slight random rotation and a shadow. Each lands where the most backdrop shows (`StackPlacement.Choose`), every half second until the screen is covered; once the pile is about 2.5 screens' worth of photos, each drop first takes off the older one that uncovers the least (`ChooseRemoval`).
- **MomentsLayout** ("Time & Place Moments"): the picker's next item seeds a moment — `MediaPicker.MomentAround` gathers the eligible items around it by the G rule (15 miles, no gap over 1 h; a seed without GPS uses its own folder) via `Core/Layouts/Moments`. Up to `Moments.MaxTiles(Rows)` of them (one drawn at random from each equal stretch of the moment, seed kept, and at least one video if the moment has any) are arranged as justified rows filling the screen (`Moments.ArrangeWithCards`: photos are cropped by at most 20%, only to close gaps, and the shortest row is at least 40% of the tallest). Text cards sit in the rows like photos (`Layouts/TextCards`), both narrow portraits: the place card (place, weekday, short date, time range) at the left of the shortest row, the clock card (if on) after the last photo, at the bottom right; after `MomentSeconds` (5–120, default 20) it crossfades to the next moment. Seeds whose moment has fewer than 3 items are passed over (up to 8 tries). [ ] step back / forward through the last 30 moments.
- **CascadeLayout** ("Splitting Cascade Random" and "Splitting Cascade Time & Place Moments", one class): starts with a portrait and two landscapes, then one photo at a time fades into two new ones in its place, and so on (`Core/Layouts/CascadeRound`): always across the longer side, so landscape and portrait alternate; the largest tiles first, in random order; `CascadeLevels` halvings. Waits start at `MosaicFlipSeconds` and get `CascadeSpeedUpPercent` shorter with each level (not each split), never under 0.25 s. Past 6 halvings videos show as stills. The finished screen holds 6 s, then fades to the next round. Portrait tiles get portrait photos and landscape tiles landscape ones: Random keeps picking until one fits (up to 20) and saves the rest (up to 60) for later tiles; a moment uses what it has. Photos are loaded eight splits ahead. Random takes them from the picker; the other takes each round from one moment (`Moments.Pick`, shared with MomentsLayout), with the same place card instead of captions: beside a photo in a landscape tile from the start, and when that tile splits, into a portrait and two landscapes, one of them keeps the card, and when the moment is too small for two new photos per split, the splitting photo stays in one half.
- **Clock card** (`ShowClock`, `Layouts/TextCards`): the time, weekday and short date ("Dec 31") one above the other on a narrow portrait card among the photos, in every style; it can't be selected, and keeps time while paused. Wall: scrolls past; the next one starts to scroll in only once the last has scrolled off (`CollageWallModel.PlaceCard`). Mosaic: shares one landscape cell (one row, never a two-row portrait cell) with a narrower photo, and moves to another when its turn to change comes. Photo stacks: 60% as tall as a photo, always on top of the pile, dealt to a new spot every few photos. Moments: last in the rows. Cascade: beside a photo in one tile of the last landscape level still tall enough to read (15% of the screen), which then doesn't split. Text on cards breaks only between its parts (never inside a date or a time); otherwise it shrinks.
- Open to other layouts and display styles.
- Setting `DisplayStyles` = one or more of Wall | Mosaic | Polaroid (= Photo stacks; the old name is kept so existing settings files still load) | Moments (= Time & Place Moments) | CascadeRandom | CascadeMoments, ticked in Settings. With more than one, they rotate in that order every `RotateMinutes` (1–240, default 5; 0 = never: each screen keeps the style it starts with). Files from before the list had one `DisplayStyle`, with `Rotate` for all of them; `AppSettings.Upgrade` converts it.

## Family calendar

- Comes up on every monitor every `EveryMinutes` for `ShowSeconds`, pausing the layouts and videos underneath (`CalendarSchedule`; both clocks stop while someone uses the controls). Never automatically without a calendar that has loaded. It doesn't stop the rotation timer, because stopping restarts its countdown.
- Each calendar is an iCal link (`webcal://` = `https://`) or an `.ics` path. Refreshed every 30 min (2 min after a failure); the last good copy is kept in `%AppData%\FamilyScreensaver\calendars`, named by a hash of the link, and deleted with the calendar. Events cover 12 months back to 24 ahead.
- The order of the list in Settings (▲ Up / ▼ Down) decides which calendar's all-day and multi-day bars come first; events with a time stay in time order, and the list settles ties.
- Calendar pane: no date range at the top. Event titles wrap to a second line, breaking at any character, but go back to one line when wrapping would hide an event behind "+N more". Day numbers sit at the bottom right over the events, with the month's name on the first day shown and where two months meet ("December 31 | January 1").
- The current time is at the top of the agenda, or at the right of the strip under the calendar when the agenda is off (always shown; `ShowClock` is only the card among the photos).
- Agenda: Today and Tomorrow are bars on a line of their own. Events with a time leave it when they end, all-day events at midnight; scrolling up shows them. The color key is at its bottom, or in a strip under the calendar when the agenda is off.
- The screen edges are 10 px and the gap between calendar and agenda 20 px, on a 1080-line screen.
- On an upright screen the agenda goes above (Left) or below (Right) the calendar.

## Captions

- Show the full date taken (e.g. "June 14, 2014"; Arial unless another font is chosen) and place (e.g. "Asheville, NC") when available. Toggle via setting; font size scales with tile size; hide on tiles too small to read and in the `/p` preview (which also has no clock card, and shows photos only, from the cached index, without scanning).
- Reverse geocoding is offline only, and the dataset is loaded on a background thread at startup, so the first captions may lack a place.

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
| `DisplayStyles` (list; if empty, Wall) | all six |
| `RotateMinutes` (0–240, 0 = never) | 5 |
| `ScrollSpeed` (1–10) | 3 |
| `MosaicFlipSeconds` (1–60; also a cascade's first wait) | 4 |
| `MomentSeconds` (5–120) | 20 |
| `CascadeLevels` (2–10; ends with 2^n photos: 4 to 1,024) | 5 |
| `CascadeSpeedUpPercent` (0–50 per level, 0 = a steady pace) | 15 |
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
| `ShowClock` (the clock card, in every style) | true |
| `OnThisDayBoost` (1–20, 1 = off) | 4 |
| `OnThisDayWindowDays` (0–31) | 3 |
| `FavoriteBoost` (1–20) | 3 |
| `InteractiveTimeoutSeconds` (3–30) | 5 |
| `MultiMonitorMode` | SameStyle |
| `Home` (lat, lon, `RadiusKm` 1–500; Settings shows miles) | not set (25-mile radius once set; other places 20 miles) |
| `Places` (name, lat, lon, radius km) | empty |
| `StartLocation` | Everything (or NearHome / AwayFromHome / AroundPlace / NotAroundPlace, with `StartPlace` = the place's name; Settings › Places › Start with lists every place and its "except" version) |

The settings window's tabs are Photos, Display, Videos, Selection, Places, Calendar, Hidden and About / Log. It also includes: a folder picker, a "Rescan now" button, and a **Hidden items** list with thumbnails and an Unhide button. Settings are applied on next launch.

## Robustness

- Corrupt/unreadable files: log and skip, never crash. Make the log viewable in settings with an option to reset the log. Show a running count in the interactive mode screen.
- Missing/unplugged folders (e.g. network or USB drive): use the cached index for items that still exist; show a friendly message if nothing is available. Every folder is checked at startup (5 s limit each, all at once); if any is missing, all of them are listed with "(not found)" for `InteractiveTimeoutSeconds` before the photos start, and for as long as nothing can be shown. Folders are checked every 5 s for as long as it runs, and within a second of a file failing to open (`Core/Media/FolderWatch`). One that misses two checks in a row is left out of the picker; one that's back is shown at once, including items that failed meanwhile, and rescanned. If everything on screen runs out, the list of folders comes back. Show a message of any missing or unplugged folder when in the interactive mode screen.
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

## Known gaps and ideas

Not built yet. Ask before starting one.

- More than one way to choose or order photos (today there's one: weights plus a low-discrepancy sequence).

## Working conventions for AI assistants

- This project targets Windows; WPF cannot build on Linux/macOS. If the session isn't on Windows, write code carefully and ask the user to build and run it.
- Keep UI-free logic (indexer, picker, settings, geocoder) testable and covered by xUnit tests.
- Prefer small, reviewable commits. Work on a branch and merge it with a pull request, never straight on `main` (except the version commit in `docs/releasing.md`).
- Commit, push, merge, tag or release only when the user asks. The user chooses each version (its date) and its description. Never reuse or move a published version or tag.
- Test with separate data (`FAMILYSCREENSAVER_DATA_DIR`), never the user's own settings.
- Ask before adding NuGet dependencies beyond those listed above.
