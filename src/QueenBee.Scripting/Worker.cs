using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using QueenBee.Contracts;
using QueenBee.Domain;

namespace QueenBee.Scripting;

public sealed class Worker(string executable) : IRuntimeSupervisor
{
    public static string DefaultExecutable => Environment.GetEnvironmentVariable("QB_WORKER") ??
        Path.Combine(AppContext.BaseDirectory, "QueenBee.Runtime.Worker" + (OperatingSystem.IsWindows() ? ".exe" : ""));
    Process? child;
    public int Pid => child!.Id;
    public async Task Start(string source, CancellationToken ct)
    {
        var info = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        var keep = new[] { "DOTNET_ROOT", "SYSTEMROOT", "TEMP", "TMP", "TMPDIR", "PATH" };
        foreach (var name in info.Environment.Keys.ToArray()) if (!keep.Contains(name, StringComparer.OrdinalIgnoreCase)) info.Environment.Remove(name);
        info.Environment["DOTNET_GCHeapHardLimit"] = "6000000";
        child = Process.Start(info)!;
        if (await Exchange(JsonSerializer.Serialize(source), ct, 5000) != "READY") throw new InvalidDataException("WORKER_INIT");
    }
    async Task<string> Exchange(string message, CancellationToken ct, int ms)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ms);
        try
        {
            await child!.StandardInput.WriteLineAsync(message.AsMemory(), limit.Token);
            var line = await child.StandardOutput.ReadLineAsync(limit.Token);
            return line ?? throw new IOException("WORKER_EXIT");
        }
        catch { Kill(); throw; }
    }
    public async Task<Step> Next(object evt, JsonNode? state, JsonObject parameters, CancellationToken ct)
    {
        var request = JsonSerializer.Serialize(new { @event = evt, state, parameters }, Wire.Json);
        var response = await Exchange(request, ct, 750);
        return JsonSerializer.Deserialize<Step>(response, Wire.Json) ?? throw new IOException("INVALID_STEP");
    }
    void Kill() { if (child is { HasExited: false }) child.Kill(true); }
    public async ValueTask DisposeAsync()
    {
        if (child == null) return;
        Kill(); await child.WaitForExitAsync(); child.Dispose();
    }
}
