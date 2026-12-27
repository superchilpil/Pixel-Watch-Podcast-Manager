using System.Diagnostics;
using System.Text.Json;

namespace PixelWatchPodcastManager.Core.Services;

public sealed record DiscoveredVideo(string VideoId, string Title, string? ChannelName, DateTimeOffset? PublishedAt, string WebpageUrl);

public sealed class YtDlpService
{
    private readonly string _runtimePath;
    private readonly string _ffmpegPath;
    private readonly string? _nodePath;
    private readonly string? _bgutilServerPath;
    private readonly bool _usePythonModule;

    public YtDlpService(string ytDlpPath, string ffmpegPath)
        : this(ytDlpPath, ffmpegPath, null, null) { }

    public YtDlpService(string runtimePath, string ffmpegPath, string? nodePath, string? bgutilServerPath)
    {
        _runtimePath = runtimePath;
        _ffmpegPath = ffmpegPath;
        _nodePath = nodePath;
        _bgutilServerPath = bgutilServerPath;
        _usePythonModule = Path.GetFileName(runtimePath).Equals("python.exe", StringComparison.OrdinalIgnoreCase);
    }

    public bool IsAvailable => File.Exists(_runtimePath);

    public async Task<string?> GetPlaylistTitleAsync(string playlistUrl, CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        var output = await RunAsync(new[] { "--flat-playlist", "--dump-single-json", "--no-warnings", "--abort-on-error", playlistUrl }, cancellationToken);
        using var document = JsonDocument.Parse(output);
        return ReadString(document.RootElement, "title");
    }

    public async Task<IReadOnlyList<DiscoveredVideo>> GetPlaylistVideosAsync(string playlistUrl, CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        var output = await RunAsync(new[] { "--flat-playlist", "--dump-single-json", "--no-warnings", "--ignore-errors", playlistUrl }, cancellationToken);
        using var document = JsonDocument.Parse(output);
        if (!document.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("yt-dlp did not return a playlist entries array. Check that the URL is a playlist.");

        var videos = new List<DiscoveredVideo>();
        foreach (var entry in entries.EnumerateArray())
        {
            var id = ReadString(entry, "id");
            if (string.IsNullOrWhiteSpace(id)) continue;
            var title = ReadString(entry, "title");
            var url = ReadString(entry, "url");
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                url = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(id)}";
            DateTimeOffset? published = null;
            var uploadDate = ReadString(entry, "upload_date");
            if (uploadDate is { Length: 8 } && DateTime.TryParseExact(uploadDate, "yyyyMMdd", null,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                published = new DateTimeOffset(parsed, TimeSpan.Zero);
            var channel = ReadString(entry, "channel") ?? ReadString(entry, "uploader");
            videos.Add(new DiscoveredVideo(id, string.IsNullOrWhiteSpace(title) ? id : title, channel, published, url));
        }
        return videos;
    }

    public async Task DownloadAudioAsync(string videoUrl, string outputDirectory, int bitrateKbps,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        if (bitrateKbps is not (128 or 192 or 256 or 320)) throw new ArgumentOutOfRangeException(nameof(bitrateKbps));
        Directory.CreateDirectory(outputDirectory);
        var args = new List<string>
        {
            "--newline", "--no-warnings", "--no-overwrites", "--extract-audio", "--audio-format", "mp3",
            "--audio-quality", "0", "--postprocessor-args", $"ffmpeg:-b:a {bitrateKbps}k",
            "--output", Path.Combine(outputDirectory, "%(title).180B [%(id)s].%(ext)s")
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

    public async Task<string> DownloadThumbnailAsync(string videoUrl, string outputDirectory,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        Directory.CreateDirectory(outputDirectory);
        var args = new List<string>
        {
            "--no-warnings", "--no-progress", "--skip-download", "--write-thumbnail",
            "--convert-thumbnails", "jpg", "--output", Path.Combine(outputDirectory, "%(id)s.%(ext)s")
        };
        args.Add(videoUrl);
        await RunAsync(args, cancellationToken, progress);
        var videoId = ExtractVideoId(videoUrl);
        var expected = Path.Combine(outputDirectory, videoId + ".jpg");
        if (!File.Exists(expected))
            throw new FileNotFoundException("yt-dlp completed but the expected JPG thumbnail was not found.", expected);
        return expected;
    }

    private static string ExtractVideoId(string videoUrl)
    {
        if (Uri.TryCreate(videoUrl, UriKind.Absolute, out var uri))
        {
            var queryId = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .FirstOrDefault(parts => parts.Length == 2 && parts[0].Equals("v", StringComparison.OrdinalIgnoreCase));
            if (queryId is { Length: 2 } && !string.IsNullOrWhiteSpace(queryId[1]))
                return Uri.UnescapeDataString(queryId[1]);
            var last = uri.Segments.LastOrDefault()?.Trim('/');
            if (!string.IsNullOrWhiteSpace(last)) return last;
        }
        throw new ArgumentException("Could not determine the YouTube video ID from the URL.", nameof(videoUrl));
    }

    public async Task<string> GetDiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        EnsureAvailable();
        return await RunAsync(new[] { "--verbose", "--version" }, cancellationToken);
    }

    private void EnsureAvailable()
    {
        if (!IsAvailable)
            throw new FileNotFoundException("The configured Python/yt-dlp runtime was not found. Run automatic tool setup or correct the runtime path in Settings.", _runtimePath);
        if (_usePythonModule && !File.Exists(Path.Combine(Path.GetDirectoryName(_runtimePath)!, "Lib", "site-packages", "yt_dlp", "__main__.py")))
            throw new InvalidOperationException("yt-dlp is not installed in the managed Python environment. Run automatic tool setup again.");
    }

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        var startInfo = new ProcessStartInfo(_runtimePath)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        if (_usePythonModule)
        {
            startInfo.ArgumentList.Add("-m");
            startInfo.ArgumentList.Add("yt_dlp");
            if (!string.IsNullOrWhiteSpace(_nodePath) && File.Exists(_nodePath))
            {
                startInfo.ArgumentList.Add("--js-runtimes");
                startInfo.ArgumentList.Add("node:" + _nodePath);
            }
            if (!string.IsNullOrWhiteSpace(_bgutilServerPath) && Directory.Exists(_bgutilServerPath))
            {
                startInfo.ArgumentList.Add("--extractor-args");
                startInfo.ArgumentList.Add("youtubepot-bgutilscript:server_home=" + _bgutilServerPath);
            }
            if (!string.IsNullOrWhiteSpace(_nodePath))
                startInfo.Environment["PATH"] = Path.GetDirectoryName(_nodePath) + Path.PathSeparator + (startInfo.Environment.TryGetValue("PATH", out var path) ? path : Environment.GetEnvironmentVariable("PATH"));
        }
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start yt-dlp.");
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
        if (!element.TryGetProperty(property, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }
}