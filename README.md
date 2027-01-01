# Family Photo Screensaver

A Windows screensaver that turns your own photos and videos into an animated collage. It runs offline, with no accounts and no tracking. The one exception is optional: if you add family calendars by their links, it goes online to fetch those calendars and nothing else. Your photo files are never changed, moved or deleted.

![The collage wall: three rows of photos with their dates and places, and a clock card among them](docs/images/wall.jpg)

## Features

- **Six display styles:** a scrolling collage wall, a shifting mosaic, photo stacks, *Time & Place Moments*, which shows one outing at a time with where and when it happened, and two *Splitting Cascades*, where photos keep splitting into more (from anywhere, or from one outing). They take turns every 5 minutes; choose which ones, and how often, in Settings.
- **Videos play inside the collage**, silently. Open one full screen to watch it with sound.
- **Interactive:** pause, browse, favorite or hide photos without leaving the screensaver.
- **A clock card** among the photos shows the current time and date, or can be turned off.
- **Captions** with the date and the nearest town, worked out offline from each photo's GPS.
- **Subsets:** "On this day", near home, around a saved place, or everything except a place.
- **Family calendar and agenda** that come up between the photos, from your Google, Outlook or iCloud calendar links or .ics files.
- **Multiple monitors**, and libraries of 100,000+ files, including on network drives.

## Screenshots

| Mosaic | Photo stacks |
|---|---|
| [![Mosaic: a grid of landscape and portrait photos, with the clock card](docs/images/mosaic.jpg)](docs/images/mosaic.jpg) | [![Photo stacks: overlapping photos that cover the screen](docs/images/photo-stacks.jpg)](docs/images/photo-stacks.jpg) |

| Time & Place Moments | Splitting Cascade Time & Place Moments |
|---|---|
| [![Time & Place Moments: photos from one afternoon, with a card for the place, date and time](docs/images/moments.jpg)](docs/images/moments.jpg) | [![Splitting Cascade: photos from one outing, in large and small tiles, with a card for the place, date and time](docs/images/cascade-moments.jpg)](docs/images/cascade-moments.jpg) |

| Splitting Cascade Random | Controls, while paused |
|---|---|
| [![Splitting Cascade: photos partway through splitting into smaller ones](docs/images/cascade-random.jpg)](docs/images/cascade-random.jpg) | [![The paused collage with the keyboard shortcuts listed and one photo selected](docs/images/controls.jpg)](docs/images/controls.jpg) |

**Family calendar and agenda**

![Four weeks of color-coded events, with the time and the agenda on the right](docs/images/calendar.jpg)

The calendar events are made up. The photos are public domain or CC0, from [Wikimedia Commons](THIRD-PARTY-NOTICES.md#photos-in-the-screenshots).

## Install

Requires 64-bit Windows 10 or 11. Nothing else needs installing, except that HEIC photos and HEVC (H.265) videos, which many phones make, need two Microsoft Store extensions: **HEIF Image Extension** (free) and **HEVC Video Extensions** (a small price). Setup checks for them and offers to open their Store pages if they're missing.

1. Download `FamilyScreensaverSetup.exe` from this repository's **Releases** page and run it.
2. Click **Yes** to install, then allow the change when Windows asks for administrator permission.
3. In Screen Saver Settings, click **Settings…** and choose your photo folders.

The file isn't code-signed, so Windows may warn you before running it.

**To upgrade,** run the new setup program. It shows the installed and new versions and asks before replacing anything. Your settings are kept.

**To uninstall,** use Windows Settings › Apps › Installed apps.

## Use

Moving the mouse or pressing a key pauses the collage and shows the controls. Press **?** for the full guide. Press **Esc twice** to exit. The screensaver also closes by itself when the monitors turn off.

### Add your family calendar

1. Find the calendar's iCal link. In Google Calendar it's in the calendar's settings, as *Secret address in iCal format*. In Outlook.com, publish the calendar and copy its ICS link. In iCloud, share it as a public calendar and copy the link.
2. In the screensaver's Settings › Calendar, click **Add calendar**, paste the link and click **Test**.

Treat the link like a password: anyone who has it can read the calendar. It's saved only on your PC, along with a copy of the calendar for when the internet is down. New events can take a few hours to appear, because calendar services update these links slowly.

## Build from source

Requires Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download) or newer.

```powershell
dotnet build
dotnet test
dotnet run --project src/FamilyScreensaver -- /s   # run the screensaver
dotnet run --project src/FamilyScreensaver -- /c   # open its settings
```

To make the setup program, `artifacts\FamilyScreensaverSetup.exe`:

```powershell
powershell -ExecutionPolicy Bypass -File tools\publish.ps1
```

## Documentation

| Where | What |
|---|---|
| [CHANGELOG.md](CHANGELOG.md) | What changed in each version |
| [docs/architecture.md](docs/architecture.md) | How the code is organized, and why |
| [docs/releasing.md](docs/releasing.md) | How to publish a new version |
| [AGENTS.md](AGENTS.md) | Detailed behavior and instructions for AI coding assistants |

## License

Copyright (C) 2026 CREASE-gum-EAR. Licensed under the [GNU General Public License v3.0](LICENSE).

Bundled third-party software and data are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
