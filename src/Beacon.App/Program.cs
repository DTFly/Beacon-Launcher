using System.Runtime.InteropServices;
using Avalonia;
using Beacon.App.Services.Updates;

namespace Beacon.App;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [STAThread]
    public static void Main(string[] args)
    {
        // 更新器模式不加载 Avalonia，避免替换过程中弹出第二个界面。
        if (UpdateApplier.TryHandle(args, out var updateExitCode))
        {
            Environment.Exit(updateExitCode);
            return;
        }

        EnablePerMonitorDpiAwareness();

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(
                    Path.Combine(AppContext.BaseDirectory, "startup-error.txt"),
                    ex.ToString());
            }
            catch
            {
                // Nothing else we can do at this point.
            }

            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect();

    private static void EnablePerMonitorDpiAwareness()
    {
        try
        {
            // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
            SetProcessDpiAwarenessContext(new IntPtr(-4));
        }
        catch
        {
            // Older Windows versions may not expose this API.
        }
    }
}
