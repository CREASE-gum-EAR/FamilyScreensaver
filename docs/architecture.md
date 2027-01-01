# Architecture

## Where things are

| Folder | Contents |
|---|---|
| `src/FamilyScreensaver.Core` | Decisions: what to show next, how to arrange it, what a key press means. No windows or controls. |
| `src/FamilyScreensaver` | The Windows app: windows, drawing, video playback, calls into Windows. |
| `tests/FamilyScreensaver.Tests` | Automated tests for Core. |
| `tools` | The publish script and developer-only programs. None of this ships. |
| `docs` | Documentation too long for the README. |
| `artifacts`, `bin`, `obj` | Build output. Recreated on demand and never committed. |

## Why Core is separate

The app project depends on Core; Core never depends on the app. Logic that doesn't need a screen can be tested in about a second, with no window opening. When adding a feature, put the decision in Core with a test, and keep the app part thin.

## How a photo reaches the screen

1. `MediaIndexer` scans the folders in the background and caches what it finds.
2. `MediaPicker` chooses the next item. All monitors share one picker, so the same photo is never on two at once.
3. `ImageLoader` decodes it at the size it will be shown.
4. A layout places and animates it. Every display style implements `ILayoutEngine`.

Input takes a separate path: `InputController` passes keys and mouse movement to `InputStateMachine` (in Core), and `InteractiveController` coordinates the resulting command with `TileSelector` (selection and multi-monitor navigation), `FilterController` (O/L/N/G filters), `DisplayPowerController` (keep-awake and resting videos) and `FullScreenViewer`.

## The family calendar

1. `CalendarFeeds` (in Core) fetches each calendar every 30 minutes and keeps its last good copy on disk. `CalendarDownload` is the only code in the program that goes online. Links are secret, so they never go in the log or in messages.
2. `CalendarReader` turns the text into events, using the Ical.Net library for repeating events and time zones.
3. `CalendarPages` works out the weeks, which line each event goes on and what doesn't fit. `CalendarSchedule` decides when the calendar shows.
4. `CalendarController` and `CalendarView` (in the app) handle the keys and draw it over the photos, which pause underneath.

## Installing

There is one program. Windows runs it as `C:\Windows\System32\FamilyScreensaver.scr`; under the name `FamilyScreensaverSetup.exe` it installs itself there. `SetupMode` asks the questions as the user, then starts itself again as administrator for the file changes only. Afterwards, still as the user, it checks for the HEIC and HEVC extensions (`Interop/CodecCheck`, `Core/Setup/CodecPlan`) by decoding a tiny built-in HEIC picture and asking Windows for an HEVC decoder. A second copy, `C:\Program Files\FamilyScreensaver\Uninstall.exe`, backs the entry in Windows' Installed apps list.

## Where user data lives

Settings (including calendar links), saved copies of calendars, the photo index, favorites and hidden items, and the log are in `%AppData%\FamilyScreensaver`. They are never stored in this repository or beside the program.

## Developer tools

- `tools/publish.ps1` builds the setup program.
- `tools/GeoDataBuilder` rebuilds the bundled place names from GeoNames downloads.
- `tools/IndexProbe` inspects the photo index. It reads your real index, and its `scan` command updates it.
