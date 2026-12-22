using System.Runtime.CompilerServices;
using System.Text.Json;
using QueenBee.Contracts;
namespace QueenBee.Drivers;

public sealed class Usb(string tools) : IDeviceDiscovery
{
    readonly SemaphoreSlim gate = new(1);
    public async Task<Inventory> Scan(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var output = await Child.Read(LocalNode.Executable(tools), ct, Path.Combine(tools, "usb.mjs"), "--agent");
            var line = output.Split('\n').Last(x => x.StartsWith("QB:"));
            return JsonSerializer.Deserialize<Inventory>(line[3..], Wire.Json)!;
        }
        finally { gate.Release(); }
    }
    public async IAsyncEnumerable<Inventory> WatchAsync([EnumeratorCancellation] CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            yield return await Scan(ct);
            await Task.Delay(2500, ct);
        }
    }
}
