using Avalonia.Controls;
using Avalonia.Media;

namespace Beacon.App.Ui;

public static class StatusText
{
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#1F2937"));
    private static readonly IBrush Error = new SolidColorBrush(Color.Parse("#B42318"));

    public static void ShowResult(TextBlock target, string message, bool isError)
    {
        target.Text = message;
        target.Foreground = isError ? Error : Normal;
        target.IsVisible = true;
    }
}
