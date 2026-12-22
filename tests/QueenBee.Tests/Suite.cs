using Microsoft.Data.Sqlite;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using QueenBee.Agent;
using QueenBee.Contracts;
using QueenBee.Domain;
using QueenBee.Drivers;
using QueenBee.Scripting;
using QueenBee.Storage;
using Xunit;

namespace QueenBee.Tests;

public partial class Suite : IDisposable
{
    static readonly string Root = Path.GetFullPath("../../../../../", AppContext.BaseDirectory);
    static string FileAt(string path) => Path.Combine(Root, path);
    static string Exe => FileAt("src/QueenBee.Runtime.Worker/bin/" + new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name + "/net10.0/QueenBee.Runtime.Worker" + (OperatingSystem.IsWindows() ? ".exe" : ""));
    readonly string tmp = Directory.CreateTempSubdirectory("蜂 群").FullName;
    static readonly byte[] Flow = Package.Pack(FileAt("samples/PageFlow"));
    static Package P => Package.Verify(Flow, true, "");
    public void Dispose() => Directory.Delete(tmp, true);
    static JsonObject J(string s) => JsonNode.Parse(s)!.AsObject();
    static object Result(string id, object? value = null, bool ok = true) => new { type = "result", effectId = id, value, ok };
    static readonly object Start = new { type = "start" };

    sealed class Instance(int max) : IAsyncDisposable
    {
        public Worker Worker = new(Exe);
        public JsonNode? State;
        public async Task<Step> Send(object evt)
        {
            var r = await Worker.Next(evt, State, new JsonObject { { "maxPages", max } }, default);
            State = r.State; Assert.True(r.Effects.Length <= 1); return r;
        }
        public async Task<Step> Begin()
        {
            await Worker.Start(P.Source, default); return await Send(Start);
        }
        public ValueTask DisposeAsync() => Worker.DisposeAsync();
    }
    [Fact]
    public async Task IndependentProcessesDuplicateEventsAndLimit()
    {
        await using var a = new Instance(4); await using var b = new Instance(2);
        Assert.Equal("ui.read", (await a.Begin()).Effects.Single()["op"]!.ToString());
        await b.Begin(); Assert.NotEqual(a.Worker.Pid, b.Worker.Pid);
        Assert.Equal("nextPage", (await a.Send(Result("read", 2))).Effects.Single()["target"]!.ToString());
        Assert.Equal("atLimit", (await b.Send(Result("read", 2))).State!["reason"]!.ToString());
        Assert.Empty((await a.Send(Start)).Effects); Assert.Empty((await a.Send(Result("read", 2))).Effects);
        Assert.Equal(3, (await a.Send(Result("tap"))).Effects.Single()["equals"]!.GetValue<int>());
        Assert.Empty((await a.Send(Result("tap"))).Effects);
        Assert.Equal("completed", (await a.Send(Result("verify", 3))).Status);
        Assert.Empty((await a.Send(Start)).Effects);
    }
    [Theory]
    [InlineData("deviceLost")]
    [InlineData("stop")]
    [InlineData("error")]
    [InlineData("mismatch")]
    public async Task LostReceiptIsUnknown(string type)
    {
        await using var i = new Instance(3); await i.Begin(); await i.Send(Result("read", 1));
        if (type == "mismatch") await i.Send(Result("tap"));
        var r = await i.Send(type switch { "error" => Result("tap", null, false), "mismatch" => Result("verify", 4), _ => new { type } });
        Assert.Equal("unknown", r.Status); Assert.Empty((await i.Send(Result("tap"))).Effects);
    }
    [Fact]
    public async Task InvalidPage()
    {
        await using var i = new Instance(3); await i.Begin(); Assert.Equal("failed", (await i.Send(Result("read", "?"))).Status);
    }
    [Theory]
    [InlineData("while(true){}")]
    [InlineData("return {state:'x'.repeat(66000),effects:[],status:'running'}")]
    [InlineData("return {state:{},effects:Array(9).fill({}),status:'running'}")]
    [InlineData("return System.IO.File.ReadAllText('x')")]
    [InlineData("return eval('1+2')")]
    [InlineData("return new Array(9000000).fill(100)")]
    public async Task WorkerRejects(string body)
    {
        await using var w = new Worker(Exe);
        await w.Start("function step(){" + body + "}", default);
        await Assert.ThrowsAnyAsync<Exception>(() => w.Next(Start, null, new(), default));
    }
    [Fact]
    public async Task CrashDoesNotStopOtherWorker()
    {
        await using var a = new Instance(2); await using var b = new Instance(2);
        await a.Begin(); await b.Begin();
        System.Diagnostics.Process.GetProcessById(a.Worker.Pid).Kill();
        await Assert.ThrowsAnyAsync<Exception>(() => a.Send(Start));
        Assert.Equal("completed", (await b.Send(Result("read", 2))).Status);
    }
    [Fact]
    public void Envelopes()
    {
        var msg = J(File.ReadAllText(FileAt("contracts/run-start.example.json")));
        var now = DateTimeOffset.Parse("2026-12-22T06:04:05Z");
        foreach (var kind in new[] { "start", "stop", "pause", "resume" }) { msg["kind"] = "run." + kind; Schema.Control(msg, now); }
        foreach (var (key, val) in J("""{"epoch":0,"issuedAt":"today","kind":"shell","payload":{"bindingId":"b","raw":"bad"}}"""))
        {
            var invalid = msg.DeepClone().AsObject(); invalid[key] = val?.DeepClone();
            Assert.Throws<InvalidDataException>(() => Schema.Control(invalid, now));
        }
        Assert.Throws<InvalidDataException>(() => Schema.Control(msg, now.AddMinutes(1)));
        msg.Remove("runId"); Assert.Throws<InvalidDataException>(() => Schema.Control(msg, now));
    }
    [Fact]
    public void ManifestAndParameters()
    {
        var m = J(File.ReadAllText(FileAt("samples/PageFlow/manifest.json")));
        foreach (var (key, val) in J("""{"entry":"../main.js","permissions":["system.exec"],"sdkMajor":8,"version":"latest"}"""))
        {
            var invalid = m.DeepClone().AsObject(); invalid[key] = val?.DeepClone();
            Assert.Throws<InvalidDataException>(() => Schema.Require(Schema.Load("manifest"), invalid));
        }
        var p = P; Assert.Equal(3, p.Freeze()["maxPages"]!.GetValue<int>());
        var schema = Json.Schema.JsonSchema.FromText(p.Parameters.ToJsonString());
        foreach (var invalid in new[] { "{}", "{\"maxPages\":1}", "{\"maxPages\":11}", "{\"maxPages\":\"3\"}" })
            Assert.Throws<InvalidDataException>(() => Schema.Require(schema, J(invalid)));
        Assert.Equal(6, p.Freeze(new() { { "maxPages", 4 } }, new() { { "maxPages", 5 } }, new() { { "maxPages", 6 } })["maxPages"]!.GetValue<int>());
        Assert.Throws<InvalidDataException>(() => Policy.Check(p.Manifest, new() { { "op", "device.info" } }, true));
        Assert.Throws<InvalidDataException>(() => Policy.Check(p.Manifest, new() { { "op", "ui.tap" }, { "target", "nextPage" } }, false));
    }
    [Fact]
    public void SignedRevokedAndTampered()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var priv = Path.Combine(tmp, "private.pem"); var pub = Path.Combine(tmp, "team.pem");
        File.WriteAllText(priv, key.ExportPkcs8PrivateKeyPem()); File.WriteAllText(pub, key.ExportSubjectPublicKeyInfoPem());
        var signed = Package.Pack(FileAt("samples/PageFlow"), priv, "team");
        Assert.Equal("team", Package.Verify(signed, false, tmp).Publisher);
        Assert.Throws<InvalidDataException>(() => Package.Verify(Flow, false, tmp));
        var index = signed.AsSpan().IndexOf("function step"u8);
        var bad = signed.ToArray(); bad[index] ^= 1;
        Assert.Throws<InvalidDataException>(() => Package.Verify(bad, false, tmp));
        File.Delete(pub); Assert.Throws<InvalidDataException>(() => Package.Verify(signed, false, tmp));
    }
    [Theory]
    [InlineData("../oops")]
    [InlineData("MAIN.JS")]
    [InlineData("assets/aux.png")]
    [InlineData("assets/x.dll")]
    [InlineData("assets/bomb.txt")]
    [InlineData("modules/link.js")]
    public void InvalidZip(string path)
    {
        using var data = new MemoryStream(); data.Write(Flow); data.Position = 0;
        using (var zip = new ZipArchive(data, ZipArchiveMode.Update, true))
        {
            var e = zip.CreateEntry(path);
            if (path.Contains("link")) e.ExternalAttributes = unchecked((int)0xa0000000);
            if (path.Contains("bomb")) { using var s = e.Open(); s.Write(new byte[1024 * 1024]); }
        }
        Assert.Throws<InvalidDataException>(() => Package.Verify(data.ToArray(), true, tmp));
    }
    [Fact]
    public void SqlBaseline()
    {
        using var db = new SqliteConnection("Data Source=:memory:"); db.Open();
        void RunSql(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        void Block(string sql) => Assert.Equal(19, Assert.Throws<SqliteException>(() => RunSql(sql)).SqliteErrorCode);
        RunSql(File.ReadAllText(FileAt("storage/baseline.sql")));
        RunSql("""
          INSERT INTO device VALUES('d','a',1,'Demo');
          INSERT INTO package VALUES('p','1.0.0','hash');
          INSERT INTO binding VALUES('b','d','p','1.0.0','hash','{}');
          INSERT INTO run VALUES('r','d','b',1,1,'RUNNING');
          INSERT INTO command_receipt VALUES('c','hash','d',1,1);
          INSERT INTO action VALUES('x','r','d',1,'tap','QUEUED',NULL);
          """);
        Block("INSERT INTO run VALUES('r2','d','b',1,1,'RUNNING')");
        Block("INSERT INTO command_receipt VALUES('c','hash','d',1,2)");
        Block("INSERT INTO command_receipt VALUES('c2','hash','d',1,1)");
        Block("INSERT INTO action VALUES('x2','r','d',1,'tap','QUEUED',NULL)");
        Block("UPDATE action SET stage='DISPATCHING'");
        foreach (var stage in new[] { "PRECHECKED", "DISPATCHING", "UNKNOWN" }) RunSql($"UPDATE action SET stage='{stage}'");
        foreach (var stage in new[] { "EXPIRED", "DISPATCHING", "CONFIRMED" }) Block($"UPDATE action SET stage='{stage}'");
        RunSql("INSERT INTO action VALUES('y','r','d',1,'tap2','QUEUED',NULL); UPDATE action SET stage='PRECHECKED' WHERE action_id='y'");
        Block("UPDATE action SET stage='DISPATCHING' WHERE action_id='y'");
        RunSql("UPDATE action SET stage='CONFIRMED',evidence_ref='ev1' WHERE action_id='x';UPDATE device SET epoch=2");
        Block("UPDATE action SET stage='DISPATCHING' WHERE action_id='y'");
        RunSql("INSERT INTO audit_event VALUES('e','x','2026-12-22T00:00:00Z','confirmed',NULL)");
        Block("DELETE FROM audit_event");
        using var c = db.CreateCommand(); c.CommandText = "PRAGMA integrity_check"; Assert.Equal("ok", c.ExecuteScalar());
        c.CommandText = "PRAGMA foreign_key_check"; Assert.Null(c.ExecuteScalar());
    }
    [Fact]
    public void PersistenceAndRecovery()
    {
        var path = Path.Combine(tmp, "蜂.db"); var p = P; Binding b;
        using (var store = new Store(path))
        {
            store.Register("d");
            for (int i = 0; i < 2; i++) store.Install(p.Manifest, p.Digest, p.Publisher, p.Parameters, Flow);
            Assert.Throws<InvalidOperationException>(() => store.Install(p.Manifest, "other", p.Publisher, p.Parameters, Flow));
            b = store.Find(store.Bind("d", p.Manifest, p.Digest, p.Freeze()));
            var r = store.Start(b, true);
            Assert.Throws<InvalidOperationException>(() => store.Start(b, true));
            Assert.Throws<InvalidOperationException>(() => store.Uninstall(p.Digest));
            store.Dispatch(r, "tap");
        }
        using var again = new Store(path);
        Assert.True(again.Unknown("d"));
        Assert.Throws<InvalidOperationException>(() => again.Start(b, true));
        Assert.Equal("AWAITING_REVIEW", again.Report()[0]!["stage"]!.ToString());
    }
    static Phone Phone(int i) => new("test" + i, i, "iPhoneTest", "18.1", true, true, true, "t" + i, true, true);
    [Fact]
    public async Task WindowsAndPortIsolation()
    {
        var driver = new AppiumDriver(new WindowsHost());
        Assert.Equal("UNSUPPORTED", (await driver.ProbeAsync(Phone(1) with { Ios = "17.6" }, default)).Status);
        var leases = Enumerable.Range(0, 100).Select(_ => new PortLease()).ToArray();
        try
        {
            Assert.Equal(200, leases.SelectMany(x => new[] { x.Wda, x.Mjpeg }).Distinct().Count());
            var spec = new SessionSpec(Phone(1), Policy.App, "team.wda");
            var caps = AppiumDriver.Caps(spec, leases[0], true);
            Assert.True((bool)caps["appium:usePreinstalledWDA"]);
            Assert.False(caps.ContainsKey("appium:usePrebuiltWDA"));
            Assert.Throws<InvalidOperationException>(() => AppiumDriver.Caps(spec with { Build = true }, leases[0], true));
        }
        finally { foreach (var lease in leases) lease.Dispose(); }
    }
}
