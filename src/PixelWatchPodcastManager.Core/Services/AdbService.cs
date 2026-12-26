using System.Diagnostics;
namespace PixelWatchPodcastManager.Core.Services;
public sealed class AdbService
{
    private readonly string _adb;
    public AdbService(string adbPath) => _adb=adbPath;
    public bool Available => File.Exists(_adb);
    public async Task<string> RunAsync(string arguments, CancellationToken token=default)
    {
        if(!Available) throw new FileNotFoundException("ADB executable not found. Set its path in Settings.",_adb);
        var psi=new ProcessStartInfo(_adb,arguments){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        using var p=Process.Start(psi) ?? throw new InvalidOperationException("Could not start ADB.");
        var stdout=p.StandardOutput.ReadToEndAsync(token); var stderr=p.StandardError.ReadToEndAsync(token);
        await p.WaitForExitAsync(token); var output=await stdout; var error=await stderr;
        if(p.ExitCode!=0) throw new InvalidOperationException($"ADB exited with code {p.ExitCode}: {error}");
        return output;
    }
    public async Task<string> DiscoverAsync(CancellationToken token=default)
    {
        await RunAsync("start-server",token);
        var services=await RunAsync("mdns services",token);
        var endpoint=services.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Contains("_adb-tls-connect._tcp",StringComparison.Ordinal)).Select(x=>x.Split(' ',StringSplitOptions.RemoveEmptyEntries).LastOrDefault()).FirstOrDefault(x=>x is not null&&x.Contains(':'));
        if(endpoint is not null) await RunAsync($"connect {endpoint}",token);
        var devices=await RunAsync("devices -l",token);
        return $"mDNS services:\n{services}\nADB devices:\n{devices}";
    }
    private async Task<string> GetConnectedSerialAsync(CancellationToken token)
    {
        var devices=await RunAsync("devices",token);
        var serial=devices.Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).FirstOrDefault(x=>x.Contains("\tdevice"));
        if(serial is null) throw new InvalidOperationException("No authorized ADB device is connected. Enable Wireless debugging and pair/connect the watch first.");
        return serial.Split('\t')[0];
    }
    public async Task<string> ListWatchFilesAsync(string watchPath,CancellationToken token=default)
    {
        var id=await GetConnectedSerialAsync(token);
        return await RunAsync($"-s {id} shell find \"{watchPath.TrimEnd('/')}\" -type f",token);
    }
    public async Task DeleteRemoteFileAsync(string remotePath,CancellationToken token=default)
    {
        var id=await GetConnectedSerialAsync(token);
        var escaped=remotePath.Replace("'","'\\''");
        await RunAsync($"-s {id} shell rm -f '{escaped}'",token);
    }
}
