using System.Text.Json.Nodes;
using QueenBee.Contracts;
namespace QueenBee.Domain;

public interface IRuntimeSupervisor : IAsyncDisposable
{
    Task Start(string source, CancellationToken ct);
    Task<Step> Next(object evt, JsonNode? state, JsonObject parameters, CancellationToken ct);
}
public record Binding(string Id, string DeviceId, string Script, string Version, string Digest, string Parameters);
public record Run(string Id, Binding Binding, long Epoch);
public static class Policy
{
    public const string App = "io.navax.fixture";
    public static void Check(Manifest manifest, JsonObject effect, bool allowFixture)
    {
        var op = effect["op"]?.GetValue<string>() ?? "";
        var target = effect["target"]?.ToString();
        if (!manifest.Targets.Contains(App) || !manifest.Permissions.Contains(op)) throw new InvalidDataException("DENIED");
        var allowed = op switch
        {
            "device.info" or "timer" => true,
            "ui.read" or "ui.wait" => target == "page",
            "ui.tap" => allowFixture && target == "nextPage",
            _ => false
        };
        if (!allowed) throw new InvalidDataException("UNSUPPORTED_OR_OBSERVE");
    }
}
