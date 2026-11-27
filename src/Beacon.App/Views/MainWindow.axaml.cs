using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beacon.App.Animations;
using Beacon.App.Services;
using Beacon.App.Services.Backgrounds;
using Beacon.App.Services.Updates;
using Beacon.App.ViewModels;
using Beacon.Core.Configuration;
using Beacon.Core.Updates;

namespace Beacon.App.Views;

public partial class MainWindow : Window
{
    private const double SelectionBaseTop = 4;

    private readonly LauncherContext _context;
    private readonly LauncherWindowSizeStore _windowSizeStore;
    private readonly MainWindowViewModel _viewModel;
    private readonly (Button Button, NavSection Section)[] _navItems;
    private readonly TranslateTransform _selectionTranslate;
    private NavSection _selectedSection = NavSection.Home;
    private NavSection? _pendingSection;
    private bool _isPageTransitioning;
    private bool _resizeGripsSuppressed;

    public MainWindow()
    {
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        InitializeComponent();

        // 尺寸下限只在一处维护，和窗口尺寸存储的校验范围保持一致。
        MinWidth = LauncherWindowSizeStore.MinWidth;
        MinHeight = LauncherWindowSizeStore.MinHeight;

        if (BackgroundImageLoader.LoadRandom() is { } background)
        {
            BackgroundLayer.Background = new ImageBrush(background)
            {
                Stretch = Stretch.UniformToFill,
            };
        }

        _context = new LauncherContext();
        _windowSizeStore = new LauncherWindowSizeStore(_context.Paths, _context.ConfigService);

        if (_windowSizeStore.Load() is { } savedSize)
        {
            Width = savedSize.Width;
            Height = savedSize.Height;
        }

        _viewModel = new MainWindowViewModel(_context);
        DataContext = _viewModel;
        PageHost.PageTransition = BeaconAnimations.PageSlideFade();
        PageHost.TransitionCompleted += OnPageTransitionCompleted;

        _navItems =
        [
            (HomeNavButton, NavSection.Home),
            (InstanceNavButton, NavSection.Instance),
            (DownloadNavButton, NavSection.Download),
            (MoreNavButton, NavSection.More),
            (SettingsNavButton, NavSection.Settings),
        ];

        _selectionTranslate = new TranslateTransform();
        SelectionHighlight.RenderTransform = _selectionTranslate;
        _selectionTranslate.Transitions = BeaconAnimations.VerticalSlide();
        SizeChanged += OnWindowSizeChanged;

        AddHandler(
            InputElement.PointerReleasedEvent,
            OnShellPointerReleased,
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        // 鼠标第 4 键（后退键）在窗口层统一处理，页面只需向 NavigationHistory 压入操作。
        AddHandler(
            InputElement.PointerPressedEvent,
            OnBackButtonPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);

        ApplyNavSelection(NavSection.Home);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        if (OperatingSystem.IsWindows())
        {
            Win32Properties.SetWindowCornerPreference(
                this,
                Win32Properties.WindowCornerPreference.DoNotRound);
        }

        UpdateSelectionHighlight(animate: false);

        if (UpdateSupport.TryGetExecutablePath(out var executablePath))
            _ = CleanupUpdateBackupsAsync(executablePath);

        _ = _context.Updates.CheckOnStartupAsync();
    }

    private static async Task CleanupUpdateBackupsAsync(string executablePath)
    {
        // 新版本启动时更新器可能还没有退出，稍等再删除它所在的旧 exe。
        await Task.Delay(TimeSpan.FromSeconds(2));
        UpdateFileSwap.TryCleanupBackup(executablePath);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _windowSizeStore.Save(Width, Height);
        base.OnClosing(e);
    }

    private void OnNavClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } ||
            !Enum.TryParse(tag, ignoreCase: true, out NavSection section))
        {
            return;
        }

        if (section == _selectedSection && !_isPageTransitioning)
            return;

        if (_isPageTransitioning)
        {
            _pendingSection = section;
            return;
        }

        NavigateTo(section);
    }

    private void NavigateTo(NavSection section)
    {
        if (section == _selectedSection)
            return;

        var previousIndex = SectionIndex(_selectedSection);
        var nextIndex = SectionIndex(section);
        PageHost.IsTransitionReversed = nextIndex < previousIndex;
        _isPageTransitioning = true;

        _viewModel.Navigate(section);
        ApplyNavSelection(section);
        UpdateSelectionHighlight(animate: true);
    }

    private void OnPageTransitionCompleted(object? sender, TransitionCompletedEventArgs e)
    {
        // 让 TransitioningContentControl 先完成旧呈现层清理，再恢复最终页面状态。
        Dispatcher.UIThread.Post(
            () =>
            {
                NormalizePagePresentation();

                if (_pendingSection is not { } pending)
                {
                    _isPageTransitioning = false;
                    return;
                }

                _pendingSection = null;
                if (pending == _selectedSection)
                {
                    _isPageTransitioning = false;
                    return;
                }

                NavigateTo(pending);
            },
            DispatcherPriority.Background);
    }

    private void NormalizePagePresentation()
    {
        PageHost.Opacity = 1;
        PageHost.RenderTransform = null;

        foreach (var presenter in PageHost.GetVisualDescendants().OfType<ContentPresenter>())
        {
            if (!presenter.IsVisible)
                continue;

            presenter.Opacity = 1;
            presenter.RenderTransform = null;
        }
    }

    private int SectionIndex(NavSection section)
    {
        for (var index = 0; index < _navItems.Length; index++)
        {
            if (_navItems[index].Section == section)
                return index;
        }

        return 0;
    }

    private void ApplyNavSelection(NavSection selected)
    {
        _selectedSection = selected;

        foreach (var (button, section) in _navItems)
        {
            if (section == selected)
                button.Classes.Add("selected");
            else
                button.Classes.Remove("selected");
        }
    }

    private void UpdateSelectionHighlight(bool animate)
    {
        Button? selectedButton = null;
        foreach (var (button, section) in _navItems)
        {
            if (section == _selectedSection)
            {
                selectedButton = button;
                break;
            }
        }

        if (selectedButton is null)
            return;

        var position = selectedButton.TranslatePoint(new Point(0, 0), NavigationHost);
        if (position is not { } point)
            return;

        var offset = point.Y - SelectionBaseTop;
        if (animate)
        {
            _selectionTranslate.Y = offset;
            return;
        }

        var transitions = _selectionTranslate.Transitions;
        _selectionTranslate.Transitions = null;
        _selectionTranslate.Y = offset;
        _selectionTranslate.Transitions = transitions;
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(
            () => UpdateSelectionHighlight(animate: false),
            DispatcherPriority.Background);
    }

    /// <summary>
    /// 鼠标第 4 键的统一入口。返回目标由 NavigationHistory 中记录的操作决定，
    /// 各页面只需在进入可撤销状态时压入操作，不用各自监听鼠标按键。
    /// </summary>
    private void OnBackButtonPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind !=
            PointerUpdateKind.XButton1Pressed)
        {
            return;
        }

        e.Handled = true;
        NavigateBack();
    }

    /// <summary>统一返回入口；后续若有浮层，应先在这里关闭再恢复历史操作。</summary>
    private void NavigateBack() => _context.Navigation.GoBack();

    private void OnShellBackgroundPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        for (var visual = e.Source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Button)
                return;

            if (visual is Control control && control.Classes.Contains("window-drag-block"))
                return;
        }

        SuppressResizeGrips();
        BeginMoveDrag(e);
    }

    private void SuppressResizeGrips()
    {
        _resizeGripsSuppressed = true;
        SetResizeGripsHitTest(enabled: false);
    }

    private void OnShellPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizeGripsSuppressed)
            return;

        _resizeGripsSuppressed = false;
        SetResizeGripsHitTest(enabled: true);
    }

    private void SetResizeGripsHitTest(bool enabled)
    {
        // Avalonia 在 BeginMoveDrag 结束后会补发一条坐标为 (0,0) 的释放消息。
        // 若此时左上角缩放热区可命中，光标会短暂变成缩放指针。
        // 因此拖动期间关闭缩放热区的命中测试，指针释放后再恢复。
        foreach (var child in ResizeLayer.Children)
        {
            child.IsHitTestVisible = enabled;
        }
    }

    private void OnResizeNorthWest(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.NorthWest, e);

    private void OnResizeNorth(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.North, e);

    private void OnResizeNorthEast(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.NorthEast, e);

    private void OnResizeWest(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.West, e);

    private void OnResizeEast(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.East, e);

    private void OnResizeSouthWest(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.SouthWest, e);

    private void OnResizeSouth(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.South, e);

    private void OnResizeSouthEast(object? sender, PointerPressedEventArgs e) =>
        BeginResize(WindowEdge.SouthEast, e);

    private void BeginResize(WindowEdge edge, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        e.Handled = true;
        BeginResizeDrag(edge, e);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
