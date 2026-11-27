using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace Beacon.App.Services;

/// <summary>带异常处理的剪贴板写入。</summary>
public static class ClipboardHelper
{
    public static async Task<bool> TrySetTextAsync(Control anchor, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        var clipboard = TopLevel.GetTopLevel(anchor)?.Clipboard;
        if (clipboard is null)
            return false;

        try
        {
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
