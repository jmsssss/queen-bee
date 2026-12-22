using System.Text.Json;
using QueenBee.Contracts;
using QueenBee.Scripting;
using System.Text.Encodings.Web;

string? Opt(string key)
{
    var i = Array.IndexOf(args, "--" + key);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
int Print(Reply r)
{
    Console.WriteLine(JsonSerializer.Serialize(r, new JsonSerializerOptions(Wire.Json) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    return r.Code;
}
try
{
    if (args.Length == 0 || args.Contains("--help"))
    {
        Console.WriteLine("""
        Queen Bee · nx doctor|devices|report [--json]
        nx script pack DIR [--out FILE] [--key PEM --publisher ID]
        nx script replay FILE --scenario JSON_FILE [--dev]
        nx script validate FILE [--dev] | script install FILE | script list | script uninstall --digest SHA256
        nx session --device ID | recover --device ID [--case usb|reboot|tunnel] [--seconds 240]
        nx group list | group save --name NAME --devices ID,ID [--replace] | group delete --name NAME
        Parameters: --params JSON or --params-file PATH (UTF-8 JSON)
        nx template list|save|delete --digest SHA256 [--name NAME] [--params JSON] [--replace]
        nx override list|save|delete --digest SHA256 [--device ID] [--params JSON] [--replace]
        nx batch preview --digest SHA256 (--group NAME | --devices ID,ID) [--template NAME] [--params JSON] [--policy all|ready] [--enqueue]
        nx batch bind --preview ID | bindings [--batch ID] [--device ID]
        nx bind --device ID --digest SHA256 [--params JSON]
        nx run --binding ID [--enqueue [--wait-seconds 120]]
        nx queue [--device ID] | dequeue --run ID | report [--device ID]
        nx review --run ID --outcome CONFIRMED|REJECTED --evidence REF  (fixture only)
        nx pause|resume|stop --run ID | halt | reset
        """);
        return args.Length == 0 ? 2 : 0;
    }
    if (args[0] is "batch" or "template" or "override" or "bind" && Array.IndexOf(args, "--params-file") is var fileIndex && fileIndex >= 0)
    {
        if (fileIndex + 1 >= args.Length || args.Contains("--params") || args.Count(x => x == "--params-file") != 1)
            return Print(new(2, "PARAMS_OPTIONS"));
        var fileName = args[fileIndex + 1];
        if (new FileInfo(fileName).Length > 65536) return Print(new(2, "PARAMETER_LIMIT"));
        var parameters = JsonSerializer.Deserialize<System.Text.Json.Nodes.JsonObject>(File.ReadAllText(fileName), Wire.Json)
            ?? throw new InvalidDataException("PARAMETERS");
        args[fileIndex] = "--params";
        args[fileIndex + 1] = parameters.ToJsonString();
    }
    if (args is ["script", "pack", var dir, ..])
    {
        var path = Opt("out") ?? new DirectoryInfo(dir).Name + ".nxscript";
        var bytes = Package.Pack(dir, Opt("key"), Opt("publisher"));
        Package.Verify(bytes, true, Path.Combine(Wire.Home, "trust"));
        using var file = new FileStream(path, FileMode.CreateNew);
        file.Write(bytes);
        return Print(Reply.Ok(new { path, digest = Wire.Hash(bytes) }));
    }
    if (args is ["script", "replay", var input, ..])
    {
        var p = Package.Verify(Package.Read(input), args.Contains("--dev"), Path.Combine(Wire.Home, "trust"));
        var scenario = Replay.Load(Opt("scenario") ?? throw new ArgumentException());
        await using var worker = new Worker(Worker.DefaultExecutable);
        return Print(await Replay.Run(p, scenario, worker, CancellationToken.None));
    }
    if (args is ["script", "validate", var source, ..])
    {
        var p = Package.Verify(Package.Read(source), args.Contains("--dev"), Path.Combine(Wire.Home, "trust"));
        return Print(Reply.Ok(new { p.Manifest, p.Publisher, p.Digest, p.Parameters }));
    }
    if (args is ["script", "install", _, ..]) args[2] = Path.GetFullPath(args[2]);
    if (args[0] == "recover")
        return Print(await Wire.Request(args, step =>
        {
            Print(step);
            if (step.Message == "LIVE_SESSION") Console.Error.WriteLine("只读会话保持中。现在执行指定断开操作，看到 OFFLINE 或 TUNNEL_LOST 后恢复连接并解锁。");
        }));
    return Print(await Wire.Call(args));
}
catch (Exception ex)
{
    return Print(new(ex is IOException ? 3 : 2,
       ex is InvalidDataException && ex.Message.All(c => char.IsAsciiLetterUpper(c) || c == '_') ? ex.Message : ex.GetType().Name));
}
