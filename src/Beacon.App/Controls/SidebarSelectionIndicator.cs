using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Beacon.App.Controls;

public static class SidebarSelectionIndicator
{
    public static void Move(Control item, Control root, TranslateTransform? transform)
    {
        if (transform is null)
            return;

        var position = item.TranslatePoint(new Point(0, 0), root);
        if (position is { } point)
            transform.Y = point.Y;
    }
}
