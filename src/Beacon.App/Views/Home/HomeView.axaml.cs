using Avalonia.Controls;
using Avalonia.Media;

namespace Beacon.App.Views.Home;

public partial class HomeView : UserControl
{
    private static readonly IBrush NormalStatusBrush = new SolidColorBrush(Color.Parse("#6B7280"));
    private static readonly IBrush ErrorStatusBrush = new SolidColorBrush(Color.Parse("#B42318"));

    public HomeView()
    {
        InitializeComponent();
    }

    public void SetInstance(string name, string detail)
    {
        InstanceNameText.Text = name;
        InstanceDetailText.Text = detail;
    }

    public void SetStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = isError ? ErrorStatusBrush : NormalStatusBrush;
    }
}
