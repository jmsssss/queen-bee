using System.Diagnostics;
namespace QueenBee.Drivers;

public static class LocalNode
{
    public static string DirectoryPath
    {
        get
        {
            if (Environment.GetEnvironmentVariable("QB_IOS") is { Length: > 0 } configured) return Path.GetFullPath(configured);
            var beside = Path.Combine(AppContext.BaseDirectory, "tools", "ios");
            return Directory.Exists(beside) ? beside : Path.GetFullPath("tools/ios");
        }
    }
    public static bool Bundled => Executable(DirectoryPath) != "node";
    public static string Executable(string directory)
    {
        var candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "node.exe" : "node");
        if (File.Exists(candidate) || File.Exists(Path.Combine(directory, "runtime.json"))) return candidate;
        return "node";
    }
    public static void Configure(ProcessStartInfo info)
    {
        foreach (var key in new[] { "QB_DESKTOP_OWNER", "USBMUXD_SOCKET_ADDRESS", "APPIUM_HOME", "NODE_OPTIONS", "NODE_PATH", "NODE_USE_ENV_PROXY" })
            info.Environment.Remove(key);
        if (Path.IsPathRooted(info.FileName))
            info.Environment["PATH"] = Path.GetDirectoryName(info.FileName) + Path.PathSeparator + info.Environment["PATH"];
    }
}
