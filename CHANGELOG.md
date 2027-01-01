# Changelog

What changed in each version, newest first. Work that hasn't been released yet goes under *Unreleased*.

## Unreleased

### Added

- Setup checks that this PC can show HEIC photos and play HEVC videos, as many phones make. If not, it offers to open the Microsoft Store page of the Windows extension that's missing.
- Two new display styles, *Splitting Cascade Random* and *Splitting Cascade Time & Place Moments*: three photos fill the screen, then one at a time they split into two, and so on, faster and faster, then it all fades and starts again. The second takes each round from one outing, with a card saying where and when. Settings › Display has the number of splits and the speed-up.
- Settings › Display has a checkbox for each display style, so you can rotate between just the ones you like. D steps through the ticked ones, or through all of them if only one is ticked. New installs start with all six, changing every 5 minutes; if you already have settings, your choice is kept.
- A clock card with the current time and date sits among the photos in every display style. Turn it off in Settings › Display.
- The family calendar shows the current time.

### Changed

- Time & Place Moments fills the screen: the place and date are now on a small card in the shortest row of photos instead of a strip along the bottom, and the rows fit the screen more closely (photos may be cropped a little).
- Photo stacks cover nearly the whole background: the screen fills within seconds, the pile is bigger, and each photo lands where the most background shows.

## 2027-01-01 Code Review Fixes & Cleanup

### Fixed

- Pasting coordinates in Settings › Places when the town name data failed to load no longer crashes Settings.
- The log file now rotates to `log.txt.old` past 5 MB instead of growing without bound, and viewing the log reads only the end of the file.
- Videos that fail immediately when opening are now skipped for the rest of the session, matching playback failures.
- Switching display styles quickly and exiting mid-fade now disposes fading-out layouts immediately.
- Fixed an edge case where silencing audio could leave a background video tile unmuted.

### Changed

- Large library scans now update the live index incrementally instead of rebuilding and re-sorting the full list every few seconds.

## 2026-12-31 Reconnecting Folders

### Fixed

- If a photo folder disconnects while the screensaver is running, such as a server or USB drive, its photos come back by themselves when it does. Before, the ones that failed to load were skipped until the next start.
- The guide, the shortcut panel and the rewind message now match the app: rewind and fast-forward also work in Time & Place Moments, Enter and , . are listed, and the settings tabs have their real names.

## 2026-12-24 Easier-to-See Months

### Changed

- In the family calendar and agenda, odd-numbered months have a slightly lighter shade of your background color, so you can see where the month changes.

## 2026-12-23 Family Calendar & Agenda

### Added

- A family calendar and agenda that come up over the photos every so often, on every screen. Add your calendars in Settings › Calendar with their iCal links (Google, Outlook, iCloud) or .ics files, and choose the weeks or month shown, how often, how long, the agenda's width, text sizes and colors. Calendars higher in the list go first on a day. (#1)
- **K** shows the calendar at any time. Arrow keys, brackets or the wheel scroll it, and clicking an event opens its details. (#1)
- If a photo folder can't be found when the screensaver starts, it lists your folders and marks the missing ones before the photos begin. If none can be found, the list stays up instead of a blank screen. (#3)
- Photos from a missing folder start appearing by themselves once it's back. (#3)

### Changed

- The screensaver now goes online if you add a calendar link, and only to fetch that calendar. Without one it stays fully offline. (#1)
- The font you choose in Settings › Display is used for the whole screensaver, not just captions. (#1)
- A photo or video shown full screen stays up until you close it, instead of timing out. (#2)
- The monitors turn off at the time set in Windows even while a full-screen video is playing; press Q to keep them on. (#2)

### Fixed

- Previews no longer pile up in the background, using memory and processor time, while Windows' Screen Saver Settings stays open.

## 2026-12-19 Installer & Monitor Timer Fix

### Added

- A setup program that installs the screensaver, offers to upgrade an older version, and adds an uninstaller to Windows' Installed apps.

### Changed

- The screensaver closes when the monitors turn off, instead of pausing until they come back.

### Fixed

- The monitors turn off at the time set in Windows, even when videos have been playing.

## 2026-12-18 Monitor Power-Off Fix

### Added

- The whole slideshow pauses while the monitors are off, and carries on when they come back.

### Fixed

- Playing videos no longer stop Windows from turning the monitor off.

## 2026-12-15 Video Fullscreen Un-Mute & Auto-Loop

### Changed

- A video opened full screen starts with its sound on and loops until closed.

## 2026-12-09 Fixed Time & Place Moments Randomness

### Added

- A moment that contains videos always shows at least one.
- Settings › About / Log lists earlier versions.

### Fixed

- Large moments no longer show the same photos in the same layout every time.
- A large moment no longer clears the memory of what was shown recently.

## 2026.12.08 First Release

- First version.
