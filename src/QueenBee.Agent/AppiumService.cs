using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using QueenBee.Drivers;
namespace QueenBee.Agent;

// Own only the server launched here. The privileged tunnel is operator-managed.
public sealed class AppiumService(string tools) : IHostedService, IDisposable
{
    Process? server;
    public bool Running => server is { HasExited: false };
    public async Task StartAsync(CancellationToken ct)
    {
        try
        {
            var index = Path.Combine(tools, "node_modules", "appium", "index.js");
            if (!File.Exists(index)) return;
            using (var listener = new TcpListener(IPAddress.Loopback, 4723)) { listener.Start(); }
            var info = new ProcessStartInfo(LocalNode.Executable(tools))
            {
                WorkingDirectory = tools,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            LocalNode.Configure(info);
            foreach (var arg in new[] { index, "--address", "127.0.0.1", "--port", "4723", "--log-level", "error" }) info.ArgumentList.Add(arg);
            server = Process.Start(info)!;
            server.BeginErrorReadLine(); server.BeginOutputReadLine();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(8000);
            while (Running && !limit.IsCancellationRequested)
            {
                using var probe = new TcpClient();
                try { await probe.ConnectAsync(IPAddress.Loopback, 4723, limit.Token); break; }
                catch (SocketException) { await Task.Delay(100, limit.Token); }
            }
        }
        catch (Exception ex) { Console.Error.WriteLine("Appium startup: " + ex.GetType().Name); }

    }
    public async Task StopAsync(CancellationToken ct)
    {
        if (server is { HasExited: false }) { server.Kill(true); await server.WaitForExitAsync(ct); }
    }
    public void Dispose() => server?.Dispose();
}
