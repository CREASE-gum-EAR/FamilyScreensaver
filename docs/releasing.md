# Releasing a new version

A release has three linked parts: a **commit** (the exact source), a **tag** (a permanent name for that commit), and a **GitHub Release** (a page for the tag, with the built file to download).

The setup program is never committed. Git keeps every version of every file, so a 70 MB build per release would make the repository huge.

The version is the date, such as `2026-12-31`, and that is also the name of the tag and the release. The words after it are a short description that users see in Settings › About / Log.

## Steps

1. **Update the version** in three places. A test fails if they disagree.
   - `src/FamilyScreensaver.Core/VersionHistory.cs`: add a line at the top, such as `"2026-12-31 Short Description"`.
   - `src/FamilyScreensaver/FamilyScreensaver.csproj`: `Version` (`2026.12.31`) and `InformationalVersion` (the same text as above).
   - `CHANGELOG.md`: rename *Unreleased* to the new version, and start a new empty *Unreleased* section.
2. **Commit** in GitHub Desktop, with a message such as `Release 2026-12-31`.
3. **Build from that commit**, with no uncommitted changes left over:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\publish.ps1
   ```

   This runs the tests and, if they pass, creates `artifacts\FamilyScreensaverSetup.exe`.
4. **Try it:** run that file, let it upgrade your installed copy, and check the version in Settings › About / Log.
5. **Tag the commit:** in GitHub Desktop's History tab, right-click the commit, choose **Create Tag…** and enter `2026-12-31`.
6. **Push.** GitHub Desktop sends the commit and the tag together.
7. **Create the release:** on GitHub, open **Releases** › **Draft a new release**, choose the tag, use the date as the title, paste in that version's changelog section, attach `artifacts\FamilyScreensaverSetup.exe`, and publish.

Never move or reuse a tag after publishing it. If something is wrong, release a new version.
