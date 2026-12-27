# Pixel Watch Podcast Manager

Pixel Watch Podcast Manager is a Windows desktop application that keeps YouTube podcast playlists downloaded as an organized local MP3 library and syncs that library to a Wear OS watch over Android Debug Bridge (ADB).

The PC library is the source of truth. The app tracks playlist episodes, manages local downloads, compares the library with files on the watch, and lets you apply watch-side deletions deliberately.

> **Copyright and responsible use**  
> Pixel Watch Podcast Manager is a media-management tool and does not condone, encourage, or authorize piracy, copyright infringement, or unauthorized downloading or distribution of copyrighted material. Users are responsible for ensuring they have the necessary rights or permission to download, convert, store, and transfer any content they use with this application. Please respect content creators, copyright law, and applicable platform terms.

## Features

### YouTube playlist management
- Add and manage multiple YouTube playlists independently.
- Enable or disable playlists without removing them.
- Check one selected playlist or check all enabled playlists.
- Automatically check enabled playlists on a configurable interval while the app is running (default: every 24 hours; configurable from 1 to 168 hours).
- Optionally enable **Automatic Watch Updates** from the dashboard. This is off by default; when enabled, the app checks the wireless ADB connection hourly and, when the watch is detected as connected, checks enabled playlists, downloads new episodes, and pushes missing library files to the watch.
- Show a Windows notification when an automatic watch update finishes or fails, and display the last automatic update time and result on the dashboard.
- Discover episode titles, channel names, publication dates, and video IDs.
- Store playlist and episode state in a local SQLite database.
- Avoid duplicate episode records using YouTube video IDs, including videos that appear in more than one tracked playlist.

### Audio downloads and local library
- Download audio from discovered videos and extract it to MP3.
- Choose 128, 192, 256, or 320 kbps output (default: 320 kbps).
- Keep downloads in separate folders for each playlist.
- Include the YouTube video ID in each output filename for reliable matching.
- Download all discovered episodes or only selected episodes.
- Retain failed episode records and error details so downloads can be retried.
- Browse and manage the local MP3 library from the app.

### Wear OS / Pixel Watch connection
- Pair a watch using Android's Wireless debugging pairing screen.
- Discover pairing and debugging endpoints through ADB mDNS where available, with manual IP:port entry as a fallback.
- Connect to an already paired watch and refresh its file listing.
- Configure the destination folder on the watch (default: `/sdcard/Music/Podcasts/`).
- Push only MP3 files missing from the watch.
- Preserve playlist subfolders when transferring files.
- Verify each transfer by comparing the local and remote file sizes.
- Handle spaces and Unicode characters in remote paths during watch file operations.

### PC-first deletion management
- The PC library is the source of truth: deleting a local library file queues the corresponding watch copy for deletion.
- Deletion requests are stored locally and remain pending if the watch is disconnected.
- Review pending deletions before applying them to the watch.
- Apply pending deletions when the watch is connected.
- Directly select and delete files from the watch when needed.
- Pushing missing library files does not remove extra files from the watch; watch deletions are handled separately through the deletion workflow.

### Dashboard and settings
- View playlist, local library, discovered episode, and pending deletion counts.
- Configure the local library folder, ADB path, watch destination, MP3 bitrate, and automatic playlist-check interval.
- Toggle automatic watch updates directly from the dashboard; the preference and last-run result are saved between launches.
- Save application settings locally between launches.

## How it works

1. **Add playlists.** Add the YouTube playlist URLs you want to monitor and enable the ones you want checked.
2. **Check for new episodes.** The app runs yt-dlp to read each playlist and records newly discovered videos in its SQLite database. Video IDs prevent duplicate records.
3. **Download audio.** Choose all discovered episodes or select individual episodes. yt-dlp extracts the audio and FFmpeg converts it to MP3 in that playlist's library folder.
4. **Pair or connect the watch.** Enable Developer options and Wireless debugging on the watch. Use **Pair New Watch** in the Watch & Sync page and enter the pairing code shown by the watch. Pairing and debugging use separate ports; the app discovers or asks for the debugging endpoint after pairing.
5. **Sync missing files.** Choose **Push Missing Library Files**. The app compares the local MP3 paths with the watch listing, skips files already present, and transfers missing files while preserving folder structure.
6. **Apply deletions when ready.** When a local library file is deleted, its matching watch path is queued. Connect the watch and use **Apply Pending Deletions** to remove queued copies. This is separate from the upload operation.

Automatic playlist checks and automatic watch updates run only while the desktop application is running (including while it is minimized to the notification area). They do not run after the app has been fully exited or Windows has restarted. Automatic Watch Updates are opt-in and disabled by default. When enabled, the app polls ADB hourly; a detected connection triggers a playlist check, downloads newly discovered episodes, and pushes missing local MP3s. Existing watch files are left untouched, and the app never automatically deletes files from the watch.

## First-time setup

### 1. Install and launch

Download either the standalone ZIP or the Windows installer from the latest GitHub Release.

- **Installer:** Run `PixelWatchPodcastManager-Setup.exe` and follow the setup wizard. A desktop shortcut is optional.
- **Standalone:** Extract `PixelWatchPodcastManager-win-x64.zip` to a folder and run `PixelWatchPodcastManager.exe`.

The application is published as a self-contained Windows x64 app, so a separate .NET runtime installation is not required.

### 2. Automatic tool setup

On first launch, the app checks for the tools it needs. If required tools are missing, it can download and install them into:

```text
%LOCALAPPDATA%\PixelWatchPodcastManager\Tools
```

The managed tools include:
- Android Platform Tools (ADB) for watch discovery, pairing, and file transfer.
- An isolated Python runtime with yt-dlp.
- The YouTube PO-token provider packages `bgutil-ytdlp-pot-provider` and `yt-dlp-getpot-wpc`.
- A local Node.js runtime used by the bgutil token generator.
- FFmpeg for audio conversion.

The app uses its own managed Python and Node runtimes rather than requiring the user to configure a system-wide Python installation. The browser-based PO-token provider may start a separate Chrome/Chromium session when needed; it does not read, copy, or decrypt the user's normal Chrome cookie database. PO-token support does not guarantee access to every video or bypass every YouTube restriction.

### 3. Configure the watch

1. On the watch, enable **Developer options** and **Wireless debugging**.
2. Keep the watch and PC on the same network.
3. In the app, open **Watch & Sync** and select **Pair New Watch**.
4. On the watch, open **Pair new device** and enter the pairing code when prompted by the app.
5. After pairing, the app discovers the separate wireless debugging endpoint and connects. If automatic discovery is unavailable, enter the IP address and port displayed by the watch.
6. Confirm the watch destination folder in Settings. The default is `/sdcard/Music/Podcasts/`.

You can also use **Discover / Refresh ADB** to refresh the connection and device information.

## Required tools and manual configuration

Automatic setup is recommended. If you prefer to manage tools yourself, the app supports configuring their paths in Settings.

- **ADB:** [Android SDK Platform Tools](https://developer.android.com/tools/releases/platform-tools)
- **FFmpeg:** [gyan.dev FFmpeg builds](https://www.gyan.dev/ffmpeg/builds/)
- **yt-dlp:** The app's managed Python environment is the expected configuration for the bundled PO-token providers.

## Build from source

Requirements:
- Windows
- .NET 9 SDK
- Internet access for restoring NuGet packages

Run from the repository root:

```powershell
dotnet restore PixelWatchPodcastManager.sln
dotnet build PixelWatchPodcastManager.sln --configuration Release
dotnet test tests/PixelWatchPodcastManager.Core.Tests/PixelWatchPodcastManager.Core.Tests.csproj --configuration Release
```

## Releases

The **Publish Windows Release** GitHub Actions workflow builds and publishes both distribution formats:

- `PixelWatchPodcastManager-win-x64.zip` — portable, self-contained Windows x64 build.
- `PixelWatchPodcastManager-Setup.exe` — Windows installer built with Inno Setup.

To publish a release, run **Actions → Publish Windows Release → Run workflow**. The workflow runs the tests, builds both packages, uploads the workflow artifacts, and creates a published GitHub Release with both downloads attached.

Release versions start at `1.0.0` and increment the patch number by one for each subsequent manual release run:

| Release | Version |
| --- | --- |
| First | `1.0.0` |
| Second | `1.0.1` |
| Third | `1.0.2` |

The workflow also supports a release triggered by pushing a `v*` tag.

## Data locations

Application data and settings are stored under:

```text
%LOCALAPPDATA%\PixelWatchPodcastManager
```

This includes the SQLite podcast database, settings file, and managed tools. Your downloaded MP3 library is stored in the library folder configured in Settings (by default, under your Windows Music folder).

## Current limitations

- Automatic playlist checks and automatic watch updates require the app to remain running. They do not run as a Windows scheduled task after the app exits.
- Automatic Watch Updates are disabled by default and require enabling the dashboard toggle. The connection is checked hourly, so a reconnection may take up to about an hour to be detected. Windows notifications report the completion or failure of the automatic attempt.
- YouTube availability, rate limits, and access restrictions can still prevent individual videos from being discovered or downloaded.
- Wireless debugging requires the watch to have Wireless debugging enabled and be reachable from the PC. Some networks may block device discovery; manual IP:port entry is provided as a fallback.
- **Push Missing Library Files** only uploads missing files. It does not automatically remove files that are no longer in the PC library; use the pending-deletion workflow for that.

## License

See the repository's license file if one is included.
