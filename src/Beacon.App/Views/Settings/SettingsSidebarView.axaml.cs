using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Beacon.App.Animations;

namespace Beacon.App.Views.Settings;

public enum SettingsSection
{
    Launcher,
    Instance,
    Download,
}

public partial class SettingsSidebarView : UserControl
{
    private readonly Button[] _items;
    private int _selectedIndex;

    public SettingsSidebarView()
    {
        InitializeComponent();

        _items =
        [
            LauncherSettingsButton,
            InstanceSettingsButton,
            DownloadSettingsButton,
        ];

        if (SelectionIndicator.RenderTransform is TranslateTransform transform)
            transform.Transitions = BeaconAnimations.VerticalSlide();

        Loaded += (_, _) => MoveIndicator(_selectedIndex);
        Select(0);
    }

    public event EventHandler? SelectionChanged;

    public SettingsSection SelectedSection { get; private set; }

    private void OnItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var index = Array.IndexOf(_items, button);
        if (index >= 0)
            Select(index);
    }

    private void Select(int index)
    {
        _selectedIndex = index;
        SelectedSection = (SettingsSection)index;

        for (var i = 0; i < _items.Length; i++)
        {
            if (i == index)
                _items[i].Classes.Add("selected");
            else
                _items[i].Classes.Remove("selected");
        }

        MoveIndicator(index);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MoveIndicator(int index)
    {
        if (SelectionIndicator.RenderTransform is not TranslateTransform transform)
            return;

        var position = _items[index].TranslatePoint(new Point(0, 0), SettingsItemsRoot);
        if (position is { } point)
            transform.Y = point.Y;
    }
}
