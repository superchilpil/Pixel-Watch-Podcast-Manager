using System.Diagnostics;

namespace PixelWatchPodcastManager.Core.Services;

public sealed record WatchDeviceInfo(string Serial, string Model, string Device, string Manufacturer);

public sealed class AdbService
{
    private readonly string _adbPath;

    public AdbService(string adbPath) => _adbPath = adbPath;
    public bool Available => File.Exists(_adbPath);

    // ADB's shell parses remote paths as shell syntax. Quote each path so
    // parentheses, ampersands, apostrophes, spaces and other special characters
    // are treated as literal filename characters.
    private static string ShellQuote(string value) =>
        "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken token)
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

    // Kept for callers that need a simple ADB invocation; command arguments are tokenized safely.
    public Task<string> RunAsync(string arguments, CancellationToken token = default) =>
        RunAsync(Tokenize(arguments), token);

    private static IReadOnlyList<string> Tokenize(string commandLine)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;

        foreach (var character in commandLine)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(character);
            }
        }

        if (quoted)
            throw new ArgumentException("ADB command contains unmatched quotes.", nameof(commandLine));
        if (current.Length > 0)
            result.Add(current.ToString());

        return result;
    }


    public async Task<WatchDeviceInfo?> GetConnectedWatchInfoAsync(CancellationToken token = default)
    {
        var devices = await RunAsync(new[] { "devices", "-l" }, token);
        var line = devices.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim())
            .FirstOrDefault(value => (value.EndsWith(" device", StringComparison.Ordinal)
                || value.Contains(" device ", StringComparison.Ordinal))
                && !value.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase));
        if (line is null) return null;

        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var serial = parts[0];
        var properties = parts.Skip(1).Select(part => part.Split(':', 2))
            .Where(pair => pair.Length == 2).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase);
        var model = properties.GetValueOrDefault("model")?.Replace('_', ' ') ?? string.Empty;
        var device = properties.GetValueOrDefault("device") ?? string.Empty;
        var manufacturer = properties.GetValueOrDefault("manufacturer") ?? string.Empty;

        if (string.IsNullOrWhiteSpace(model))
            model = (await RunAsync(new[] { "-s", serial, "shell", "getprop", "ro.product.model" }, token)).Trim();
        if (string.IsNullOrWhiteSpace(device))
            device = (await RunAsync(new[] { "-s", serial, "shell", "getprop", "ro.product.device" }, token)).Trim();
        if (string.IsNullOrWhiteSpace(manufacturer))
            manufacturer = (await RunAsync(new[] { "-s", serial, "shell", "getprop", "ro.product.manufacturer" }, token)).Trim();

        return new WatchDeviceInfo(serial, string.IsNullOrWhiteSpace(model) ? "Unknown Android device" : model,
            device, manufacturer);
    }

    public async Task<string> DiscoverAsync(CancellationToken token = default)
    {
        await RunAsync(new[] { "start-server" }, token);
        var services = await RunAsync(new[] { "mdns", "services" }, token);

        var endpoint = services
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Contains("_adb-tls-connect._tcp", StringComparison.Ordinal))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
            .FirstOrDefault(value => value is not null && value.Contains(':'));

        if (endpoint is not null)
            await RunAsync(new[] { "connect", endpoint }, token);

        var devices = await RunAsync(new[] { "devices", "-l" }, token);
        return $"mDNS services:\n{services}\nADB devices:\n{devices}";
    }

    private async Task<string> GetConnectedSerialAsync(CancellationToken token)
    {
        var devices = await RunAsync(new[] { "devices" }, token);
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
        var normalizedPath = watchPath.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(normalizedPath))
            throw new ArgumentException("The watch destination folder is empty.", nameof(watchPath));

        // A first sync may target a folder that does not exist on the watch yet.
        // Create it before running find; Android find returns a non-zero exit code
        // for a missing root, which previously prevented both sync workflows.
        await RunAsync(new[] { "-s", device, "shell", "mkdir", "-p", ShellQuote(normalizedPath) }, token);
        return await RunAsync(
            new[] { "-s", device, "shell", "find", ShellQuote(normalizedPath), "-type", "f" }, token);
    }

    public async Task DeleteRemoteFileAsync(string remotePath, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(remotePath) || !remotePath.StartsWith("/", StringComparison.Ordinal))
            throw new ArgumentException("The watch file path must be an absolute path.", nameof(remotePath));

        var device = await GetConnectedSerialAsync(token);
        var quotedPath = ShellQuote(remotePath);

        // Send one explicit shell script. This avoids ambiguity between Windows
        // process argument handling, adb's shell protocol, and paths with spaces.
        // Check both normal files and dangling symlinks after rm.
        var script =
            $"if [ ! -e {quotedPath} ] && [ ! -L {quotedPath} ]; then echo ALREADY_MISSING; exit 0; fi; " +
            $"rm -f -- {quotedPath}; rm_status=$?; " +
            $"if [ $rm_status -ne 0 ]; then echo RM_FAILED:$rm_status; ls -ld {quotedPath} 2>&1; exit $rm_status; fi; " +
            $"if [ -e {quotedPath} ] || [ -L {quotedPath} ]; then echo DELETE_FAILED; ls -ld {quotedPath} 2>&1; exit 1; fi; " +
            "echo DELETE_CONFIRMED";

        var result = await RunAsync(new[] { "-s", device, "shell", script }, token);
        if (!result.Contains("DELETE_CONFIRMED", StringComparison.Ordinal) &&
            !result.Contains("ALREADY_MISSING", StringComparison.Ordinal))
            throw new IOException($"The watch did not confirm deletion of '{remotePath}'. ADB response: {result.Trim()}");
    }
    public async Task PushFileAsync(string localPath, string remotePath, CancellationToken token = default)
    {
        if (!File.Exists(localPath))
            throw new FileNotFoundException("Local podcast file was not found.", localPath);

        var device = await GetConnectedSerialAsync(token);
        var remoteDirectory = remotePath[..remotePath.LastIndexOf('/')];
        await RunAsync(new[] { "-s", device, "shell", "mkdir", "-p", ShellQuote(remoteDirectory) }, token);
        await RunAsync(new[] { "-s", device, "push", localPath, remotePath }, token);

        var remoteSizeText = await RunAsync(new[] { "-s", device, "shell", "stat", "-c", "%s", ShellQuote(remotePath) }, token);
        if (!long.TryParse(remoteSizeText.Trim(), out var remoteSize))
            throw new IOException($"Could not verify the transferred file on the watch: {remotePath}");

        var localSize = new FileInfo(localPath).Length;
        if (remoteSize != localSize)
            throw new IOException($"Transfer verification failed for {Path.GetFileName(localPath)}. PC: {localSize} bytes; watch: {remoteSize} bytes.");
    }
}
