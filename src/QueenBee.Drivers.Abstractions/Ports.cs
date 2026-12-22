using System.Diagnostics;

using QueenBee.Contracts;
namespace QueenBee.Drivers;

public record Phone(string Udid, int UsbId, string Model, string Ios, bool Paired, bool? DeveloperMode, bool Tunnel, string? TunnelKey,
    bool? WdaInstalled = null, bool? FixtureInstalled = null, string? WdaBuild = null, string? Issue = null)
{
    public string Id => Wire.Key(Udid);
    public bool SameConnection(Phone other) =>
        other.Udid == Udid && other.UsbId == UsbId && other.Paired && other.Ios == Ios &&
        other.Model == Model && other.Tunnel && other.TunnelKey == TunnelKey && other.DeveloperMode == true && other.Issue == null;

}
public record Inventory(string Node, string Appium, string Xcuitest, string RemoteXpc, string Wda, Phone[] Rows, int? RegistryPort = null);
public interface IHostPlatform
{
    bool Windows { get; }
    Task<Dictionary<string, string>> Inspect(CancellationToken ct);
}
public interface IDeviceDiscovery
{
    Task<Inventory> Scan(CancellationToken ct);
    IAsyncEnumerable<Inventory> WatchAsync(CancellationToken ct);
}
public record SessionSpec(Phone Phone, string Bundle, string? WdaId, bool Build = false)
{
    public string? MissingApp => Phone.FixtureInstalled == false ? "FIXTURE_MISSING" :
        !Build && Phone.WdaInstalled == false ? "WDA_NOT_PREINSTALLED" :
        Phone.FixtureInstalled == null || (!Build && Phone.WdaInstalled == null) ? "APP_INVENTORY_UNKNOWN" : null;
}
public interface IDeviceDriver
{
    Task<string?> Status(CancellationToken ct);
    Task<DeviceView> ProbeAsync(Phone phone, CancellationToken ct);
    Task<IDeviceSession> OpenSessionAsync(SessionSpec spec, CancellationToken ct);
}
public interface IDeviceSession : IAsyncDisposable
{
    string SessionKey { get; }
    Task<int> Read(string target, CancellationToken ct);
    Task PrepareTap(string target, CancellationToken ct);
    Task Tap(CancellationToken ct);
    Task<int> Wait(string target, int expected, int milliseconds, CancellationToken ct);
}
public static class Child
{
    public static async Task<string> Read(string file, CancellationToken ct, params string[] args)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(file) == "node") LocalNode.Configure(info);
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var proc = Process.Start(info)!;
        try
        {
            var output = proc.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = proc.StandardError.ReadToEndAsync(timeout.Token);
            await proc.WaitForExitAsync(timeout.Token);
            await errors;
            if (proc.ExitCode != 0) throw new InvalidOperationException("TOOL_FAILED_" + Path.GetFileName(file));
            return (await output).Trim();
        }
        finally { if (!proc.HasExited) proc.Kill(true); }
    }
    public static async Task<string> Check(string file, CancellationToken ct, params string[] args)
    {
        try { return await Read(file, ct, args); } catch { return "UNAVAILABLE"; }
    }
}
