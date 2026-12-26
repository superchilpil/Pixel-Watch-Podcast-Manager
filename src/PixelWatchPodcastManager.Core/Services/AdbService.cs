using System.Diagnostics;

namespace PixelWatchPodcastManager.Core.Services;

public sealed class AdbService
{
    private readonly string _adbPath;

    public AdbService(string adbPath) => _adbPath = adbPath;
    public bool Available => File.Exists(_adbPath);

    public Task<string> RunAsync(string arguments, CancellationToken token = default)
    {
        var startInfo = new ProcessStartInfo(_adbPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        // Split is intentionally avoided: all callers use the argument-list overload below.
        foreach (var argument in ParseArguments(arguments))
            startInfo.ArgumentList.Add(argument);

        return RunProcessAsync(startInfo, token);
    }

    private static IEnumerable<string> ParseArguments(string arguments)
    {
        // Retain the existing string-based public API while parsing Windows-style quoted arguments.
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            var ch = arguments[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }
                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
            yield return current.ToString();
    }

    private async Task<string> RunProcessAsync(ProcessStartInfo startInfo, CancellationToken token)
    {
        if (!Available)
            throw new FileNotFoundException("ADB executable not found. Set its path in Settings.", _adbPath);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start ADB.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(token);
        var stderrTask = process.StandardError.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ADB exited with code {process.ExitCode}: {stderr}");

        return stdout;
    }

    public async Task<string> DiscoverAsync(CancellationToken token = default)
    {
        await RunAsync("start-server", token);
        var services = await RunAsync("mdns services", token);
        var endpoint = services
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Contains("_adb-tls-connect._tcp", StringComparison.Ordinal))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
            .FirstOrDefault(value => value is not null && value.Contains(':'));

        if (endpoint is not null)
            await RunAsync($"connect {endpoint}", token);

        var devices = await RunAsync("devices -l", token);
        return $"mDNS services:\n{services}\nADB devices:\n{devices}";
    }

    private async Task<string> GetConnectedSerialAsync(CancellationToken token)
    {
        var devices = await RunAsync("devices", token);
        var serial = devices
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Contains("\\tdevice", StringComparison.Ordinal));

        if (serial is null)
            throw new InvalidOperationException(
                "No authorized ADB device is connected. Enable Wireless debugging and pair/connect the watch first.");

        return serial.Split('\t')[0];
    }

    public async Task<string> ListWatchFilesAsync(string watchPath, CancellationToken token = default)
    {
        var deviceId = await GetConnectedSerialAsync(token);
        return await RunAsync($"-s {deviceId} shell find \"{watchPath.TrimEnd('/')} \" -type f".Replace(" \"", "\""), token);
    }

    public async Task DeleteRemoteFileAsync(string remotePath, CancellationToken token = default)
    {
        var deviceId = await GetConnectedSerialAsync(token);
        var escaped = remotePath.Replace("'", "'\\''");
        await RunAsync($"-s {deviceId} shell rm -f '{escaped}'", token);
    }
}
