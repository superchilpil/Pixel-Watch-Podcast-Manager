# Pixel Watch Podcast Manager

A Windows desktop application for monitoring YouTube playlists, downloading audio episodes to a local MP3 library, and transferring missing files to a Pixel Watch over ADB.

## Current development build

The current development build includes:
- YouTube playlist registration and enable/disable controls.
- Manual playlist checks using yt-dlp.
- Persistent episode discovery and download status in SQLite.
- Duplicate detection by YouTube video ID, including videos found in more than one tracked playlist.
- Audio extraction to MP3 at the selected bitrate (default 320 kbps).
- Separate output folders for each playlist.
- Automatic playlist checks while the application is running (default 24 hours; configurable from 1 to 168 hours).
- Manual download of all discovered episodes or selected episodes.
- ADB transfer of missing MP3 files to the watch, with remote file-size verification.
- Existing PC-first deletion queue.

Automatic checks currently run while the desktop application is open. A future background/tray milestone will allow checks to continue while the window is minimized to the system tray. The application does not yet run scheduled checks after it has been fully exited or Windows has restarted.

## Required tools

1. **yt-dlp + YouTube PO-token providers** — playlist discovery and audio downloading.
   - First-run setup installs an isolated Python runtime, yt-dlp, `bgutil-ytdlp-pot-provider`, and `yt-dlp-getpot-wpc` under `%LOCALAPPDATA%\PixelWatchPodcastManager\Tools`.
   - A local Node.js runtime builds bgutil's token-generation script. It runs on demand; the app does not expose a token server on the network.
   - The browser provider starts its own Chrome/Chromium session when needed. It does not read, copy, or decrypt the user's normal Chrome cookie database.
   - Chrome or Chromium must be installed. PO tokens do not guarantee bypassing every 403, account-cookie, or IP-based restriction.

2. **FFmpeg** — audio conversion to MP3.
   - Download a Windows build from [gyan.dev FFmpeg builds](https://www.gyan.dev/ffmpeg/builds/).
   - Extract it and point the app to either `ffmpeg.exe` or its `bin` folder in Settings.
   - If FFmpeg is already available through your system PATH, the FFmpeg path field can be left blank.

3. **Android Platform Tools (ADB)** — watch discovery and file transfer.
   - Download from [Google Platform Tools](https://developer.android.com/tools/releases/platform-tools).
   - Set the ADB executable path in Settings.
   - Enable Wireless debugging on the watch and connect it to the same network as the PC.

## First-time setup

1. Open **Settings**.
2. Confirm the local library folder.
3. Set the ADB executable path.
4. Set the yt-dlp executable path.
5. Set the FFmpeg executable or bin-folder path.
6. Confirm the watch destination, normally `/sdcard/Music/Podcasts/`.
7. Save settings.
8. Open **Playlists**, add a YouTube playlist URL, and select **Check for New Videos**.
9. Select **Download New Episodes**. The app creates a folder named after each playlist under the library folder.
10. Open **Watch & Sync**, discover/connect the watch, then choose **Push Missing Library Files**.

## Download behavior

- The app stores discovered videos by their YouTube video ID. The same video will not be inserted twice if it appears in multiple playlists.
- Downloaded files use the video ID in their filename to make matching and duplicate detection reliable.
- The selected MP3 bitrate is passed to FFmpeg.
- A failed download remains recorded as failed and can be retried using **Download New Episodes** or **Download Selected**.
- Playlist checks can target the selected playlist; with no playlist selected, the manual button checks all enabled playlists.
- The automatic timer always checks all enabled playlists, regardless of the current selection.

## Watch transfer behavior

- **Push Missing Library Files** compares the local MP3 library with the files reported by ADB under the configured watch destination.
- Existing watch files are skipped.
- New files are pushed while preserving their playlist subfolder structure.
- Each transfer is verified by comparing local and remote file sizes.
- This action only pushes missing files. It does not automatically delete extra files from the watch. PC-originated deletions remain controlled by the existing pending-deletion workflow.

## Build and tests

The repository targets .NET 9.0. On Windows with the .NET 9 SDK:

```powershell
dotnet restore PixelWatchPodcastManager.sln
dotnet build PixelWatchPodcastManager.sln --configuration Release
dotnet test tests/PixelWatchPodcastManager.Core.Tests/PixelWatchPodcastManager.Core.Tests.csproj --configuration Release
```

GitHub Actions runs the build, tests, and standalone Windows x64 publish workflow on pushes to `main`. Download the ZIP from the workflow run's Artifacts section.
