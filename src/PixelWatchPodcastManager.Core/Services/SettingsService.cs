using System.Text.Json;

namespace PixelWatchPodcastManager.Core.Services;

public sealed class AppSettings
{
    public string LibraryPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts", "Watch Podcasts");
    public string AdbPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts", "platform-tools-latest-windows", "adb.exe");
    public string WatchPath { get; set; } = "/sdcard/Music/Podcasts/";
    public int Mp3BitrateKbps { get; set; } = 320;
    public string YtDlpPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts", "yt-dlp.exe");
    public string FfmpegPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts", "ffmpeg", "bin");
    public bool AutoCheckEnabled { get; set; } = true;
    public int CheckIntervalHours { get; set; } = 24;
}

public sealed class SettingsService
{
    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PixelWatchPodcastManager");
    private string SettingsPath => Path.Combine(_directory, "settings.json");

    public AppSettings Load()
    {
        if (!File.Exists(SettingsPath))
            return new AppSettings();

        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
            return Normalize(settings ?? new AppSettings());
        }
        catch (JsonException)
        {
            var backup = SettingsPath + ".invalid-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            File.Copy(SettingsPath, backup, overwrite: false);
            return new AppSettings();
        }
        catch (IOException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(_directory);
        var temporaryPath = SettingsPath + ".tmp";
        var json = JsonSerializer.Serialize(Normalize(settings), new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, SettingsPath, overwrite: true);
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        settings.LibraryPath = string.IsNullOrWhiteSpace(settings.LibraryPath)
            ? new AppSettings().LibraryPath : settings.LibraryPath.Trim();
        settings.AdbPath = string.IsNullOrWhiteSpace(settings.AdbPath)
            ? new AppSettings().AdbPath : settings.AdbPath.Trim();
        settings.WatchPath = string.IsNullOrWhiteSpace(settings.WatchPath)
            ? "/sdcard/Music/Podcasts/" : settings.WatchPath.Trim();
        settings.YtDlpPath = string.IsNullOrWhiteSpace(settings.YtDlpPath) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts", "yt-dlp.exe") : settings.YtDlpPath.Trim();
        settings.FfmpegPath = settings.FfmpegPath?.Trim() ?? string.Empty;
        if (settings.CheckIntervalHours < 1) settings.CheckIntervalHours = 1;
        if (settings.CheckIntervalHours > 168) settings.CheckIntervalHours = 168;
        if (settings.Mp3BitrateKbps is not (128 or 192 or 256 or 320))
            settings.Mp3BitrateKbps = 320;
        return settings;
    }
}
