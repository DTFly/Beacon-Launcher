using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Beacon.App.Views.Home;

public partial class HomeSidebarView : UserControl
{
    public HomeSidebarView()
    {
        InitializeComponent();
    }

    public event EventHandler? AccountRequested;
    public event EventHandler? LaunchRequested;
    public event EventHandler? InstanceSelectRequested;
    public event EventHandler? InstanceManageRequested;

    public void SetAccountName(string? name)
        => AccountButton.Content = string.IsNullOrWhiteSpace(name) ? "添加账号" : name;

    public void SetLaunchEnabled(bool enabled)
        => LaunchButton.IsEnabled = enabled;

    private void OnAccountClick(object? sender, RoutedEventArgs e)
        => AccountRequested?.Invoke(this, EventArgs.Empty);

    private void OnLaunchClick(object? sender, RoutedEventArgs e)
        => LaunchRequested?.Invoke(this, EventArgs.Empty);

    private void OnInstanceSelectClick(object? sender, RoutedEventArgs e)
        => InstanceSelectRequested?.Invoke(this, EventArgs.Empty);

    private void OnInstanceManageClick(object? sender, RoutedEventArgs e)
        => InstanceManageRequested?.Invoke(this, EventArgs.Empty);
}
