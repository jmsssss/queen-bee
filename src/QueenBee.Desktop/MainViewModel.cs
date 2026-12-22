using QueenBee.Contracts;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.ComponentModel;
using System.Collections.ObjectModel;

namespace QueenBee.Desktop;

public record ScriptRow(string Name, string Version, string Digest, string Details, JsonObject Fields)
{
    public override string ToString() => Name + "   " + Version;
}
public record RunRow(string Id, string Time, string Device, string Script, string Stage, string Action);
public sealed class MainViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? FormChanged;
    void Changed(params string[] names) { foreach (var key in names) PropertyChanged?.Invoke(this, new(key)); }
    public ObservableCollection<ScriptRow> Packages { get; } = [];
    DeviceView[] all = [];
    public DeviceView[] Devices { get; private set; } = [];
    public RunRow[] Runs { get; private set; } = [];
    RunRow? selectedRun;
    public RunRow? SelectedRun { get => selectedRun; set { if (selectedRun == value) return; selectedRun = value; Changed(nameof(SelectedRun), nameof(CanWithdraw)); } }
    public bool CanWithdraw => SelectedRun?.Stage == "QUEUED";
    public string QueueSummary => $"运行 {Runs.Count(r => r.Stage == "RUNNING")}     暂停 {Runs.Count(r => r.Stage == "PAUSED")}     排队 {Runs.Count(r => r.Stage == "QUEUED")}     待核对 {Runs.Count(r => r.Stage == "AWAITING_REVIEW")}";
    public const string AllGroups = "（全部设备）";
    public string[] GroupNames { get; private set; } = [AllGroups];
    Dictionary<string, HashSet<string>> members = [];
    string groupFilter = AllGroups;
    public string GroupFilter { get => groupFilter; set { if (value == null || value == groupFilter) return; groupFilter = value; Filter(); Changed(nameof(GroupFilter)); } }
    public async Task RefreshGroups()
    {
        var result = await Send("group", "list");
        if (result.Code != 0) return;
        members = result.Data!.AsArray().ToDictionary(x => x!["name"]!.ToString(),
             x => x!["devices"]!.AsArray().Select(id => id!.ToString()).ToHashSet());
        GroupNames = [AllGroups, .. members.Keys];
        if (!members.ContainsKey(groupFilter)) groupFilter = AllGroups;
        Changed(nameof(GroupNames), nameof(GroupFilter)); Filter();
    }
    string search = "";
    public string Search { get => search; set { search = value ?? ""; Filter(); } }
    public bool Empty => Devices.Length == 0;
    public string EmptyTitle => groupFilter != AllGroups && online ? "当前分组无匹配的在线设备" : all.Length > 0 ? "没有匹配的设备" : !online ? "设备列表不可用" : "未检测到 USB 设备";
    public string EmptyHelp => groupFilter != AllGroups && online ? "请检查分组、搜索条件和 USB 连接。" : all.Length > 0 ? "请修改搜索条件" : !online ? "检查本机 Agent 和 USB 驱动后刷新" : "连接并解锁 iPhone，然后在手机上信任这台电脑。";
    public bool HasIssues => Issues.Length != 0;
    public string Issues { get; private set; } = "";
    bool online;
    public string CountText => online ? $"USB 设备   ({all.Length})" : "USB 设备   —";
    public JsonNode? Diagnostics { get; private set; }
    public string Status { get; private set; } = "正在连接本机 Agent…";
    public string Log { get; private set; } = "";
    public string Versions { get; private set; } = "检测中…";
    DeviceView? device;
    public DeviceView? SelectedDevice { get => device; set { device = value; Changed(nameof(DeviceSummary)); } }
    static string YesNo(bool? b) => b switch { true => "是", false => "否", _ => "未知" };
    public string DeviceSummary => device == null ? "未选择设备" :
        $"{device.Id}\n{device.Model}  ·  iOS {device.Ios}\n开发者模式 {YesNo(device.DeveloperMode)}   WDA {YesNo(device.WdaInstalled)}\nFixture {YesNo(device.FixtureInstalled)}   隧道 {YesNo(device.Tunnel)}\n{device.Status}   {device.Issue}";
    ScriptRow? package;
    public ScriptRow? SelectedPackage { get => package; set { if (package == value) return; package = value; Changed(nameof(SelectedPackage), nameof(PackageDetails)); FormChanged?.Invoke(); } }
    public string PackageDetails => package?.Details ?? "支持导入独立版本的脚本包。";
    void Filter()
    {
        var filtered = members.TryGetValue(groupFilter, out var group) ? all.Where(v => group.Contains(v.Id)).ToArray() : all;
        Devices = DeviceView.Filter(filtered, search);
        Changed(nameof(Devices), nameof(Empty), nameof(EmptyTitle), nameof(EmptyHelp), nameof(CountText));
    }
    public void Write(string line)
    {
        Log = string.Join('\n', ($"{DateTime.Now:HH:mm:ss}    {line}\n" + Log).Split('\n').Take(80));
        Changed(nameof(Log));
    }
    public async Task<Reply> Send(params string[] args)
    {
        try { return await Wire.Call(args); } catch { return new(3, "AGENT_OFFLINE"); }
    }
    public async Task Poll()
    {
        var r = await Send("devices");
        var rows = r.Data?["devices"]?.Deserialize<DeviceView[]>(Wire.Json) ?? [];
        if (online != (r.Code == 0) || !rows.SequenceEqual(all) || Diagnostics?["server"] == null)
        {
            await Refresh(true);
        }
        else await Report();
    }
    public async Task Refresh(bool preserveForm = false)
    {
        var result = await Send("doctor");
        var d = Diagnostics = result.Data;
        online = d != null && d["node"] != null;
        all = d?["devices"]?.Deserialize<DeviceView[]>(Wire.Json) ?? [];
        Status = d == null ? "Agent 未连接   ·   请启动 QueenBee.Agent" : $"Agent 已连接     |     USB  {all.Length}     |     Appium  {d["server"]?.ToString() ?? "离线"}     |     {d["mode"]}     |     {d["os"]}  {d["arch"]}";
        Versions = d == null ? "未连接" : $".NET      {d["dotnet"]}\nNode     {d["node"]}\nAppium   {d["appium"]}\nXCUITest   {d["xcuitest"]}\nWDA 源码   {d["wdaSource"]}";
        Issues = d == null ? result.Message : string.Join("  ·  ", d["issues"]!.AsArray().Select(i => i!.ToString()));
        Changed(nameof(Status), nameof(Versions), nameof(Issues), nameof(HasIssues)); Filter();
        Write(d == null ? result.Message : $"环境检测    {d["os"]}    ·    有线连接 {all.Length} 台");
        if (preserveForm && Packages.Count > 0) { await Report(); return; }
        if (d != null) await RefreshGroups();
        var keep = package?.Digest;
        var scripts = await Send("script", "list");
        Packages.Clear();
        foreach (var s in scripts.Data?.AsArray() ?? [])
        {
            var m = JsonSerializer.Deserialize<Manifest>(s!["manifest"]!.ToString(), Wire.Json)!;
            Packages.Add(new(m.Name, m.Version, s["digest"]!.ToString(),
                $"{s["publisher"]}  ·  {m.Id}\n目标    {string.Join(", ", m.Targets)}\n权限    {string.Join(", ", m.Permissions)}",
                JsonNode.Parse(s["schema"]!.ToString())!["properties"]!.AsObject()));
        }
        SelectedPackage = Packages.FirstOrDefault(p => p.Digest == keep) ?? Packages.FirstOrDefault();
        await Report();
    }
    public async Task Report()
    {
        var r = await Send("report");
        if (r.Code != 0) return;
        var rows = r.Data!.AsArray().Select(x =>
        {
            string F(string key) => x![key]?.ToString() ?? "";
            return new RunRow(F("runId"), F("utc").Split('.')[0].Replace("T", " "), F("deviceId"), F("script") + " " + F("version"), F("stage"), F("stage") == "QUEUED" ? "至 " + F("expiresUtc").Split('.')[0].Split('T').Last() + " UTC" : F("action") + " " + F("reason"));
        }).ToArray();
        if (Runs.SequenceEqual(rows)) return;
        var selected = SelectedRun?.Id;
        Runs = rows; Changed(nameof(Runs), nameof(QueueSummary));
        SelectedRun = rows.FirstOrDefault(x => x.Id == selected);
    }
    public async Task Control(string kind)
    {
        if (SelectedRun == null) { Write("请在任务记录中选择运行实例"); return; }
        if (kind == "dequeue" && !CanWithdraw) { Write("请选择排队任务"); return; }
        if (kind != "dequeue" && CanWithdraw) { Write("请使用撤销排队，仅移除所选任务"); return; }
        await Command(kind, "--run", SelectedRun.Id);
    }
    public async Task Command(params string[] args)
    {
        var result = await Send(args);
        if (args[0] == "session" && result.Code == 0) Write($"只读会话已关闭    {result.Data!["id"]}    页码 {result.Data["page"]}");
        else Write(args[0] + "    " + result.Message);
        if (args[0] is "halt" or "reset") { await Refresh(true); return; }
        await Report();
    }
    public async Task<bool> SubmitBinding(string id, string binding, bool enqueue)
    {
        var r = enqueue ? await Send("run", "--binding", binding, "--enqueue") : await Send("run", "--binding", binding);
        Write(id + "   " + (r.Code != 0 ? r.Message : r.Data?["stage"]?.ToString() == "QUEUED" ? $"排队第 {r.Data["position"]} 项" : "已提交"));
        return r.Code == 0;
    }
    public async Task Run(IEnumerable<DeviceView> phones, string digest, string parameters, bool enqueue)
    {
        foreach (var p in phones)
        {
            var b = await Send("bind", "--device", p.Id, "--digest", digest, "--params", parameters);
            if (b.Code != 0) { Write(p.Id + "   " + b.Message); continue; }
            var binding = b.Data!["bindingId"]!.ToString();
            await SubmitBinding(p.Id, binding, enqueue);
        }
        await Report();
    }
}
