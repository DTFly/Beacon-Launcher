using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beacon.App.Animations;
using Beacon.App.Animations.PageTransitions;
using Beacon.App.Services;

namespace Beacon.App.Features.Download;

public partial class DownloadPage : UserControl
{
    private readonly HashSet<ListBoxItem> _revealedRows = [];
    private readonly TranslateTransform _listSelectionTranslate = new();
    private readonly TranslateTransform _categorySelectionTranslate = new();
    private HorizontalCategoryTransition? _categoryTransition;
    private CancellationTokenSource? _rowRevealCts;
    private ScrollViewer? _listScrollViewer;
    private bool _rowRevealArmed;
    private bool _hasSelectionHighlight;
    private bool _hasCategorySelectionHighlight;
    private int _rowRevealOrder;
    private bool _initialized;

    public DownloadPage()
    {
        InitializeComponent();

        _listSelectionTranslate.Transitions = BeaconAnimations.VerticalSlide();
        ListSelectionHighlight.RenderTransform = _listSelectionTranslate;
        ListSelectionHighlight.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = BeaconAnimations.HoverDuration,
                Easing = BeaconAnimations.StandardEasing,
            },
        };

        _categorySelectionTranslate.Transitions = BeaconAnimations.HorizontalSlide();
        CategorySelectionHighlight.RenderTransform = _categorySelectionTranslate;
        CategoryBarHost.SizeChanged += OnCategoryBarSizeChanged;

        ResourceList.SizeChanged += OnListSizeChanged;
        ResourceList.ContainerPrepared += OnContainerPrepared;
        ResourceList.ContainerClearing += OnContainerClearing;
        ResourceList.Loaded += OnListLoaded;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;

        if (DataContext is not DownloadPageViewModel viewModel)
            return;

        AttachScrollViewer();
        _categoryTransition = new HorizontalCategoryTransition(
            CategoryPageLive,
            CategoryPageSnapshot);
        viewModel.CategoryTransitionRequested += OnCategoryTransitionRequested;
        viewModel.CategoryChanged += OnCategoryChanged;
        viewModel.DetailChanged += OnDetailChanged;
        viewModel.RowsLoaded += OnRowsLoaded;
        viewModel.FilterChanged += OnFilterChanged;
        viewModel.SelectionChanged += OnSelectionChanged;

        Dispatcher.UIThread.Post(
            () => UpdateCategorySelectionHighlight(animate: false),
            DispatcherPriority.Background);

        await viewModel.InitializeAsync();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _categoryTransition?.CompleteImmediately();
        CancelRowReveal();
    }

    private void OnCategoryTransitionRequested(
        object? sender,
        DownloadCategoryTransitionRequestedEventArgs e) =>
        _categoryTransition?.Prepare(e.Forward);

    private void OnCategoryChanged(object? sender, EventArgs e)
    {
        CancelRowReveal();
        UpdateCategorySelectionHighlight(animate: true);
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ResourceList.ItemCount > 0)
                    ResourceList.ScrollIntoView(0);
                UpdateSelectionHighlight(animate: false);
            },
            DispatcherPriority.Background);
    }

    private void OnCategoryBarSizeChanged(object? sender, SizeChangedEventArgs e) =>
        UpdateCategorySelectionHighlight(animate: false);

    private void OnFilterChanged(object? sender, EventArgs e)
    {
        CancelRowReveal();
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ResourceList.ItemCount > 0)
                    ResourceList.ScrollIntoView(0);
                UpdateSelectionHighlight(animate: false);
            },
            DispatcherPriority.Loaded);
    }

    private void OnSelectionChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(
            () => UpdateSelectionHighlight(animate: true),
            DispatcherPriority.Loaded);

    private void OnListLoaded(object? sender, RoutedEventArgs e) =>
        AttachScrollViewer();

    private void AttachScrollViewer()
    {
        ResourceList.ApplyTemplate();
        var scrollViewer = ResourceList.GetVisualDescendants()
            .OfType<ScrollViewer>()
            .FirstOrDefault();

        if (ReferenceEquals(scrollViewer, _listScrollViewer))
            return;

        if (_listScrollViewer is not null)
            _listScrollViewer.PropertyChanged -= OnListScrollOffsetChanged;

        _listScrollViewer = scrollViewer;

        if (_listScrollViewer is not null)
            _listScrollViewer.PropertyChanged += OnListScrollOffsetChanged;
    }

    private void OnListScrollOffsetChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.OffsetProperty)
            UpdateSelectionHighlight(animate: false);
    }

    private void OnListSizeChanged(object? sender, SizeChangedEventArgs e) =>
        UpdateSelectionHighlightGeometry();

    private void OnDetailChanged(object? sender, EventArgs e) =>
        DetailScroll.Offset = new Vector(0, 0);

    private void OnOpenProjectClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadPageViewModel
            {
                ActiveCategory.SelectedItem: { ProjectUrl: { } url },
            })
        {
            return;
        }

        ShellLauncher.TryOpenUrl(url, out _);
    }

    private void OnCloseDetailClick(object? sender, RoutedEventArgs e)
    {
        // 和鼠标第 4 键共用 NavigationHistory，返回行为只维护一处。
        if (DataContext is DownloadPageViewModel viewModel)
            viewModel.GoBack();
    }

    private void OnOpenMcmodClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadPageViewModel
            {
                ActiveCategory.SelectedItem: { SupportsMcmod: true } item,
            })
        {
            return;
        }

        ShellLauncher.TryOpenUrl(item.McmodSearchUrl, out _);
    }

    private async void OnCopyNameClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadPageViewModel
            {
                ActiveCategory.SelectedItem: { } item,
            })
        {
            return;
        }

        await ClipboardHelper.TrySetTextAsync(this, item.Title);
    }

    private async void OnToggleDescriptionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadPageViewModel viewModel ||
            viewModel.ActiveCategory.SelectedItem is not { } item)
        {
            return;
        }

        if (await viewModel.ToggleTranslationAsync(item))
            DetailScroll.Offset = new Vector(0, 0);
    }

    private void OnRowsLoaded(object? sender, EventArgs e)
    {
        CancelRowReveal();

        Dispatcher.UIThread.Post(
            () =>
            {
                if (ResourceList.ItemCount > 0)
                    ResourceList.ScrollIntoView(0);
            },
            DispatcherPriority.Loaded);

        if (!BeaconAnimations.AnimationsEnabled)
            return;

        var cts = new CancellationTokenSource();
        _rowRevealCts = cts;
        _rowRevealArmed = true;
        _rowRevealOrder = 0;

        Dispatcher.UIThread.Post(
            () => RevealRealizedRows(cts),
            DispatcherPriority.Loaded);

        _ = DisarmRowRevealAsync(cts);
    }

    private void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ListBoxItem row)
            return;

        if (row.DataContext is DownloadItemViewModel item)
        {
            item.BeginAnimation();

            if (DataContext is DownloadPageViewModel viewModel)
            {
                viewModel.EnsureThumbnail(item);
                viewModel.EnsureAnimatedIcon(item);
            }
        }

        // 虚拟化容器会被复用，先清掉上一次入场动画可能留下的透明度和位移。
        ResetRowVisual(row);

        if (row.DataContext is DownloadItemViewModel { IsSelected: true })
        {
            Dispatcher.UIThread.Post(
                () => UpdateSelectionHighlight(animate: false),
                DispatcherPriority.Loaded);
        }

        if (!_rowRevealArmed ||
            _rowRevealCts is not { } cts ||
            !_revealedRows.Add(row))
        {
            return;
        }

        StartRowReveal(row, _rowRevealOrder++, cts);
    }

    private void OnContainerClearing(object? sender, ContainerClearingEventArgs e)
    {
        if (e.Container is not ListBoxItem row)
            return;

        if (row.DataContext is DownloadItemViewModel item)
            item.EndAnimation();

        ResetRowVisual(row);
    }

    private static void ResetRowVisual(ListBoxItem row)
    {
        row.Transitions = null;
        row.Opacity = 1;
        row.RenderTransform = null;
    }

    private void RevealRealizedRows(CancellationTokenSource cts)
    {
        if (!_rowRevealArmed || !ReferenceEquals(_rowRevealCts, cts))
            return;

        var rows = ResourceList.GetVisualDescendants()
            .OfType<ListBoxItem>()
            .Where(row => row.IsVisible)
            .OrderBy(row => row.Bounds.Top)
            .ToList();

        foreach (var row in rows)
        {
            if (!_revealedRows.Add(row))
                continue;

            StartRowReveal(row, _rowRevealOrder++, cts);
        }
    }

    private void StartRowReveal(
        ListBoxItem row,
        int order,
        CancellationTokenSource cts)
    {
        row.Opacity = 0;
        row.RenderTransform = TransformOperations.Parse(
            $"translateY({BeaconAnimations.ListRevealOffset}px)");

        var delay = Math.Min(order, BeaconAnimations.ListRevealMaxStaggerIndex) *
                    BeaconAnimations.ListRevealStaggerMilliseconds;
        _ = RevealRowAsync(row, delay, cts);
    }

    private async Task RevealRowAsync(
        ListBoxItem row,
        int delayMilliseconds,
        CancellationTokenSource cts)
    {
        try
        {
            if (delayMilliseconds > 0)
                await Task.Delay(delayMilliseconds, cts.Token);

            cts.Token.ThrowIfCancellationRequested();

            row.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = Visual.OpacityProperty,
                    Duration = BeaconAnimations.ListRevealDuration,
                    Easing = BeaconAnimations.StandardEasing,
                },
                new TransformOperationsTransition
                {
                    Property = Visual.RenderTransformProperty,
                    Duration = BeaconAnimations.ListRevealDuration,
                    Easing = BeaconAnimations.StandardEasing,
                },
            };

            row.Opacity = 1;
            row.RenderTransform = TransformOperations.Parse("translateY(0px)");

            await Task.Delay(BeaconAnimations.ListRevealDuration, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_rowRevealCts, cts))
            {
                row.Transitions = null;
                row.Opacity = 1;
                row.RenderTransform = null;
            }

            if (row.DataContext is DownloadItemViewModel { IsSelected: true })
                UpdateSelectionHighlight(animate: false);
        }
    }

    private async Task DisarmRowRevealAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(800, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!ReferenceEquals(_rowRevealCts, cts))
            return;

        _rowRevealArmed = false;

        // 兜底：入场动画窗口结束后，确保没有行停留在透明或位移状态。
        foreach (var row in ResourceList.GetVisualDescendants().OfType<ListBoxItem>())
            ResetRowVisual(row);
    }

    private void CancelRowReveal()
    {
        _rowRevealArmed = false;
        _rowRevealCts?.Cancel();
        _rowRevealCts?.Dispose();
        _rowRevealCts = null;
        _revealedRows.Clear();

        foreach (var row in ResourceList.GetVisualDescendants().OfType<ListBoxItem>())
        {
            row.Transitions = null;
            row.Opacity = 1;
            row.RenderTransform = null;
        }
    }

    private void UpdateSelectionHighlight(bool animate)
    {
        if (FindSelectedContainer() is not { } container ||
            GetContainerPosition(container) is not { } point ||
            container.Bounds.Width <= 0 ||
            container.Bounds.Height <= 0)
        {
            HideSelectionHighlight();
            return;
        }

        ListSelectionHighlight.Width = container.Bounds.Width;
        ListSelectionHighlight.Height = container.Bounds.Height;
        Canvas.SetLeft(ListSelectionHighlight, point.X);

        if (animate && _hasSelectionHighlight)
        {
            _listSelectionTranslate.Y = point.Y;
        }
        else
        {
            var transitions = _listSelectionTranslate.Transitions;
            _listSelectionTranslate.Transitions = null;
            _listSelectionTranslate.Y = point.Y;
            _listSelectionTranslate.Transitions = transitions;
        }

        ListSelectionHighlight.Opacity = 1;
        _hasSelectionHighlight = true;
    }

    private void UpdateSelectionHighlightGeometry()
    {
        if (!_hasSelectionHighlight)
            return;

        if (FindSelectedContainer() is not { } container ||
            GetContainerPosition(container) is not { } point ||
            container.Bounds.Width <= 0 ||
            container.Bounds.Height <= 0)
        {
            HideSelectionHighlight();
            return;
        }

        ListSelectionHighlight.Width = container.Bounds.Width;
        ListSelectionHighlight.Height = container.Bounds.Height;
        Canvas.SetLeft(ListSelectionHighlight, point.X);
    }

    private ListBoxItem? FindSelectedContainer() =>
        ResourceList.GetVisualDescendants()
            .OfType<ListBoxItem>()
            .FirstOrDefault(item => item.DataContext is DownloadItemViewModel { IsSelected: true });

    private Point? GetContainerPosition(ListBoxItem container) =>
        container.TranslatePoint(new Point(0, 0), ListHost);

    private void UpdateCategorySelectionHighlight(bool animate)
    {
        var button = CategoryNav.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(item => item.DataContext is DownloadCategoryViewModel { IsActive: true });

        if (button is null ||
            button.TranslatePoint(new Point(0, 0), CategoryBarHost) is not { } point ||
            button.Bounds.Width <= 0 ||
            button.Bounds.Height <= 0)
        {
            CategorySelectionHighlight.Opacity = 0;
            _hasCategorySelectionHighlight = false;
            return;
        }

        CategorySelectionHighlight.Width = button.Bounds.Width;
        CategorySelectionHighlight.Height = button.Bounds.Height;
        Canvas.SetTop(CategorySelectionHighlight, point.Y);

        if (animate && _hasCategorySelectionHighlight)
        {
            _categorySelectionTranslate.X = point.X;
        }
        else
        {
            var transitions = _categorySelectionTranslate.Transitions;
            _categorySelectionTranslate.Transitions = null;
            _categorySelectionTranslate.X = point.X;
            _categorySelectionTranslate.Transitions = transitions;
        }

        CategorySelectionHighlight.Opacity = 1;
        _hasCategorySelectionHighlight = true;
    }

    private void HideSelectionHighlight()
    {
        if (!_hasSelectionHighlight && ListSelectionHighlight.Opacity <= 0)
            return;

        ListSelectionHighlight.Opacity = 0;
        _hasSelectionHighlight = false;
    }
}
