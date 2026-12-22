using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Text.Json.Nodes;
using QueenBee.Contracts;

namespace QueenBee.Desktop;

public partial class MainWindow : Window
{
    readonly MainViewModel vm = new();
    readonly Dictionary<string, Func<JsonNode?>> values = [];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    public MainWindow()
    {
        InitializeComponent();
        DataContext = vm;
        vm.FormChanged += BuildForm;
        timer.Tick += async (_, _) => { timer.Stop(); await vm.Poll(); if (IsVisible) timer.Start(); };
        bool initialized = false;
        Opened += async (_, _) =>
        {
            if (initialized) return;
            initialized = true;
            await EnsureAgent();
            await vm.Refresh(); timer.Start();
            if (!Flag("--headless")) AddTray();
            if (Flag("--examples")) await ImportExamples();
            if (Flag("--smoke") && Flag("--examples") && Flag("--config-smoke")) await Batch(false, false);
            if (Environment.GetCommandLineArgs().Contains("--smoke"))
            {
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                using var bmp = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
                bmp.Render(this);
                bmp.Save(Environment.GetEnvironmentVariable("QB_SCREENSHOT") ?? "desktop.png", PngBitmapEncoderOptions.Default);
                if (!await EndOwnedAgent()) throw new InvalidOperationException("AGENT_DRAIN_FAILED");
                if (Flag("--start-agent") && (vm.Diagnostics?["server"]?.ToString() != "4.1.0" ||
                    (Flag("--examples") && vm.Packages.Count < 2))) throw new InvalidOperationException("STACK_SMOKE_FAILED");
                Close();
            }
        };
        bool allowExit = false, asking = false;
        Closing += async (_, e) =>
        {
            if (allowExit || Environment.GetCommandLineArgs().Contains("--smoke")) return;
            e.Cancel = true;
            if (asking) return;
            asking = true;
            var dialog = new Window { Title = "退出 Queen Bee", Width = 525, Height = 145, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var stop = new Button { Content = "本机急停并退出" };
            var keep = new Button { Content = "隐藏到托盘", IsEnabled = tray != null };
            var quit = new Button { Content = "退出" };
            var cancel = new Button { Content = "取消" };
            var bar = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, Children = { cancel, keep, quit, stop } };
            dialog.Content = new StackPanel { Spacing = 16, Margin = new Thickness(20), Children = { new TextBlock { Text = "隐藏时任务继续。退出时会停止由此窗口启动的 Agent 及其任务。" }, bar } };
            cancel.Click += (_, _) => dialog.Close(0);
            keep.Click += (_, _) => dialog.Close(1);
            stop.Click += (_, _) => dialog.Close(2);
            quit.Click += (_, _) => dialog.Close(3);
            var answer = await dialog.ShowDialog<int>(this); asking = false;
            if (answer == 0) return;
            if (answer == 1) { timer.Stop(); Hide(); return; }
            if (answer == 2 && (await vm.Send("halt")).Code != 0) { vm.Write("未确认停机，请检查 Agent"); return; }
            if (!await EndOwnedAgent()) { vm.Write("本机 Agent 退出未确认"); return; }
            allowExit = true; Close();
        };
        Closed += (_, _) => { timer.Stop(); tray?.Dispose(); child?.Dispose(); };
        KeyDown += async (_, e) =>
        {
            var mod = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            if (e.Key == Key.F5 || mod && e.Key == Key.R) await vm.Refresh();
            if (mod && e.Key == Key.O) Import(this, new());
        };
    }
    void BuildForm()
    {
        Form.Children.Clear(); values.Clear();
        if (vm.SelectedPackage?.Fields is not { } fields || fields.Count == 0) { Form.Children.Add(new TextBlock { Text = "无参数" }); return; }
        foreach (var (key, f) in fields)
        {
            Form.Children.Add(new TextBlock { Text = key + (f?["minimum"] != null ? $"    ({f["minimum"]} – {f["maximum"]})" : "") });
            var initial = f?["default"];
            if (f?["enum"] is JsonArray choices)
            {
                var combo = new ComboBox { ItemsSource = choices.Select(x => x?.ToString()).ToList(), SelectedItem = initial?.ToString() };
                Form.Children.Add(combo); values[key] = () => choices[combo.SelectedIndex]?.DeepClone();
            }
            else if (f?["type"]?.ToString() == "boolean")
            {
                var check = new CheckBox { IsChecked = initial?.GetValue<bool>() ?? false }; Form.Children.Add(check); values[key] = () => check.IsChecked == true;
            }
            else
            {
                var input = new TextBox { Text = initial?.ToString() }; Form.Children.Add(input);
                values[key] = () => f?["type"]?.ToString() == "string" ? JsonValue.Create(input.Text) : JsonNode.Parse(input.Text ?? "");
            }
        }
    }
    async void Import(object? s, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "导入受信脚本包", FileTypeFilter = [new("Queen Bee") { Patterns = ["*.nxscript"] }] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } file) { await vm.Command("script", "install", file); await vm.Refresh(); }
    }
    async void Run(object? s, RoutedEventArgs e) => await Submit(false);
    async void Enqueue(object? s, RoutedEventArgs e) => await Submit(true);
    async void Withdraw(object? s, RoutedEventArgs e) => await vm.Control("dequeue");
    async void ConfigureBatch(object? s, RoutedEventArgs e) => await Batch(false, false);
    JsonObject CurrentForm()
    {
        var result = new JsonObject();
        foreach (var (key, read) in values) result[key] = read();
        return result;
    }
    async Task Batch(bool enqueue, bool useForm)
    {
        if (vm.SelectedPackage is not { } package) { vm.Write("请先选择一个脚本版本"); return; }
        var ids = Devices.SelectedItems.Cast<DeviceView>().Select(x => x.Id).ToArray();
        JsonObject form;
        try { form = CurrentForm(); } catch { vm.Write("请检查右侧表单中的参数类型"); return; }
        var model = new BatchViewModel(vm, package, ids, form, enqueue) { ApplyForm = useForm };
        if (!useForm && vm.GroupFilter != MainViewModel.AllGroups) model.Group = vm.GroupFilter;
        await new BatchWindow { DataContext = model }.ShowDialog(this);
        await vm.RefreshGroups();
        await vm.Report();
    }
    async Task Submit(bool enqueue)
    {
        var list = Devices.SelectedItems.Cast<DeviceView>().ToArray();
        if (list.Length == 0 || vm.SelectedPackage == null) { vm.Write("请选择设备及脚本版本"); return; }
        try
        {
            if (list.Length > 1) { await Batch(enqueue, true); return; }
            var p = CurrentForm();
            await vm.Run(list, vm.SelectedPackage.Digest, p.ToJsonString(), enqueue);
        }
        catch { vm.Write("请检查运行参数及设备状态"); }
    }
    async void Probe(object? s, RoutedEventArgs e)
    {
        if (vm.SelectedDevice is { } d) await vm.Command("session", "--device", d.Id);
        else vm.Write("请选择一台 USB 设备");
    }
    async void Unload(object? s, RoutedEventArgs e)
    {
        if (vm.SelectedPackage is { } p) { await vm.Command("script", "uninstall", "--digest", p.Digest); await vm.Refresh(); }
    }
    async void Pause(object? s, RoutedEventArgs e) => await vm.Control("pause");
    async void Resume(object? s, RoutedEventArgs e) => await vm.Control("resume");
    async void Stop(object? s, RoutedEventArgs e) => await vm.Control("stop");
    async void Halt(object? s, RoutedEventArgs e) => await vm.Command("halt");
    async void Reset(object? s, RoutedEventArgs e) => await vm.Command("reset");
    async void Refresh(object? s, RoutedEventArgs e) => await vm.Refresh();
    void ExitWindow(object? s, RoutedEventArgs e) => Close();
}
