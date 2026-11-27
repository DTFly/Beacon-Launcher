using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Styling;
using Beacon.App.Animations;

namespace Beacon.App.Controls;

/// <summary>
/// 下载页使用的列表/详情动画容器。第一个子元素是搜索栏 + 列表，第二个子元素是详情。
/// 两个子元素都按“卡片仍在、内部内容不重排”的方式排布：左侧卡片变窄、详情卡片变宽，
/// 卡片内部由 FixedWidthPanel 保持完整布局，只被卡片边缘裁切。
/// </summary>
public sealed class DetailSplitPanel : Panel
{
    private CancellationTokenSource? _animationCts;
    private long _animationGeneration;
    private bool _attached;

    public static readonly StyledProperty<bool> IsDetailsOpenProperty =
        AvaloniaProperty.Register<DetailSplitPanel, bool>(nameof(IsDetailsOpen));

    public static readonly StyledProperty<double> DetailsRatioProperty =
        AvaloniaProperty.Register<DetailSplitPanel, double>(nameof(DetailsRatio), 1);

    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<DetailSplitPanel, double>(nameof(Gap), 0);

    public static readonly StyledProperty<double> RevealProgressProperty =
        AvaloniaProperty.Register<DetailSplitPanel, double>(nameof(RevealProgress));

    static DetailSplitPanel()
    {
        IsDetailsOpenProperty.Changed.AddClassHandler<DetailSplitPanel>(
            static (panel, _) => panel.OnIsDetailsOpenChanged());
        DetailsRatioProperty.Changed.AddClassHandler<DetailSplitPanel>(
            static (panel, _) => panel.InvalidateMeasure());
        GapProperty.Changed.AddClassHandler<DetailSplitPanel>(
            static (panel, _) => panel.InvalidateMeasure());
        RevealProgressProperty.Changed.AddClassHandler<DetailSplitPanel>(
            static (panel, _) =>
            {
                // 每帧重新测量：卡片本身随宽度变化，但卡片内部由 FixedWidthPanel 固定宽度，不会重排内容。
                panel.InvalidateMeasure();
                panel.UpdateDetailInteraction();
            });
    }

    public DetailSplitPanel()
    {
        ClipToBounds = true;
    }

    public bool IsDetailsOpen
    {
        get => GetValue(IsDetailsOpenProperty);
        set => SetValue(IsDetailsOpenProperty, value);
    }

    public double DetailsRatio
    {
        get => GetValue(DetailsRatioProperty);
        set => SetValue(DetailsRatioProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public double RevealProgress
    {
        get => GetValue(RevealProgressProperty);
        private set => SetCurrentValue(RevealProgressProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        RevealProgress = IsDetailsOpen ? 1 : 0;
        UpdateDetailInteraction();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        _animationCts?.Cancel();
        _animationCts?.Dispose();
        _animationCts = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : Bounds.Width;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : Bounds.Height;
        var layout = CalculateLayout(width, RevealProgress);

        // 左侧卡片按当前可见宽度排版，内部由 FixedWidthPanel 维持完整布局。
        if (GetChild(0) is { } content)
            content.Measure(new Size(layout.ListVisibleWidth, height));
        if (GetChild(1) is { } details)
            details.Measure(new Size(layout.FinalDetailsWidth, height));

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var layout = CalculateLayout(finalSize.Width, RevealProgress);
        var height = finalSize.Height;

        // 两个卡片按同一像素网格取整，详情的右边缘固定在面板右边缘，避免展开时右边缘抖动。
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var panelWidth = RoundToPixel(finalSize.Width, scale);
        var listWidth = Math.Clamp(RoundToPixel(layout.ListVisibleWidth, scale), 0, panelWidth);
        var detailsLeft = Math.Clamp(
            RoundToPixel(layout.ListVisibleWidth + layout.Gap, scale),
            listWidth,
            panelWidth);

        if (GetChild(0) is { } content)
            content.Arrange(new Rect(0, 0, listWidth, height));

        if (GetChild(1) is { } details)
        {
            details.Opacity = layout.Progress;
            details.Arrange(new Rect(
                detailsLeft,
                0,
                Math.Max(0, panelWidth - detailsLeft),
                height));
        }

        return finalSize;
    }

    private static double RoundToPixel(double value, double scale)
    {
        if (!double.IsFinite(value) || scale <= 0)
            return value;

        return Math.Round(value * scale, MidpointRounding.AwayFromZero) / scale;
    }

    private void OnIsDetailsOpenChanged()
    {
        if (!_attached)
            return;

        StartReveal(IsDetailsOpen ? 1 : 0);
    }

    private void StartReveal(double target)
    {
        _animationCts?.Cancel();
        _animationCts?.Dispose();
        _animationCts = null;

        var from = Math.Clamp(RevealProgress, 0, 1);
        target = Math.Clamp(target, 0, 1);
        var generation = System.Threading.Interlocked.Increment(ref _animationGeneration);

        if (!BeaconAnimations.AnimationsEnabled || Math.Abs(from - target) < 0.001)
        {
            RevealProgress = target;
            UpdateDetailInteraction();
            return;
        }

        if (target > 0 && GetChild(1) is { } details)
            details.IsVisible = true;

        var cts = new CancellationTokenSource();
        _animationCts = cts;
        _ = AnimateRevealAsync(from, target, generation, cts);
    }

    private async Task AnimateRevealAsync(
        double from,
        double target,
        long generation,
        CancellationTokenSource cts)
    {
        try
        {
            await new Animation
            {
                Duration = BeaconAnimations.DetailRevealDuration,
                Easing = BeaconAnimations.DetailRevealEasing,
                FillMode = FillMode.Forward,
                Children =
                {
                    new KeyFrame
                    {
                        Cue = new Cue(0),
                        Setters =
                        {
                            new Setter(RevealProgressProperty, from),
                        },
                    },
                    new KeyFrame
                    {
                        Cue = new Cue(1),
                        Setters =
                        {
                            new Setter(RevealProgressProperty, target),
                        },
                    },
                },
            }.RunAsync(this, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (generation == System.Threading.Volatile.Read(ref _animationGeneration))
            {
                RevealProgress = target;
                UpdateDetailInteraction();
            }

            if (ReferenceEquals(_animationCts, cts))
            {
                _animationCts = null;
                cts.Dispose();
            }
        }
    }

    private void UpdateDetailInteraction()
    {
        if (GetChild(1) is not { } details)
            return;

        var progress = Math.Clamp(RevealProgress, 0, 1);
        details.IsVisible = progress > 0.001;
        details.IsHitTestVisible = progress > 0.01;
    }

    private Layout CalculateLayout(double width, double progress)
    {
        width = Math.Max(0, width);
        var ratio = Math.Clamp(DetailsRatio, 0, 1);
        var gap = Math.Clamp(Gap, 0, width);
        var finalDetailsWidth = Math.Max(0, width * ratio - gap);
        var finalListWidth = Math.Max(0, width - finalDetailsWidth - gap);
        var t = Math.Clamp(progress, 0, 1);
        var listVisibleWidth = finalListWidth + (width - finalListWidth) * (1 - t);
        var currentGap = gap * t;

        return new Layout(
            ListVisibleWidth: listVisibleWidth,
            FinalDetailsWidth: finalDetailsWidth,
            Gap: currentGap,
            Progress: t);
    }

    private Control? GetChild(int index) =>
        Children.Count > index ? Children[index] : null;

    private readonly record struct Layout(
        double ListVisibleWidth,
        double FinalDetailsWidth,
        double Gap,
        double Progress);
}
