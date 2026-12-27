using System.Text.Json;

namespace PixelWatchPodcastManager.Core.Services;

public static class ToolPaths
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelWatchPodcastManager", "Tools");
    public static string DefaultAdbPath => Path.Combine(Root, "platform-tools", "adb.exe");
    public static string DefaultYtDlpPath => Path.Combine(Root, "python", "python.exe");
    public static string DefaultPythonPath => DefaultYtDlpPath;
    public static string DefaultNodePath => Path.Combine(Root, "node", "node.exe");
    public static string DefaultBgutilServerPath => Path.Combine(Root, "bgutil-ytdlp-pot-provider", "server");
    public static string DefaultFfmpegPath => Path.Combine(Root, "ffmpeg", "bin");
}

public static class LibraryPaths
{
    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts");
    private static string LegacyDefault => Path.Combine(Default, "Watch Podcasts");
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Default;
        var trimmed = path.Trim();
        try
        {
            if (string.Equals(Path.GetFullPath(trimmed), Path.GetFullPath(LegacyDefault),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return Default;
        }
        catch (ArgumentException) { }
        catch (NotSupportedException) { }
        catch (PathTooLongException) { }
        return trimmed;
    }
}

public sealed class AppSettings
{
    public string LibraryPath { get; set; } = LibraryPaths.Default;
    public string AdbPath { get; set; } = ToolPaths.DefaultAdbPath;
    public string WatchPath { get; set; } = "/sdcard/Music/Podcasts/";
    public int Mp3BitrateKbps { get; set; } = 320;
    // Retained as a migration fallback for users who configured a standalone yt-dlp.exe.
    public string YtDlpPath { get; set; } = ToolPaths.DefaultYtDlpPath;
    public string PythonPath { get; set; } = ToolPaths.DefaultPythonPath;
    public string NodePath { get; set; } = ToolPaths.DefaultNodePath;
    public string BgutilServerPath { get; set; } = ToolPaths.DefaultBgutilServerPath;
    public string FfmpegPath { get; set; } = ToolPaths.DefaultFfmpegPath;
    public bool AutoCheckEnabled { get; set; } = true;
    public int CheckIntervalHours { get; set; } = 24;
    public bool AutoWatchUpdatesEnabled { get; set; } = false;
    public DateTimeOffset? LastAutomaticWatchUpdate { get; set; }
    public string LastAutomaticWatchUpdateResult { get; set; } = "Not run yet";
}

public sealed class SettingsService
{
    private readonly string _directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelWatchPodcastManager");
    private string SettingsPath => Path.Combine(_directory, "settings.json");

    public AppSettings Load()
    {
        if (!File.Exists(SettingsPath)) return new AppSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath)) ?? new AppSettings();
            // Upgrade the former standalone yt-dlp path to the managed runtime without losing a user override.
            if (string.Equals(settings.PythonPath, ToolPaths.DefaultPythonPath, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(settings.YtDlpPath, ToolPaths.DefaultYtDlpPath, StringComparison.OrdinalIgnoreCase)
                && File.Exists(settings.YtDlpPath))
                settings.YtDlpPath = ToolPaths.DefaultYtDlpPath;
            return Normalize(settings);
        }
        catch (JsonException)
        {
            var backup = SettingsPath + ".invalid-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            File.Copy(SettingsPath, backup, overwrite: false);
            return new AppSettings();
        }
        catch (IOException) { return new AppSettings(); }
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
        settings.LibraryPath = LibraryPaths.Normalize(settings.LibraryPath);
        settings.AdbPath = string.IsNullOrWhiteSpace(settings.AdbPath) ? ToolPaths.DefaultAdbPath : settings.AdbPath.Trim();
        settings.WatchPath = string.IsNullOrWhiteSpace(settings.WatchPath) ? "/sdcard/Music/Podcasts/" : settings.WatchPath.Trim();
        settings.PythonPath = string.IsNullOrWhiteSpace(settings.PythonPath) ? ToolPaths.DefaultPythonPath : settings.PythonPath.Trim();
        settings.YtDlpPath = string.IsNullOrWhiteSpace(settings.YtDlpPath) ? ToolPaths.DefaultYtDlpPath : settings.YtDlpPath.Trim();
        settings.NodePath = string.IsNullOrWhiteSpace(settings.NodePath) ? ToolPaths.DefaultNodePath : settings.NodePath.Trim();
        settings.BgutilServerPath = string.IsNullOrWhiteSpace(settings.BgutilServerPath) ? ToolPaths.DefaultBgutilServerPath : settings.BgutilServerPath.Trim();
        settings.FfmpegPath = settings.FfmpegPath?.Trim() ?? string.Empty;
        settings.CheckIntervalHours = Math.Clamp(settings.CheckIntervalHours, 1, 168);
        if (settings.Mp3BitrateKbps is not (128 or 192 or 256 or 320)) settings.Mp3BitrateKbps = 320;
        return settings;
    }
}