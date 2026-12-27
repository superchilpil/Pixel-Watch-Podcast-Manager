using System.Text.Json;
using PixelWatchPodcastManager.Core.Models;

namespace PixelWatchPodcastManager.Core.Services;

/// <summary>
/// Exports a stable, versioned file format shared with WearOSMediaPlayer.
/// The package lives inside the PC library and mirrors to the watch unchanged.
/// </summary>
public sealed class PodcastMetadataExporter
{
    public const string MetadataFolderName = ".wearosmediaplayer";
    public const int SchemaVersion = 1;

    public string PackageRoot(string libraryRoot) => Path.Combine(libraryRoot, MetadataFolderName);

    public async Task<IReadOnlyList<string>> ExportEpisodeAsync(
        EpisodeRecord episode,
        string libraryRoot,
        YtDlpService ytDlp,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(episode.LocalFilePath) || !File.Exists(episode.LocalFilePath))
            throw new FileNotFoundException("Cannot export metadata without the downloaded episode MP3.", episode.LocalFilePath);

        var root = PackageRoot(libraryRoot);
        var thumbnails = Path.Combine(root, "thumbnails");
        var episodes = Path.Combine(root, "episodes");
        Directory.CreateDirectory(thumbnails);
        Directory.CreateDirectory(episodes);

        var thumbnailPath = Path.Combine(thumbnails, episode.VideoId + ".jpg");
        if (!File.Exists(thumbnailPath))
        {
            var temporaryDirectory = Path.Combine(root, "thumbnail-cache");
            var downloaded = await ytDlp.DownloadThumbnailAsync(
                episode.WebpageUrl, temporaryDirectory, cancellationToken: cancellationToken);
            File.Copy(downloaded, thumbnailPath, overwrite: true);
        }

        var manifestPath = Path.Combine(episodes, episode.VideoId + ".json");
        var manifest = new
        {
            schemaVersion = SchemaVersion,
            provider = "youtube",
            videoId = episode.VideoId,
            title = episode.Title,
            channelName = episode.ChannelName,
            webpageUrl = episode.WebpageUrl,
            playlist = new
            {
                id = episode.PlaylistId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                title = episode.PlaylistTitle
            },
            publishedAt = episode.PublishedAt?.ToUniversalTime().ToString("O"),
            thumbnail = $"thumbnails/{episode.VideoId}.jpg",
            audioFile = Path.GetRelativePath(libraryRoot, episode.LocalFilePath).Replace('\\', '/')
        };
        await File.WriteAllTextAsync(manifestPath,
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
            cancellationToken);

        return new[] { manifestPath, thumbnailPath };
    }
}
