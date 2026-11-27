using System.Diagnostics;

namespace Beacon.App.Services;

/// <summary>调用系统默认程序打开链接。</summary>
public static class ShellLauncher
{
    public static bool TryOpenUrl(string? url, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(url))
        {
            error = "链接为空。";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
