using System.Diagnostics;

namespace PixelWatchPodcastManager.Core.Services;

public sealed class AdbService
{
    private readonly string _adbPath;

    public AdbService(string adbPath) => _adbPath = adbPath;
    public bool Available => File.Exists(_adbPath);

    private async Task<string> RunArgumentsAsync(IEnumerable<string> arguments, CancellationToken token)
    {
        if (!Available)
            throw new FileNotFoundException("ADB executable not found. Set its path in Settings.", _adbPath);

        var startInfo = new ProcessStartInfo(_adbPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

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

    public Task<string> RunAsync(string arguments, CancellationToken token = default) =>
        RunArgumentsAsync(ParseArguments(arguments), token);

    private static IEnumerable<string> ParseArguments(string commandLine)
    {
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var character in commandLine)
        {
            if (character == '"')
                quoted = !quoted;
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }
            }
            else
                current.Append(character);
        }

        if (quoted)
            throw new ArgumentException("ADB command contains unmatched quotes.", nameof(commandLine));
        if (current.Length > 0)
            yield return current.ToString();
    }

    public async Task<string> DiscoverAsync(CancellationToken token = default)
    {
        await RunArgumentsAsync(new[] { "start-server" }, token);
        var services = await RunArgumentsAsync(new[] { "mdns", "services" }, token);
        var endpoint = services
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Contains("_adb-tls-connect._tcp", StringComparison.Ordinal))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
            .FirstOrDefault(value => value is not null && value.Contains(':'));

        if (endpoint is not null)
            await RunArgumentsAsync(new[] { "connect", endpoint }, token);

        var devices = await RunArgumentsAsync(new[] { "devices", "-l" }, token);
        return $"mDNS services:\n{services}\nADB devices:\n{devices}";
    }

    private async Task<string> GetConnectedSerialAsync(CancellationToken token)
    {
        var devices = await RunArgumentsAsync(new[] { "devices" }, token);
        var serial = devices
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.EndsWith("\tdevice", StringComparison.Ordinal)
                || line.EndsWith(" device", StringComparison.Ordinal));

        if (serial is null)
            throw new InvalidOperationException(
                "No authorized ADB device is connected. Enable Wireless debugging and pair/connect the watch first.");

        return serial.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
    }

    public async Task<string> ListWatchFilesAsync(string watchPath, CancellationToken token = default)
    {
        var device = await GetConnectedSerialAsync(token);
        return await RunArgumentsAsync(
            new[] { "-s", device, "shell", "find", watchPath.TrimEnd('/'), "-type", "f" }, token);
    }

    public async Task DeleteRemoteFileAsync(string remotePath, CancellationToken token = default)
    {
        var device = await GetConnectedSerialAsync(token);
        await RunArgumentsAsync(new[] { "-s", device, "shell", "rm", "-f", remotePath }, token);
    }
}
