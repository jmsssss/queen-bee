using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using QueenBee.Contracts;
namespace QueenBee.Drivers;

public sealed class PortLease : IDisposable
{
    static readonly HashSet<int> Used = [];
    public int Wda { get; }
    public int Mjpeg => Wda + 1000;
    public PortLease()
    {
        lock (Used)
        {
            for (int p = 18100; p < 18600; p++)
            {
                if (Used.Contains(p)) continue;
                using var a = new TcpListener(IPAddress.Loopback, p);
                using var b = new TcpListener(IPAddress.Loopback, p + 1000);
                try { a.Start(); b.Start(); } catch (SocketException) { continue; }
                Used.Add(p); Wda = p; return;
            }
        }
        throw new InvalidOperationException("NO_FREE_PORTS");
    }
    bool released;
    public void Dispose() { lock (Used) { if (!released) Used.Remove(Wda); released = true; } }
}

public sealed class AppiumDriver(IHostPlatform platform, HttpMessageHandler? handler = null, Func<bool>? available = null) : IDeviceDriver
{
    readonly HttpClient client = new(handler ?? new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:4723/"),
        Timeout = TimeSpan.FromSeconds(90)
    };
    public async Task<string?> Status(CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(2500);
            var v = await Send(HttpMethod.Get, "status", null, limit.Token);
            return v?["ready"]?.GetValue<bool>() == true ? v["build"]?["version"]?.ToString() : null;
        }
        catch { return null; }
    }
    public Task<DeviceView> ProbeAsync(Phone p, CancellationToken ct)
    {
        var known = Version.TryParse(p.Ios, out var v);
        var issue = !p.Paired ? p.Issue ?? "PAIR_OR_UNLOCK" : !known ? "IOS_VERSION_UNKNOWN" :
            platform.Windows && v!.Major < 18 ? "UNSUPPORTED_IOS" :
            !p.Model.StartsWith("iPhone") ? "UNSUPPORTED_MODEL" :
            p.Issue != null ? p.Issue :
            !p.Tunnel || string.IsNullOrEmpty(p.TunnelKey) ? "START_REMOTEXPC" :
            p.DeveloperMode == false ? "ENABLE_DEVELOPER_MODE" :
            p.DeveloperMode == null ? "DEVELOPER_MODE_UNKNOWN" : null;
        return Task.FromResult(new DeviceView(p.Id, p.Model, p.Ios, p.Paired, p.DeveloperMode, p.Tunnel,
            issue == null ? "DISCOVERED" : issue.StartsWith("UNSUPPORTED") ? "UNSUPPORTED" : "NEEDS_ATTENTION", issue, p.WdaInstalled, p.FixtureInstalled, p.WdaBuild,
            p.TunnelKey == null ? null : Wire.Key(p.UsbId + "|" + p.TunnelKey)));
    }
    public static Dictionary<string, object> Caps(SessionSpec s, PortLease ports, bool windows)
    {
        if (windows && s.Build) throw new InvalidOperationException("WINDOWS_NO_XCODE");
        var caps = new Dictionary<string, object>
        {
            ["platformName"] = "iOS",
            ["appium:automationName"] = "XCUITest",
            ["appium:udid"] = s.Phone.Udid,
            ["appium:platformVersion"] = s.Phone.Ios,
            ["appium:bundleId"] = s.Bundle,
            ["appium:noReset"] = true,
            ["appium:wdaLocalPort"] = ports.Wda,
            ["appium:mjpegServerPort"] = ports.Mjpeg,
            ["appium:newCommandTimeout"] = 90,
            ["appium:wdaStartupRetries"] = 1
        };
        if (s.Build) caps["appium:derivedDataPath"] = Path.Combine(Wire.Home, "DerivedData", s.Phone.Id);
        else caps["appium:usePreinstalledWDA"] = true;
        if (!string.IsNullOrWhiteSpace(s.WdaId)) caps["appium:updatedWDABundleId"] = s.WdaId;
        return caps;
    }
    public async Task<IDeviceSession> OpenSessionAsync(SessionSpec spec, CancellationToken ct)
    {
        if ((await ProbeAsync(spec.Phone, ct)).Issue is { } reason) throw new InvalidOperationException(reason);
        if (spec.MissingApp is { } missing) throw new InvalidOperationException(missing);
        if (await Status(ct) != "4.1.0") throw new InvalidOperationException("APPIUM_OFFLINE_OR_VERSION");
        var ports = new PortLease();
        try
        {
            var caps = Caps(spec, ports, platform.Windows);
            var v = await Send(HttpMethod.Post, "session", new { capabilities = new { alwaysMatch = caps, firstMatch = new[] { new { } } } }, ct);
            var sid = v?["sessionId"]?.GetValue<string>() ?? throw new IOException("SESSION_MISSING");
            var session = new Session(this, ports, sid, spec.Bundle);
            var actual = v?["capabilities"]?["udid"] ?? v?["capabilities"]?["appium:udid"];
            if (string.IsNullOrWhiteSpace(sid) || actual?.ToString() != spec.Phone.Udid)
            {
                await session.DisposeAsync();
                throw new IOException(actual == null ? "UDID_MISSING" : "UDID_MISMATCH");
            }
            return session;
        }
        catch { ports.Dispose(); throw; }
    }
    async Task<JsonNode?> Send(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (available?.Invoke() == false) throw new IOException("MANAGED_APPIUM_UNAVAILABLE");
        using var req = new HttpRequestMessage(method, path);
        if (body != null) req.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(req, ct);
        var val = (await response.Content.ReadFromJsonAsync<JsonNode>(ct))?["value"];
        if (!response.IsSuccessStatusCode || val is JsonObject o && o.ContainsKey("error"))
            throw new IOException("WEBDRIVER_" + (int)response.StatusCode);
        return val;
    }

    sealed class Session(AppiumDriver driver, PortLease ports, string id, string bundle) : IDeviceSession
    {
        readonly string root = "session/" + Uri.EscapeDataString(id);
        public string SessionKey => Wire.Key(id);
        string? prepared;
        int? page;
        string? orientation;
        Task<JsonNode?> Get(string path, CancellationToken ct) => driver.Send(HttpMethod.Get, root + "/" + path, null, ct);
        Task<JsonNode?> Post(string path, object data, CancellationToken ct) => driver.Send(HttpMethod.Post, root + "/" + path, data, ct);
        async Task<string> Find(string name, CancellationToken ct)
        {
            var rows = (await Post("elements", new { @using = "accessibility id", value = name }, ct))?.AsArray();
            if (rows?.Count != 1) throw new IOException("CONTROL_MISSING_OR_AMBIGUOUS");
            var key = rows[0]?["element-6066-11e4-a52e-4f735466cecf"]?.ToString() ?? throw new IOException("ELEMENT_ID");
            var path = "element/" + Uri.EscapeDataString(key);
            if ((await Get(path + "/displayed", ct))?.GetValue<bool>() != true) throw new IOException("HIDDEN");
            return path;
        }
        async Task Guard(CancellationToken ct)
        {
            var app = await Post("execute/sync", new { script = "mobile: activeAppInfo", args = Array.Empty<object>() }, ct);
            if (app?["bundleId"]?.ToString() != bundle) throw new IOException("WRONG_FOREGROUND_APP");
            var current = (await Get("orientation", ct))?.ToString() ?? throw new IOException("ORIENTATION");
            if ((orientation ??= current) != current) throw new IOException("LAYOUT_CHANGED");
            var alerts = await Post("elements", new { @using = "class name", value = "XCUIElementTypeAlert" }, ct);
            if (alerts?.AsArray().Count != 0) throw new IOException("ALERT");
        }
        public async Task<int> Read(string target, CancellationToken ct)
        {
            await Guard(ct);
            var elem = await Find(target, ct);
            var value = await Get(elem + "/attribute/label", ct);
            if (!int.TryParse(value?.ToString(), out var n) || n < 1) throw new IOException("BAD_PAGE");
            page = n; return n;
        }
        public async Task PrepareTap(string target, CancellationToken ct)
        {
            var original = page;
            if (original == null || await Read("page", ct) != original) throw new IOException("STALE_PAGE");
            var path = await Find(target, ct);
            if ((await Get(path + "/enabled", ct))?.GetValue<bool>() != true ||
               !string.Equals((await Get(path + "/attribute/hittable", ct))?.ToString(), "true", StringComparison.OrdinalIgnoreCase))
                throw new IOException("NOT_INTERACTABLE");
            prepared = path;
        }
        public async Task Tap(CancellationToken ct)
        {
            var path = prepared ?? throw new InvalidOperationException("NOT_PRECHECKED");
            prepared = null;
            await Post(path + "/click", new { }, ct);
        }
        public async Task<int> Wait(string target, int expected, int milliseconds, CancellationToken ct)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(milliseconds);
            while (true)
            {
                var n = await Read(target, limit.Token);
                if (n == expected) return n;
                await Task.Delay(120, limit.Token);
            }
        }
        public async ValueTask DisposeAsync()
        {
            using var end = new CancellationTokenSource(5000);
            try { await driver.Send(HttpMethod.Delete, root, null, end.Token); }
            finally { ports.Dispose(); }
        }
    }
}
