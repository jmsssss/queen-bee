using QueenBee.Scripting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QueenBee.Agent;
using QueenBee.Contracts;
using QueenBee.Drivers;
using QueenBee.Storage;
using System.IO.Pipes;
using System.Text.Json;

if (args.FirstOrDefault() == "--inspect-db")
{
    try
    {
        if (args.Length > 2) throw new ArgumentException("USAGE");
        var file = args.Length == 2 ? args[1] : Path.Combine(Wire.Home, "queenbee.db");
        Console.WriteLine(JsonSerializer.Serialize(Reply.Ok(Store.InspectReadOnly(file)), Wire.Json));
    }
    catch (Exception ex)
    {
        Console.WriteLine(JsonSerializer.Serialize(new Reply(3, Errors.Safe(ex)), Wire.Json));
        Environment.ExitCode = 3;
    }
    return;
}
Directory.CreateDirectory(Wire.Home);
using var single = new FileStream(Path.Combine(Wire.Home, "agent.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
var builder = Host.CreateApplicationBuilder(args);
IHostPlatform platform = OperatingSystem.IsWindows() ? new WindowsHost() : OperatingSystem.IsMacOS() ? new Mac() : throw new PlatformNotSupportedException();
var tools = LocalNode.DirectoryPath;
var managed = args.Contains("--appium") ? new AppiumService(tools) : null;
var worker = Worker.DefaultExecutable;
Store database;
try { database = new Store(Path.Combine(Wire.Home, "queenbee.db")); }
catch (Exception ex)
{
    Console.Error.WriteLine($"DATABASE_OPEN_FAILED {Errors.Safe(ex)}. Read-only check: QueenBee.Agent --inspect-db [backup-file]");
    Environment.ExitCode = 3;
    return;
}
using var store = database;
builder.Services.AddSingleton(new Coordinator(store, new Usb(tools), new AppiumDriver(platform, available: managed == null ? null : () => managed.Running), platform, () => new Worker(worker),
    args.Contains("--dev"), args.Contains("--fixture")));
if (managed != null) builder.Services.AddHostedService(_ => managed);
builder.Services.AddSingleton(new CommandJournal(Path.Combine(Wire.Home, "logs")));
builder.Services.AddHostedService<Listener>();
await builder.Build().RunAsync();

sealed class Listener(Coordinator agent, IHostApplicationLifetime host, CommandJournal journal) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var monitor = agent.Monitor(stoppingToken);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var pipe = new NamedPipeServerStream(Wire.Pipe, PipeDirection.InOut, -1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                try { await pipe.WaitForConnectionAsync(stoppingToken); }
                catch { pipe.Dispose(); throw; }
                _ = Serve(pipe, stoppingToken);
            }
        }
        finally { await agent.Drain(); try { await monitor; } catch (OperationCanceledException) { } }
    }
    async Task Serve(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using var owned = pipe;
        try
        {
            using var reader = new StreamReader(pipe, leaveOpen: true);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            Reply reply;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            string? verb = null;
            bool exit = false;
            try
            {
                var line = await reader.ReadLineAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                var args = JsonSerializer.Deserialize<string[]>(line!, Wire.Json)!;
                verb = args.FirstOrDefault();
                if (args is ["ping"])
                {
                    reply = Reply.Ok(new { pid = Environment.ProcessId });
                }
                else if (args is ["desktop-exit", var nonce] && nonce.Length == 32 && nonce == Environment.GetEnvironmentVariable("QB_DESKTOP_OWNER"))
                {
                    await agent.Drain();
                    reply = Reply.Ok(new { stopped = true }); exit = true;
                }
                else if (args.FirstOrDefault() == "recover")
                {
                    using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var disconnected = reader.ReadLineAsync(lifetime.Token).AsTask();
                    var job = agent.Recover(args, lifetime.Token,
                        step => writer.WriteLineAsync(JsonSerializer.Serialize(step, Wire.Json)));
                    if (await Task.WhenAny(job, disconnected) == disconnected) lifetime.Cancel();
                    reply = await job;
                    lifetime.Cancel();
                }
                else reply = await agent.Handle(args, ct);
            }
            catch (Exception ex) { reply = new(ex is InvalidDataException or ArgumentException or JsonException ? 2 : 4, Errors.Safe(ex)); }
            journal.Record(verb, reply.Code, timer.ElapsedMilliseconds);
            await writer.WriteLineAsync(JsonSerializer.Serialize(reply, Wire.Json));
            if (exit) host.StopApplication();
        }
        catch (IOException) { }
    }
}
