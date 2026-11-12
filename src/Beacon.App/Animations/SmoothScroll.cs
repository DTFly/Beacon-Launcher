using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Beacon.App.Animations;

/// <summary>
/// 把滚轮滚动从“瞬间跳变”改成短距离缓出。挂到全局 ScrollViewer 样式后，
/// 包括 ListBox 模板内部的 ScrollViewer 在内的所有滚动区域都会生效。
/// 拖动滚动条、触摸拖动和程序化定位保持原生，不叠加平滑。
/// </summary>
public static class SmoothScroll
{
    // Avalonia 原生滚轮一格的距离（DIP）。
    private const double WheelStep = 50;

    // 距离目标小于该值时直接落位，避免无意义的小数抖动。
    private const double SettleThreshold = 0.5;

    // 指数逼近的时间常数：约 200ms 收敛到目标。
    private const double SmoothingSeconds = 0.04;

    private const double ExternalChangeTolerance = 1.0;

    private static readonly ConditionalWeakTable<ScrollViewer, SmoothScrollState> States = new();

    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, ScrollViewer, bool>("Enabled");

    static SmoothScroll()
    {
        EnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnEnabledChanged);
    }

    public static bool GetEnabled(ScrollViewer viewer) => viewer.GetValue(EnabledProperty);

    public static void SetEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.GetNewValue<bool>())
        {
            States.GetValue(viewer, static target => new SmoothScrollState(target));
            return;
        }

        if (States.TryGetValue(viewer, out var state))
        {
            state.Detach();
            States.Remove(viewer);
        }
    }

    private sealed class SmoothScrollState
    {
        private readonly ScrollViewer _viewer;
        private double _targetY;
        private double _lastWrittenY = double.NaN;
        private bool _animating;
        private bool _frameRequested;
        private TimeSpan _lastFrameTime;

        public SmoothScrollState(ScrollViewer viewer)
        {
            _viewer = viewer;
            _targetY = viewer.Offset.Y;
            viewer.AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
            viewer.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            viewer.ScrollChanged += OnScrollChanged;
            viewer.Unloaded += OnUnloaded;
        }

        public void Detach()
        {
            StopAnimation();
            _viewer.RemoveHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelChanged);
            _viewer.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
            _viewer.ScrollChanged -= OnScrollChanged;
            _viewer.Unloaded -= OnUnloaded;
        }

        private double MaxOffsetY => Math.Max(0, _viewer.Extent.Height - _viewer.Viewport.Height);

        private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
        {
            if (!BeaconAnimations.AnimationsEnabled)
                return;

            var deltaY = e.Delta.Y;
            if (Math.Abs(deltaY) < double.Epsilon)
                return;

            // 只让指针下最近、且还能在该方向滚动的区域接管；
            // 内层到边后滚轮会继续交给外层。
            if (!ReferenceEquals(FindScrollTarget(e.Source as Visual, deltaY), _viewer))
                return;

            // 已经由本区域接管后，即使累计目标已到边也要吞掉滚轮，
            // 避免原生滚动在动画收敛前插入一次瞬移。
            e.Handled = true;

            var maxY = MaxOffsetY;
            if (maxY <= 0)
                return;

            if (!_animating)
                _targetY = _viewer.Offset.Y;

            var next = Math.Clamp(_targetY - deltaY * WheelStep, 0, maxY);
            if (Math.Abs(next - _targetY) < 0.01)
                return;

            _targetY = next;
            StartAnimation();
        }

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            // 用户直接操作（点击列表、拖动滚动条、触摸拖动）时立刻交还控制权。
            StopAnimation();
            _targetY = _viewer.Offset.Y;
        }

        private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        {
            var actual = _viewer.Offset.Y;

            if (_animating && Math.Abs(actual - _lastWrittenY) > ExternalChangeTolerance)
            {
                // 不是动画写入的值（拖动、键盘、程序化定位），立即停止并接受新位置。
                StopAnimation();
                _targetY = actual;
                return;
            }

            if (!_animating)
                _targetY = actual;
        }

        private void OnUnloaded(object? sender, RoutedEventArgs e)
        {
            StopAnimation();
            _targetY = _viewer.Offset.Y;
        }

        private void StartAnimation()
        {
            if (_animating)
                return;

            _animating = true;
            _lastFrameTime = default;
            ScheduleFrame();
        }

        private void StopAnimation()
        {
            _animating = false;
        }

        private void ScheduleFrame()
        {
            if (_frameRequested)
                return;

            var topLevel = TopLevel.GetTopLevel(_viewer);
            if (topLevel is null)
            {
                StopAnimation();
                return;
            }

            _frameRequested = true;
            topLevel.RequestAnimationFrame(OnAnimationFrame);
        }

        private void OnAnimationFrame(TimeSpan timestamp)
        {
            _frameRequested = false;
            if (!_animating)
                return;

            var current = _viewer.Offset.Y;
            var maxY = MaxOffsetY;
            _targetY = Math.Clamp(_targetY, 0, maxY);
            var remaining = _targetY - current;

            if (Math.Abs(remaining) < SettleThreshold)
            {
                SetOffset(_targetY);
                StopAnimation();
                return;
            }

            var seconds = _lastFrameTime == default
                ? 1.0 / 60.0
                : Math.Clamp((timestamp - _lastFrameTime).TotalSeconds, 0.001, 0.05);
            _lastFrameTime = timestamp;

            var alpha = 1 - Math.Exp(-seconds / SmoothingSeconds);
            var next = current + remaining * alpha;
            if (Math.Abs(_targetY - next) < 0.01)
                next = _targetY;

            SetOffset(next);
            ScheduleFrame();
        }

        private void SetOffset(double y)
        {
            _lastWrittenY = y;
            _viewer.SetCurrentValue(
                ScrollViewer.OffsetProperty,
                new Vector(_viewer.Offset.X, y));
        }

        private static ScrollViewer? FindScrollTarget(Visual? source, double deltaY)
        {
            for (var visual = source; visual is not null; visual = visual.GetVisualParent())
            {
                if (visual is ScrollViewer viewer && CanScroll(viewer, deltaY))
                    return viewer;
            }

            return null;
        }

        private static bool CanScroll(ScrollViewer viewer, double deltaY)
        {
            var maxY = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
            if (maxY <= 0.5)
                return false;

            var offsetY = viewer.Offset.Y;
            return deltaY > 0
                ? offsetY > 0.5
                : offsetY < maxY - 0.5;
        }
    }
}
