using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace QueenBee.Desktop;

public partial class BatchWindow : Window
{
    BatchViewModel Model => (BatchViewModel)DataContext!;
    public BatchWindow()
    {
        InitializeComponent();
        Closing += (_, e) => { if (!Model.Available) e.Cancel = true; };
        Opened += async (_, _) =>
        {
            await Model.Handle(Model.Reload);
            if (Environment.GetCommandLineArgs().Contains("--smoke") && Model.Templates.Length > 1) Model.Template = Model.Templates[1];
            if (Model.Members.Length > 0) await Model.Handle(Model.Preview);
            if (Environment.GetCommandLineArgs().Contains("--smoke"))
            {
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                using var image = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
                image.Render(this);
                image.Save(Environment.GetEnvironmentVariable("QB_CONFIG_SCREENSHOT") ?? "configuration.png", PngBitmapEncoderOptions.Default);
                Close();
            }
        };
    }
    async void SaveGroup(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Change("group", false));
    async void SaveTemplate(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Change("template", false));
    async void SaveOverride(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Change("override", false));
    async void RemoveGroup(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Change("group", true));
    async void RemoveTemplate(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Change("template", true));
    async void RemoveOverride(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Change("override", true));
    async void Preview(object? s, RoutedEventArgs e) => await Model.Handle(Model.Preview);
    async void SaveBatch(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Bind(false));
    async void StartBatch(object? s, RoutedEventArgs e) => await Model.Handle(() => Model.Bind(true));
    async void Halt(object? s, RoutedEventArgs e) => await Model.Halt();
    void Exit(object? s, RoutedEventArgs e) => Close();
}
