using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QueenBee.Contracts;

public record Manifest(string Id, string Name, string Version, string[] Permissions, string[] Targets, bool MultiInstance);
public record Step(JsonNode? State, JsonObject[] Effects, string Status);
public record DeviceView(string Id, string Model, string Ios, bool Paired, bool? DeveloperMode, bool Tunnel, string Status, string? Issue,
    bool? WdaInstalled = null, bool? FixtureInstalled = null, string? WdaBuild = null, string? Generation = null)
{
    public static DeviceView[] Filter(DeviceView[] devices, string search) =>
        devices.Where(d => d.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            d.Model.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            d.Ios.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
}
public record Reply(int Code, string Message, JsonNode? Data = null)
{
    public static Reply Ok(object data, string message = "OK") => new(0, message, JsonSerializer.SerializeToNode(data, Wire.Json));
}
public static class Wire
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { AllowDuplicateProperties = false };
    public static string Hash(byte[] input) => Convert.ToHexStringLower(SHA256.HashData(input));
    public static string Key(string value) => Hash(Encoding.UTF8.GetBytes(value))[..16];
    public static string Home => Path.GetFullPath(Environment.GetEnvironmentVariable("QB_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QueenBee"));
    public static string Pipe => "QueenBee-" + Key(Home);
    public static Task<Reply> Call(params string[] args) => Request(args, null);
    public static async Task<Reply> Request(string[] args, Action<Reply>? progress)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(args.FirstOrDefault() == "recover" ? 1030 : 110));
        using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(args.FirstOrDefault() == "ping" ? 250 : 2000, cts.Token); }
        catch (TimeoutException) { return new(3, "AGENT_OFFLINE · 请启动 QueenBee.Agent"); }
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(args, Json));
        while (true)
        {
            var response = JsonSerializer.Deserialize<Reply>(await reader.ReadLineAsync(cts.Token) ?? throw new IOException(), Json)!;
            if (response.Code != 100) return response;
            progress?.Invoke(response);
        }
    }
}
