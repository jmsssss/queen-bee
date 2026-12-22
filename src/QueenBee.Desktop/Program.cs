using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
namespace QueenBee.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--lab") && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("QB_HOME")))
            Environment.SetEnvironmentVariable("QB_HOME", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QueenBee-Dev"));
        var builder = AppBuilder.Configure<App>();
        if (args.Contains("--headless") && args.Contains("--smoke"))
            builder.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        else builder.UsePlatformDetect();
        builder.StartWithClassicDesktopLifetime(args);
    }
}
public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
