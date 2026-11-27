using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Beacon.App.Animations.PageTransitions;

/// <summary>
/// 顶部分类切换时，以旧页面快照和新页面实时内容做方向性横向切换。
/// 只修改透明度和水平位移，不复制分类页面结构。
/// </summary>
public sealed class HorizontalCategoryTransition
{
    private const double SlideOffset = 24;

    private readonly Control _livePage;
    private readonly Image _snapshotImage;
    private CancellationTokenSource? _animationCts;
    private RenderTargetBitmap? _snapshot;
    private long _generation;

    public HorizontalCategoryTransition(Control livePage, Image snapshotImage)
    {
        _livePage = livePage ?? throw new ArgumentNullException(nameof(livePage));
        _snapshotImage = snapshotImage ?? throw new ArgumentNullException(nameof(snapshotImage));
    }

    public void Prepare(bool forward)
    {
        CompleteImmediately();

        if (!BeaconAnimations.AnimationsEnabled ||
            _livePage.Bounds.Width <= 1 ||
            _livePage.Bounds.Height <= 1 ||
            TopLevel.GetTopLevel(_livePage) is null)
        {
            return;
        }

        try
        {
            // 使用 1:1 逻辑尺寸，避免高 DPI 下快照第一帧按像素尺寸显示导致文字瞬移/放大。
            var pixelSize = new PixelSize(
                Math.Max(1, (int)Math.Ceiling(_livePage.Bounds.Width)),
                Math.Max(1, (int)Math.Ceiling(_livePage.Bounds.Height)));
            _snapshot = new RenderTargetBitmap(
                pixelSize,
                new Vector(96, 96));
            _snapshot.Render(_livePage);

            _snapshotImage.Width = _livePage.Bounds.Width;
            _snapshotImage.Height = _livePage.Bounds.Height;
            _snapshotImage.Source = _snapshot;
            _snapshotImage.Opacity = 1;
            _snapshotImage.RenderTransform =
                TransformOperations.Parse("translateX(0px)");
            _snapshotImage.IsVisible = true;

            _livePage.Opacity = 0;
            _livePage.RenderTransform = TransformOperations.Parse(
                $"translateX({(forward ? SlideOffset : -SlideOffset)}px)");
        }
        catch
        {
            CompleteImmediately();
            return;
        }

        var generation = System.Threading.Interlocked.Increment(ref _generation);
        Dispatcher.UIThread.Post(
            () => StartPrepared(generation, forward),
            DispatcherPriority.Background);
    }

    public void CompleteImmediately()
    {
        _animationCts?.Cancel();
        _animationCts?.Dispose();
        _animationCts = null;
        System.Threading.Interlocked.Increment(ref _generation);

        _livePage.Opacity = 1;
        _livePage.RenderTransform = null;
        _livePage.Transitions = null;
        _snapshotImage.IsVisible = false;
        _snapshotImage.Opacity = 1;
        _snapshotImage.RenderTransform = null;
        _snapshotImage.Transitions = null;
        _snapshotImage.Source = null;
        _snapshot?.Dispose();
        _snapshot = null;
    }

    private async void StartPrepared(long generation, bool forward)
    {
        if (generation != System.Threading.Volatile.Read(ref _generation))
            return;

        var cts = new CancellationTokenSource();
        _animationCts = cts;

        _snapshotImage.Transitions = CreateTransitions();
        _livePage.Transitions = CreateTransitions();

        _snapshotImage.Opacity = 0;
        _snapshotImage.RenderTransform = TransformOperations.Parse(
            $"translateX({(forward ? -SlideOffset : SlideOffset)}px)");
        _livePage.Opacity = 1;
        _livePage.RenderTransform = TransformOperations.Parse("translateX(0px)");

        try
        {
            await Task.Delay(BeaconAnimations.PageDuration, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (generation == System.Threading.Volatile.Read(ref _generation))
            {
                _livePage.Opacity = 1;
                _livePage.RenderTransform = null;
                _livePage.Transitions = null;
                _snapshotImage.IsVisible = false;
                _snapshotImage.Source = null;
                _snapshotImage.RenderTransform = null;
                _snapshotImage.Transitions = null;
                _snapshot?.Dispose();
                _snapshot = null;
                _animationCts = null;
                cts.Dispose();
            }
        }
    }

    private static Transitions CreateTransitions() =>
        new()
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = BeaconAnimations.PageDuration,
                Easing = BeaconAnimations.StandardEasing,
            },
            new TransformOperationsTransition
            {
                Property = Visual.RenderTransformProperty,
                Duration = BeaconAnimations.PageDuration,
                Easing = BeaconAnimations.StandardEasing,
            },
        };
}
