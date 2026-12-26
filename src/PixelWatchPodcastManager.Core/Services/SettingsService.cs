using System.Text.Json;
namespace PixelWatchPodcastManager.Core.Services;
public sealed class AppSettings
{
    public string LibraryPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Watch Podcasts", "Watch Podcasts");
    public string AdbPath { get; set; } = @"C:\Users\Admin\Music\Watch Podcasts\platform-tools-latest-windows\adb.exe";
    public string WatchPath { get; set; } = "/sdcard/Music/Podcasts/";
    public int Mp3BitrateKbps { get; set; } = 320;
}
public sealed class SettingsService
{
    private readonly string _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PixelWatchPodcastManager", "settings.json");
    public AppSettings Load()
    {
        try { if (File.Exists(_path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new(); }
        catch { }
        return new();
    }
    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }
}
