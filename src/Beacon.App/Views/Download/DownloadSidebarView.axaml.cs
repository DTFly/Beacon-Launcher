using Beacon.App.Controls;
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

        Loaded += (_, _) => SidebarSelectionIndicator.Move(_items[_selectedIndex], DownloadItemsRoot, SelectionIndicator.RenderTransform as TranslateTransform);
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

        SidebarSelectionIndicator.Move(_items[index], DownloadItemsRoot, SelectionIndicator.RenderTransform as TranslateTransform);

        if (changed)
            SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

}
