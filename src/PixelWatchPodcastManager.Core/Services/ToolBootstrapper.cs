using System.IO.Compression;
using System.Net.Http;

namespace PixelWatchPodcastManager.Core.Services;

public sealed record ToolInstallResult(string AdbPath, string YtDlpPath, string FfmpegPath);

public sealed class ToolBootstrapper
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private readonly string _toolsRoot;

    public ToolBootstrapper(string? toolsRoot = null)
    {
        _toolsRoot = toolsRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PixelWatchPodcastManager", "Tools");
    }

    public string ToolsRoot => _toolsRoot;

    public bool IsAdbInstalled => File.Exists(Path.Combine(_toolsRoot, "platform-tools", "adb.exe"));
    public bool IsYtDlpInstalled => File.Exists(Path.Combine(_toolsRoot, "yt-dlp", "yt-dlp.exe"));
    public bool IsFfmpegInstalled => Directory.Exists(Path.Combine(_toolsRoot, "ffmpeg"))
        && Directory.EnumerateFiles(Path.Combine(_toolsRoot, "ffmpeg"), "ffmpeg.exe", SearchOption.AllDirectories).Any();

    public async Task<ToolInstallResult> InstallMissingAsync(
        IProgress<string>? progress = null, CancellationToken token = default)
    {
        Directory.CreateDirectory(_toolsRoot);

        if (!IsAdbInstalled)
        {
            progress?.Report("Downloading Android Platform Tools (ADB)...");
            await DownloadAndExtractAsync(
                "https://dl.google.com/android/repository/platform-tools-latest-windows.zip",
                Path.Combine(_toolsRoot, "platform-tools-download.zip"),
                _toolsRoot, token);
            TryDelete(Path.Combine(_toolsRoot, "platform-tools-download.zip"));
        }

        if (!IsYtDlpInstalled)
        {
            progress?.Report("Downloading yt-dlp...");
            var directory = Path.Combine(_toolsRoot, "yt-dlp");
            Directory.CreateDirectory(directory);
            await DownloadFileAsync(
                "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe",
                Path.Combine(directory, "yt-dlp.exe"), token);
        }

        if (!IsFfmpegInstalled)
        {
            progress?.Report("Downloading FFmpeg essentials build...");
            var archive = Path.Combine(_toolsRoot, "ffmpeg-download.zip");
            await DownloadFileAsync("https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip", archive, token);
            var extraction = Path.Combine(_toolsRoot, "ffmpeg-extract");
            if (Directory.Exists(extraction)) Directory.Delete(extraction, recursive: true);
            Directory.CreateDirectory(extraction);
            ZipFile.ExtractToDirectory(archive, extraction, overwriteFiles: true);
            var ffmpegExe = Directory.EnumerateFiles(extraction, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
            var ffprobeExe = Directory.EnumerateFiles(extraction, "ffprobe.exe", SearchOption.AllDirectories).FirstOrDefault();
            var ffmpegDir = Path.Combine(_toolsRoot, "ffmpeg", "bin");
            Directory.CreateDirectory(ffmpegDir);
            if (ffmpegExe is null)
                throw new InvalidDataException("The FFmpeg archive did not contain ffmpeg.exe.");
            File.Copy(ffmpegExe, Path.Combine(ffmpegDir, "ffmpeg.exe"), overwrite: true);
            if (ffprobeExe is not null)
                File.Copy(ffprobeExe, Path.Combine(ffmpegDir, "ffprobe.exe"), overwrite: true);
            Directory.Delete(extraction, recursive: true);
            TryDelete(archive);
        }

        var adb = Path.Combine(_toolsRoot, "platform-tools", "adb.exe");
        var ytDlp = Path.Combine(_toolsRoot, "yt-dlp", "yt-dlp.exe");
        var ffmpeg = Path.Combine(_toolsRoot, "ffmpeg", "bin");
        if (!File.Exists(adb) || !File.Exists(ytDlp) || !File.Exists(Path.Combine(ffmpeg, "ffmpeg.exe")))
            throw new InvalidDataException("One or more tools could not be installed correctly.");

        return new ToolInstallResult(adb, ytDlp, ffmpeg);
    }

    private static async Task DownloadAndExtractAsync(string url, string archive, string destination, CancellationToken token)
    {
        await DownloadFileAsync(url, archive, token);
        ZipFile.ExtractToDirectory(archive, destination, overwriteFiles: true);
    }

    private static async Task DownloadFileAsync(string url, string destination, CancellationToken token)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await input.CopyToAsync(output, token);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
    }
}
