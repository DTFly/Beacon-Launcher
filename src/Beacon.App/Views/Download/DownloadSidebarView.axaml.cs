using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Beacon.App.Animations;

namespace Beacon.App.Views.Download;

public partial class DownloadSidebarView : UserControl
{
    private readonly Button[] _items;
    private int _selectedIndex;

    public event EventHandler? SelectionChanged;

    public DownloadSection SelectedSection => (DownloadSection)_selectedIndex;

    public DownloadSidebarView()
    {
        InitializeComponent();

        _items =
        [
            OriginalGameButton,
            ModButton,
            ModpackButton,
            ResourcePackButton,
            DataPackButton,
            ShaderPackButton,
            MapButton,
        ];

        if (SelectionIndicator.RenderTransform is TranslateTransform transform)
            transform.Transitions = BeaconAnimations.VerticalSlide();

        Loaded += (_, _) => MoveIndicator(_selectedIndex);
        Select(0);
    }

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
        var changed = index != _selectedIndex;
        _selectedIndex = index;

        for (var i = 0; i < _items.Length; i++)
        {
            if (i == index)
                _items[i].Classes.Add("selected");
            else
                _items[i].Classes.Remove("selected");
        }

        MoveIndicator(index);

        if (changed)
            SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MoveIndicator(int index)
    {
        if (SelectionIndicator.RenderTransform is not TranslateTransform transform)
            return;

        var position = _items[index].TranslatePoint(new Point(0, 0), DownloadItemsRoot);
        if (position is { } point)
            transform.Y = point.Y;
    }
}
