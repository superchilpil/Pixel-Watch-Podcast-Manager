using System.Diagnostics;
using System.Text.Json;

namespace PixelWatchPodcastManager.Core.Services;

public sealed record DiscoveredVideo(
    string VideoId,
    string Title,
    DateTimeOffset? PublishedAt,
    string WebpageUrl);

public sealed class YtDlpService
{
    private readonly string _ytDlpPath;
    private readonly string _ffmpegPath;

    public YtDlpService(string ytDlpPath, string ffmpegPath)
    {
        _ytDlpPath = ytDlpPath;
        _ffmpegPath = ffmpegPath;
    }

    public bool IsAvailable => File.Exists(_ytDlpPath);

    public async Task<IReadOnlyList<DiscoveredVideo>> GetPlaylistVideosAsync(
        string playlistUrl, CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        var output = await RunAsync(new[]
        {
            "--flat-playlist", "--dump-single-json", "--no-warnings", "--ignore-errors", playlistUrl
        }, cancellationToken);

        using var document = JsonDocument.Parse(output);
        if (!document.RootElement.TryGetProperty("entries", out var entries)
            || entries.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("yt-dlp did not return a playlist entries array. Check that the URL is a playlist.");

        var videos = new List<DiscoveredVideo>();
        foreach (var entry in entries.EnumerateArray())
        {
            var id = ReadString(entry, "id");
            if (string.IsNullOrWhiteSpace(id))
                continue;

            var title = ReadString(entry, "title");
            var url = ReadString(entry, "url");
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                url = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(id)}";

            DateTimeOffset? published = null;
            var uploadDate = ReadString(entry, "upload_date");
            if (uploadDate is { Length: 8 }
                && DateTime.TryParseExact(uploadDate, "yyyyMMdd", null,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                published = new DateTimeOffset(parsed, TimeSpan.Zero);

            videos.Add(new DiscoveredVideo(id, string.IsNullOrWhiteSpace(title) ? id : title, published, url));
        }

        return videos;
    }

    public async Task DownloadAudioAsync(
        string videoUrl,
        string outputDirectory,
        int bitrateKbps,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        if (bitrateKbps is not (128 or 192 or 256 or 320))
            throw new ArgumentOutOfRangeException(nameof(bitrateKbps));

        Directory.CreateDirectory(outputDirectory);
        var outputTemplate = Path.Combine(outputDirectory, "%(title).180B [%(id)s].%(ext)s");
        var args = new List<string>
        {
            "--newline", "--no-warnings", "--no-overwrites",
            "--extract-audio", "--audio-format", "mp3",
            "--audio-quality", "0",
            "--postprocessor-args", $"ffmpeg:-b:a {bitrateKbps}k",
            "--output", outputTemplate
        };

        if (!string.IsNullOrWhiteSpace(_ffmpegPath))
        {
            if (!File.Exists(_ffmpegPath) && !Directory.Exists(_ffmpegPath))
                throw new FileNotFoundException("FFmpeg path does not exist. Set the FFmpeg executable or bin folder in Settings.", _ffmpegPath);
            args.Add("--ffmpeg-location");
            args.Add(_ffmpegPath);
        }

        args.Add(videoUrl);
        await RunAsync(args, cancellationToken, progress);
    }

    private void EnsureAvailable()
    {
        if (!IsAvailable)
            throw new FileNotFoundException("yt-dlp.exe was not found. Download yt-dlp and set its path in Settings.", _ytDlpPath);
    }

    private async Task<string> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IProgress<string>? progress = null)
    {
        var startInfo = new ProcessStartInfo(_ytDlpPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start yt-dlp.");

        var stdout = new System.Text.StringBuilder();
        var stderr = new System.Text.StringBuilder();
        var stdoutTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                stdout.AppendLine(line);
                progress?.Report(line);
            }
        }, cancellationToken);
        var stderrTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync(cancellationToken) is { } line)
            {
                stderr.AppendLine(line);
                progress?.Report(line);
            }
        }, cancellationToken);

        await process.WaitForExitAsync(cancellationToken);
        await Task.WhenAll(stdoutTask, stderrTask);

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"yt-dlp exited with code {process.ExitCode}: {stderr}");

        return stdout.ToString();
    }

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
            return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }
}
