# Pixel Watch Podcast Manager

Pixel Watch Podcast Manager is a Windows desktop application that keeps YouTube podcast playlists downloaded as an organized local MP3 library and syncs that library to a Wear OS watch over Android Debug Bridge (ADB).

The app mirrors the contents of your tracked YouTube playlists across your PC library and Wear OS watch. When playlists change, it discovers and downloads new episodes, removes episodes that have disappeared from every tracked playlist, and reconciles watch storage during sync so you need to manage files manually as little as possible.

> **Copyright and responsible use**  
> Pixel Watch Podcast Manager is a media-management tool and does not condone, encourage, or authorize piracy, copyright infringement, or unauthorized downloading or distribution of copyrighted material. Users are responsible for ensuring they have the necessary rights or permission to download, convert, store, and transfer any content they use with this application. Please respect content creators, copyright law, and applicable platform terms.

## Features

### YouTube playlist management
- Add and manage multiple YouTube playlists independently.
- Enable or disable playlists without removing them.
- Check one selected playlist or check all enabled playlists.
- Automatically check enabled playlists on a configurable interval while the app is running (default: every 24 hours; configurable from 1 to 168 hours).
- Optionally enable **Automatic Watch Updates** from the dashboard. This is off by default; when enabled, the app checks the wireless ADB connection hourly and, when the watch is detected as connected, checks enabled playlists, downloads new episodes, removes episodes no longer present in any tracked playlist, and syncs the required additions and deletions to the watch.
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

### Playlist mirroring and deletion management
- Reconcile each successfully checked playlist against its current YouTube contents.
- Automatically remove a video from the PC library when it is no longer present in any tracked playlist.
- Preserve an episode and its files if it is still present in another tracked playlist.
- Queue the corresponding watch file for deletion when an episode is removed from all tracked playlists or deleted manually from the PC library.
- During watch sync, apply queued watch deletions and transfer missing library files, keeping the watch aligned with the tracked playlists.
- Keep deletion requests queued if the watch is disconnected; they are applied during a later sync.
- Directly select and delete files from the watch when needed.



### WearOSMediaPlayer metadata and artwork export

Watch sync now mirrors a versioned metadata package alongside podcast MP3s:

```text
Music/Podcasts/
  Playlist Name/
    Episode Title [VIDEO_ID].mp3
  .wearosmediaplayer/
    episodes/
      VIDEO_ID.json
    thumbnails/
      VIDEO_ID.jpg
```

- The PC manager downloads a JPG thumbnail from YouTube when it is missing from the local metadata cache.
- Each episode JSON includes `schemaVersion`, provider, video ID, title, channel, YouTube URL, playlist ID/title, publication date, thumbnail path, and audio-file path.
- Both the full-library sync and selected-episode sync transfer the manifest and thumbnail. Existing watch files are skipped.
- Metadata is generated on demand during sync, so older MP3 downloads gain thumbnails the next time they are synchronized.
- Removing an episode queues its watch-side JSON and thumbnail for deletion using the existing deferred deletion mechanism.
- The metadata package is independent of the PC SQLite database and is designed to be consumed directly by WearOSMediaPlayer. Schema changes should increment `schemaVersion`.

The first sync of an older library may take longer because the manager must retrieve missing thumbnails from YouTube. Subsequent syncs reuse the local JPG cache.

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
5. **Sync the watch.** Choose the watch sync action. The app applies queued deletions for episodes removed from all tracked playlists or deleted from the PC library, then transfers missing MP3 files while preserving folder structure. Files already present are skipped.
6. **Let playlist changes flow through.** When a successful playlist check finds that a video has been removed from every tracked playlist, its PC copy is removed and its watch copy is queued for deletion. The queued watch deletion is applied at the next watch sync. If the watch is disconnected, the request remains queued until it can be applied.

Automatic playlist checks and automatic watch updates run only while the desktop application is running (including while it is minimized to the notification area). They do not run after the app has been fully exited or Windows has restarted. Automatic Watch Updates are opt-in and disabled by default. When enabled, the app polls ADB hourly; a detected connection triggers a playlist check, downloads newly discovered episodes, reconciles episodes removed from tracked playlists, applies queued watch deletions, and transfers missing local MP3s. This keeps the watch synchronized with the tracked playlists with minimal manual file management. Deletions are based on successful playlist checks; a failed playlist fetch does not remove playlist membership or episode files.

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
- Playlist mirroring only removes an episode after it has disappeared from every tracked playlist. A failed playlist fetch does not trigger removal. Watch-side deletions are queued until the next watch sync; if the watch is disconnected, they remain pending.

## License

See the repository's license file if one is included.
