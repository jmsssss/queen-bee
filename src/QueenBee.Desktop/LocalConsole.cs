using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using QueenBee.Contracts;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace QueenBee.Desktop;

public partial class MainWindow
{
    readonly string nonce = Guid.NewGuid().ToString("N");
    Process? child;
    TrayIcon? tray;
    static bool Flag(string key) => Environment.GetCommandLineArgs().Contains(key);
    async Task EnsureAgent()
    {
        if (Flag("--smoke") && !Flag("--start-agent")) return;
        var exe = Path.Combine(AppContext.BaseDirectory, "QueenBee.Agent" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        if (!File.Exists(exe) || (await vm.Send("ping")).Code == 0) return;
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        start.Environment["QB_DESKTOP_OWNER"] = nonce;
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "tools", "ios", "runtime.json")))
            start.Environment.Remove("QB_IOS");
        start.ArgumentList.Add("--appium");
        if (Flag("--lab"))
        {
            start.ArgumentList.Add("--dev"); start.ArgumentList.Add("--fixture");
        }
        try
        {
            child = Process.Start(start)!;
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 12 && !child.HasExited)
            {
                var ping = await vm.Send("ping");
                if (ping.Code == 0)
                {
                    if (ping.Data?["pid"]?.GetValue<int>() == child.Id) vm.Write("已启动本机 Agent");
                    return;
                }
                await Task.Delay(100);
            }
        }
        catch (Exception ex) { vm.Write("Agent 未启动    " + ex.GetType().Name); }
        if (child is { HasExited: true, ExitCode: 3 }) vm.Write("数据库打开失败，请通过工具菜单只读检查数据库或迁移备份。");
    }
    async void InspectDatabase(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "只读检查本机数据库或迁移备份",
            FileTypeFilter = [new FilePickerFileType("Queen Bee 数据库") { Patterns = ["*.db", "*.bak"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } file) return;
        try
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "QueenBee.Agent" + (OperatingSystem.IsWindows() ? ".exe" : ""));
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            start.ArgumentList.Add("--inspect-db");
            start.ArgumentList.Add(file);
            using var proc = Process.Start(start)!;
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            var result = JsonNode.Parse(output)!;
            if (proc.ExitCode != 0) { vm.Write("无法验证数据库    " + result["message"]); return; }
            var d = result["data"]!;
            await Details("数据库只读检查", "完整性与外键检查通过", [
                $"结构版本    {d["version"]}",$"设备记录    {d["devices"]}",$"任务记录    {d["runs"]}",
                $"待确认动作    {d["uncertain"]}","","未迁移或替换数据库。恢复前保留原文件和 WAL，并人工核对待确认动作。"]);
        }
        catch (Exception ex) { vm.Write("只读检查失败    " + ex.GetType().Name); }
    }
    async Task<bool> EndOwnedAgent()
    {
        if (child is not { HasExited: false }) return true;
        var result = await vm.Send("desktop-exit", nonce);
        if (result.Code != 0) return false;
        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); return true; }
        catch (TimeoutException) { return false; }
    }
    void RestoreWindow()
    {
        Show(); WindowState = WindowState.Normal; Activate(); timer.Start();
    }
    void AddTray()
    {
        try
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(56, 60), new Vector(192, 192));
            bitmap.Render(Brand);
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default); png.Position = 0;
            Icon = new WindowIcon(png);
            var show = new NativeMenuItem("打开 Queen Bee");
            var stop = new NativeMenuItem("本机急停");
            var exit = new NativeMenuItem("退出…");
            show.Click += (_, _) => RestoreWindow();
            stop.Click += async (_, _) => { RestoreWindow(); await vm.Command("halt"); };
            exit.Click += (_, _) => { RestoreWindow(); Close(); };
            tray = new TrayIcon { Icon = Icon, ToolTipText = "Queen Bee · 本机终端", Menu = new NativeMenu { show, stop, exit }, IsVisible = true };
            tray.Clicked += (_, _) => RestoreWindow();
        }
        catch (Exception ex) { vm.Write("托盘不可用    " + ex.GetType().Name); }
    }
    async Task Details(string title, string heading, IEnumerable<string> text)
    {
        var window = new Window { Title = title, Width = 620, Height = 440, MinWidth = 480, MinHeight = 320, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new DockPanel { Margin = new Thickness(20) };
        var label = new TextBlock { Text = heading, FontWeight = FontWeight.SemiBold, FontSize = 17, Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(label, Dock.Top); panel.Children.Add(label);
        var close = new Button { Content = "关闭", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => window.Close();
        DockPanel.SetDock(close, Dock.Bottom); panel.Children.Add(close);
        panel.Children.Add(new TextBox { Text = string.Join("\n", text), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(12) });
        window.Content = panel;
        await window.ShowDialog(this);
    }
    async void Diagnose(object? sender, RoutedEventArgs e)
    {
        await vm.Refresh(true);
        var d = vm.Diagnostics;
        if (d == null) { await Details("环境诊断", "Agent 未连接", [vm.Issues]); return; }
        var rows = new List<string>{
            $"系统       {d["os"]}    {d["arch"]}       .NET {d["dotnet"]}",
            $"运行时    {d["runtime"]}     Node {d["node"]}     Appium {d["server"]??"未就绪"}",
            $"驱动       XCUITest {d["xcuitest"]}     RemoteXPC {d["remoteXpc"]}",
            $"WDA      {d["wdaSource"]}（源码）    {d["wdaMode"]}",
            $"模式       {d["mode"]}       USB 设备 {d["count"]} 台",""};
        foreach (var property in d["host"]!.AsObject()) rows.Add(property.Key + "    " + property.Value);
        rows.Add(""); rows.Add(vm.Issues.Length == 0 ? "主机预检通过，请另行验证真机会话。" : vm.Issues);
        await Details("环境诊断", "本机检查  ·  不启动手机应用", rows);
    }
    async void ReplayScript(object? sender, RoutedEventArgs e)
    {
        if (vm.SelectedPackage is not { } p) { vm.Write("请先选择脚本"); return; }
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "选择离线场景 JSON", FileTypeFilter = [new("JSON") { Patterns = ["*.json"] }] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        var r = await vm.Send("script", "replay", "--digest", p.Digest, "--scenario", path);
        vm.Write("离线回放    " + p.Name + "    " + r.Message);
        var lines = new List<string> { p.Name + "    " + p.Version, "输入采用场景文件中的参数和事件，未访问手机。", "" };
        foreach (var entry in r.Data?["trace"]?.AsArray() ?? [])
        {
            var ops = string.Join(", ", entry!["operations"]!.AsArray().Select(x => x!.ToString()));
            lines.Add($"{entry["event"]}     {entry["status"]}     {ops}");
        }
        lines.Add(""); lines.Add(r.Message);
        await Details("离线脚本回放", "独立 Jint Worker  ·  设备动作 0 次", lines);
    }
    async void LoadExamples(object? sender, RoutedEventArgs e) => await ImportExamples();
    async Task ImportExamples()
    {
        if (vm.Diagnostics?["development"]?.GetValue<bool>() != true)
        {
            vm.Write("示例为未签名开发包，请使用 --lab 启动独立测试环境。"); return;
        }
        foreach (var name in new[] { "DeviceInfo", "PageFlow" })
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "samples", name);
            var result = await vm.Send("script", "install", directory);
            vm.Write(name + "    " + result.Message);
        }
        await vm.Refresh();
    }
}
