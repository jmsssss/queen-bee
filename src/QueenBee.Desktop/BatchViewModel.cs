using System.ComponentModel;
using System.Text.Json.Nodes;
using QueenBee.Contracts;
namespace QueenBee.Desktop;

public record PlanRow(string Device, string Parameters, string Sources, string Status);

public sealed class BatchViewModel(MainViewModel host, ScriptRow script, string[] selected, JsonObject form, bool queue) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    void Notify() => PropertyChanged?.Invoke(this, new(null));
    const string SelectionLabel = "（主窗口所选设备）";
    const string DefaultLabel = "（使用脚本默认值）";
    public string Selection => $"主窗口已选 {selected.Length} 台";
    public string ScriptTitle => $"{script.Name}   {script.Version}";
    public string FormDetail => Display(form);
    public string[] Groups { get; private set; } = [SelectionLabel];
    public string[] Templates { get; private set; } = [DefaultLabel];
    public string[] Members { get; private set; } = [.. selected];
    public PlanRow[] Rows { get; private set; } = [];
    public bool Empty => Rows.Length == 0;
    public string Hint => Members.Length == 0 ? "尚未选择设备，仍可保存脚本参数模板" : "请刷新预览，核对每台设备的参数与状态";
    public string NewGroup { get; set; } = "";
    public string NewTemplate { get; set; } = "";
    public string Notice { get; private set; } = "保存挂载不会执行手机操作。运行前请核对目标设备及参数。";
    public bool Available { get; private set; } = true;
    public bool CanBind => Available && preview != null;
    public bool HasGroup => group != SelectionLabel;
    public bool HasTemplate => template != DefaultLabel;
    public bool CanOverride => member != null;
    public bool HasOverride => member != null && overrides.ContainsKey(member);
    public string TemplateDetail => templates.TryGetValue(template, out var v) ? Display(v) : "选择现有模板，或用当前表单创建模板。";
    public string OverrideDetail => HasOverride ? Display(overrides[member!]) : "未设置单机覆盖";
    public string SubmitLabel => Enqueue ? "挂载并加入队列" : "挂载并运行";
    readonly Dictionary<string, string[]> groups = [];
    readonly Dictionary<string, JsonObject> templates = [], overrides = [];
    string group = SelectionLabel, template = DefaultLabel;
    string? preview, member = selected.FirstOrDefault();
    bool readyOnly, enqueue = queue, apply;
    int stopGeneration;
    public string Group
    {
        get => group; set
        {
            if (value == null || group == value) return;
            group = value; Members = groups.GetValueOrDefault(group) ?? selected;
            member = Members.FirstOrDefault(); Invalidate();
        }
    }
    public string Template { get => template; set { if (value != null && template != value) { template = value; Invalidate(); } } }
    public string? Member { get => member; set { if (value != member) { member = value; Notify(); } } }
    public bool ReadyOnly { get => readyOnly; set { if (readyOnly != value) { readyOnly = value; Invalidate(); } } }
    public bool Enqueue { get => enqueue; set { if (enqueue != value) { enqueue = value; Invalidate(); } } }
    public bool ApplyForm { get => apply; set { if (apply != value) { apply = value; Invalidate(); } } }

    static string Display(JsonObject v) => v.Count == 0 ? "无参数" : string.Join("   ", v.Select(x => $"{x.Key} = {x.Value}"));
    static string Sources(JsonObject v) => string.Join("   ", v.Select(x => x.Key + " · " + (x.Value?.ToString() switch
    {
        "template" => "模板",
        "request" => "本次表单",
        "device" => "单机覆盖",
        _ => "默认值"
    })));
    void Invalidate() { preview = null; Rows = []; Notice = "请刷新预览后再保存挂载。"; Notify(); }
    async Task<JsonNode> Call(params string[] args)
    {
        var reply = await host.Send(args);
        if (reply.Code != 0) throw new InvalidOperationException(reply.Message);
        return reply.Data!;
    }
    public async Task Handle(Func<Task> operation)
    {
        if (!Available) return;
        Available = false; Notify();
        try { await operation(); }
        catch (Exception ex)
        {
            preview = null;
            Notice = ex.Message switch
            {
                "PREVIEW_CHANGED" or "PREVIEW_EXPIRED" => "预览已过期或设备状态变动，请重新预览。",
                "CONFIG_EXISTS" or "GROUP_EXISTS" => "名称已存在，请换一个名称。",
                "INVALID_NAME" or "OPTION_VALUE" => "请填写有效名称，可用汉字、字母、数字与空格。",
                "SCHEMA_REJECTED" => "参数未通过脚本校验，请检查主窗口表单。",
                _ => "未完成    " + ex.Message
            };
        }
        finally { Available = true; Notify(); }
    }
    public async Task Reload()
    {
        groups.Clear(); templates.Clear(); overrides.Clear();
        foreach (var row in (await Call("group", "list")).AsArray())
        {
            groups[row!["name"]!.ToString()] = row["devices"]!.AsArray().Select(x => x!.ToString()).ToArray();
        }
        foreach (var row in (await Call("template", "list", "--digest", script.Digest)).AsArray())
            templates[row!["name"]!.ToString()] = row["parameters"]!.AsObject();
        foreach (var row in (await Call("override", "list", "--digest", script.Digest)).AsArray())
            overrides[row!["deviceId"]!.ToString()] = row["parameters"]!.AsObject();
        Groups = [SelectionLabel, .. groups.Keys]; Templates = [DefaultLabel, .. templates.Keys];
        if (!groups.ContainsKey(group)) group = SelectionLabel;
        if (!templates.ContainsKey(template)) template = DefaultLabel;
        Members = groups.GetValueOrDefault(group) ?? selected;
        if (!Members.Contains(member)) member = Members.FirstOrDefault();
        Notify();
    }
    public async Task Change(string kind, bool delete)
    {
        Invalidate();
        var key = kind switch { "group" => delete ? group : NewGroup.Trim(), "template" => delete ? template : NewTemplate.Trim(), _ => member ?? "" };
        if (key.Length == 0 || key == SelectionLabel || key == DefaultLabel) throw new InvalidOperationException("INVALID_NAME");
        var args = new List<string> { kind, delete ? "delete" : "save", kind == "override" ? "--device" : "--name", key };
        if (kind != "group") args.AddRange(["--digest", script.Digest]);
        if (!delete)
        {
            if (kind == "group")
            {
                if (selected.Length == 0) { Notice = "请先在主窗口选择设备。"; return; }
                args.AddRange(["--devices", string.Join(',', selected)]);
            }
            else args.AddRange(["--params", form.ToJsonString()]);
            if (kind == "override" && HasOverride) args.Add("--replace");
        }
        await Call(args.ToArray());
        if (!delete && kind == "group") { group = key; NewGroup = ""; }
        if (!delete && kind == "template") { template = key; NewTemplate = ""; }
        await Reload();
        Notice = delete ? "已移除配置，既有挂载保持不变。" : "已保存配置，既有挂载保持不变。";
    }
    public async Task Preview()
    {
        Invalidate();
        var generation = stopGeneration;
        if (Members.Length == 0) { Notice = "请选择主窗口中的设备或已保存分组。"; return; }
        var args = new List<string> { "batch", "preview", "--digest", script.Digest, "--policy", ReadyOnly ? "ready" : "all" };
        if (HasGroup) args.AddRange(["--group", group]); else args.AddRange(["--devices", string.Join(',', selected)]);
        if (HasTemplate) args.AddRange(["--template", template]);
        if (ApplyForm) args.AddRange(["--params", form.ToJsonString()]);
        if (Enqueue) args.Add("--enqueue");
        var result = await Call(args.ToArray());
        if (generation != stopGeneration) return;
        Rows = result["rows"]!.AsArray().Select(r => new PlanRow(r!["deviceId"]!.ToString(), Display(r["parameters"]!.AsObject()),
            Sources(r["sources"]!.AsObject()), r["issue"]?.ToString() ?? "就绪")).ToArray();
        preview = result["previewId"]?.ToString();
        Notice = $"共 {Rows.Length} 台，就绪 {result["ready"]} 台。" + (preview == null ? "当前策略不可提交。" : "请在 60 秒内确认。提交时将重新检查设备状态。");
    }
    public async Task Bind(bool run)
    {
        if (preview == null) return;
        var token = preview; preview = null;
        var generation = stopGeneration;
        var saved = await Call("batch", "bind", "--preview", token);
        var bindings = saved["bindings"]!.AsArray();
        int accepted = 0;
        if (run) foreach (var row in bindings)
        {
            if (generation != stopGeneration) break;
            var result = await host.SubmitBinding(row!["deviceId"]!.ToString(), row["bindingId"]!.ToString(), Enqueue);
            if (result) accepted++;
        }
        Notice = $"已保存 {bindings.Count} 个挂载，跳过 {saved["skipped"]} 台。" + (run ? $"已受理 {accepted} 项，请查看主窗口任务记录。" : "未启动任务。");
        host.Write(Notice + " 批次 " + saved["batchId"]);
        await host.Report();
    }
    public async Task Halt()
    {
        stopGeneration++; Invalidate();
        var reply = await host.Send("halt");
        Notice = reply.Code == 0 ? "本机已锁定，请核对任务停止状态。" : "未确认停机，请检查本机 Agent。";
        Notify();
    }
}
