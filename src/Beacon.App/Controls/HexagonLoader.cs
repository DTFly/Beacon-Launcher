using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Beacon.App.Animations;

namespace Beacon.App.Controls;

/// <summary>
/// Beacon 六边形加载动效：描边 → 落到中心 → 分裂 → 停留 → 收回 → 折成三角形 →
/// 旋转收缩到中心 → 笔尖回到顶点。只使用几何绘制，不触发布局。
/// </summary>
public sealed class HexagonLoader : Control
{
    private const double IntroDuration = 0.15;
    private const double TraceStart = 0.00;
    private const double TraceDuration = 1.10;
    private const double DropStart = 1.10;
    private const double DropDuration = 0.22;
    private const double SplitStart = 1.32;
    private const double SplitDuration = 0.32;
    private const double HoldStart = 1.64;
    private const double HoldDuration = 0.25;
    private const double RetractStart = 1.89;
    private const double RetractDuration = 0.28;
    private const double FoldStart = 2.114;
    private const double FoldDuration = 0.42;
    private const double SpiralStart = 2.534;
    private const double SpiralDuration = 0.45;
    private const double RiseStart = 2.984;
    private const double RiseDuration = 0.22;
    private const double CycleDuration = 3.204;

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private Window? _window;
    private bool _attached;
    private double _lastTime;
    private double _cycleTime;
    private double _introRemaining = IntroDuration;

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<HexagonLoader, IBrush?>(nameof(Stroke), Brushes.Black);

    public static readonly StyledProperty<double> StrokeThicknessRatioProperty =
        AvaloniaProperty.Register<HexagonLoader, double>(
            nameof(StrokeThicknessRatio),
            0.05);

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<HexagonLoader, bool>(nameof(IsActive), true);

    static HexagonLoader()
    {
        AffectsRender<HexagonLoader>(
            StrokeProperty,
            StrokeThicknessRatioProperty,
            IsActiveProperty);
    }

    public HexagonLoader()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _timer.Tick += OnTick;
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThicknessRatio
    {
        get => GetValue(StrokeThicknessRatioProperty);
        set => SetValue(StrokeThicknessRatioProperty, value);
    }

    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>从头播放一轮；切换下载子界面时调用。</summary>
    public void Restart()
    {
        _clock.Restart();
        _lastTime = 0;
        _cycleTime = 0;
        _introRemaining = IntroDuration;
        InvalidateVisual();
        UpdateTimer();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;

        if (TopLevel.GetTopLevel(this) is Window window)
        {
            _window = window;
            _window.PropertyChanged += OnWindowPropertyChanged;
        }

        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        _timer.Stop();

        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsActiveProperty || change.Property == IsVisibleProperty)
        {
            UpdateTimer();
            InvalidateVisual();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty ||
            e.Property == Window.IsActiveProperty)
        {
            UpdateTimer();
        }
    }

    private void UpdateTimer()
    {
        // IsEffectivelyVisible 还要考虑到父级被隐藏的情况，避免不可见的加载动画继续占用渲染。
        var shouldRun = _attached
            && IsActive
            && IsEffectivelyVisible
            && BeaconAnimations.AnimationsEnabled
            && _window is { WindowState: not WindowState.Minimized, IsActive: true };

        if (!shouldRun)
        {
            _timer.Stop();
            return;
        }

        // 暂停期间时钟仍在走，恢复时跳过这段时间，动画从停下的位置继续。
        _lastTime = _clock.Elapsed.TotalSeconds;
        if (!_timer.IsEnabled)
            _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible)
        {
            _timer.Stop();
            return;
        }

        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Max(0, now - _lastTime);
        _lastTime = now;

        if (_introRemaining > 0)
        {
            var used = Math.Min(dt, _introRemaining);
            _introRemaining -= used;
            dt -= used;
            if (_introRemaining <= 0)
            {
                _introRemaining = 0;
                _cycleTime = 0;
            }
        }

        if (dt > 0)
        {
            _cycleTime += dt;
            while (_cycleTime >= CycleDuration)
                _cycleTime -= CycleDuration;
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 2 || Stroke is null)
            return;

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = size * 0.42;
        var thickness = Math.Max(1, size * StrokeThicknessRatio);
        var pen = new Pen(Stroke, thickness)
        {
            LineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };

        var vertices = new Point[6];
        for (var i = 0; i < vertices.Length; i++)
        {
            var angle = -Math.PI / 2 + i * Math.PI / 3;
            vertices[i] = new Point(
                center.X + radius * Math.Cos(angle),
                center.Y + radius * Math.Sin(angle));
        }

        if (!IsActive || !BeaconAnimations.AnimationsEnabled)
        {
            DrawFullIcon(context, pen, center, vertices);
            return;
        }

        if (_introRemaining > 0)
        {
            DrawDot(
                context,
                Stroke,
                vertices[0],
                thickness,
                1 - (_introRemaining / IntroDuration));
            return;
        }

        var t = _cycleTime;

        if (t < DropStart)
        {
            var points = BuildTrace(vertices, Progress(t, TraceStart, TraceDuration));
            DrawOpenPolyline(context, pen, points);
            DrawDot(context, Stroke, points[^1], thickness, 1);
            return;
        }

        if (t < SplitStart)
        {
            DrawClosedPolyline(context, pen, vertices);
            var tip = Lerp(
                vertices[0],
                center,
                EaseIn(Progress(t, DropStart, DropDuration)));
            DrawLine(context, pen, vertices[0], tip);
            DrawDot(context, Stroke, tip, thickness, 1);
            return;
        }

        if (t < HoldStart)
        {
            DrawClosedPolyline(context, pen, vertices);
            var p = EaseOut(Progress(t, SplitStart, SplitDuration));
            var tip3 = Lerp(center, vertices[2], p);
            var tip5 = Lerp(center, vertices[4], p);

            DrawLine(context, pen, center, vertices[0]);
            DrawLine(context, pen, center, tip3);
            DrawLine(context, pen, center, tip5);

            DrawDot(context, Stroke, tip3, thickness, 1);
            DrawDot(context, Stroke, tip5, thickness, 1);
            return;
        }

        if (t < RetractStart)
        {
            DrawFullIcon(context, pen, center, vertices);

            var hold = Progress(t, HoldStart, HoldDuration);
            var dotOpacity = 1 - Math.Clamp(hold / 0.6, 0, 1);
            if (dotOpacity > 0)
            {
                DrawDot(context, Stroke, vertices[2], thickness, dotOpacity);
                DrawDot(context, Stroke, vertices[4], thickness, dotOpacity);
            }
            return;
        }

        // 收回与折叠可以重叠：外层顶点一边收回，六边形一边折成三角形。
        var fold = EaseInOut(Progress(t, FoldStart, FoldDuration));
        var odd1 = Lerp(vertices[0], vertices[1], fold);
        var odd3 = Lerp(vertices[2], vertices[3], fold);
        var odd5 = Lerp(vertices[4], vertices[5], fold);
        var current = new[]
        {
            odd1, vertices[1],
            odd3, vertices[3],
            odd5, vertices[5],
        };

        if (t < SpiralStart)
        {
            DrawClosedPolyline(context, pen, current);

            var retract = Progress(t, RetractStart, RetractDuration);
            if (retract < 1)
            {
                var inner1 = Lerp(center, odd1, EaseIn(retract));
                var inner3 = Lerp(center, odd3, EaseIn(retract));
                var inner5 = Lerp(center, odd5, EaseIn(retract));

                DrawLine(context, pen, inner1, odd1);
                DrawLine(context, pen, inner3, odd3);
                DrawLine(context, pen, inner5, odd5);
            }
            return;
        }

        if (t < RiseStart)
        {
            var p = EaseIn(Progress(t, SpiralStart, SpiralDuration));
            var angle = -Math.PI / 3 * p;
            var scale = 1 - p;
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            var points = new Point[3];

            for (var i = 0; i < points.Length; i++)
            {
                var source = vertices[1 + i * 2];
                var dx = source.X - center.X;
                var dy = source.Y - center.Y;
                var rx = dx * cos - dy * sin;
                var ry = dx * sin + dy * cos;
                points[i] = new Point(
                    center.X + rx * scale,
                    center.Y + ry * scale);
            }

            DrawClosedPolyline(context, pen, points);
            DrawDot(
                context,
                Stroke,
                center,
                thickness,
                Math.Clamp((t - SpiralStart) / 0.15, 0, 1));
            return;
        }

        var rise = EaseOut(Progress(t, RiseStart, RiseDuration));
        DrawDot(context, Stroke, Lerp(center, vertices[0], rise), thickness, 1);
    }

    private static void DrawFullIcon(
        DrawingContext context,
        Pen pen,
        Point center,
        Point[] vertices)
    {
        DrawClosedPolyline(context, pen, vertices);
        DrawLine(context, pen, center, vertices[0]);
        DrawLine(context, pen, center, vertices[2]);
        DrawLine(context, pen, center, vertices[4]);
    }

    private static void DrawLine(DrawingContext context, Pen pen, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        if (dx * dx + dy * dy >= 0.0001)
            context.DrawLine(pen, start, end);
    }

    private static void DrawClosedPolyline(
        DrawingContext context,
        Pen pen,
        IReadOnlyList<Point> points)
    {
        var filtered = FilterRepeated(points);
        if (filtered.Count > 1 && Distance(filtered[0], filtered[^1]) <= 0.01)
            filtered.RemoveAt(filtered.Count - 1);
        if (filtered.Count < 2)
            return;

        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(filtered[0], false);
            for (var i = 1; i < filtered.Count; i++)
                geometryContext.LineTo(filtered[i]);
            geometryContext.EndFigure(true);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private static void DrawOpenPolyline(
        DrawingContext context,
        Pen pen,
        IReadOnlyList<Point> points)
    {
        var filtered = FilterRepeated(points);
        if (filtered.Count < 2)
            return;

        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(filtered[0], false);
            for (var i = 1; i < filtered.Count; i++)
                geometryContext.LineTo(filtered[i]);
            geometryContext.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

    private static List<Point> FilterRepeated(IReadOnlyList<Point> points)
    {
        var result = new List<Point>(points.Count);

        foreach (var point in points)
        {
            if (result.Count == 0 || Distance(result[^1], point) > 0.01)
                result.Add(point);
        }

        return result;
    }

    private static void DrawDot(
        DrawingContext context,
        IBrush brush,
        Point center,
        double thickness,
        double opacity)
    {
        if (opacity <= 0)
            return;

        var radius = Math.Max(0.75, thickness * 0.5);

        using (context.PushOpacity(Math.Clamp(opacity, 0, 1)))
            context.DrawEllipse(brush, null, center, radius, radius);
    }

    private static double Progress(double time, double start, double duration)
        => Math.Clamp((time - start) / duration, 0, 1);

    private static double EaseIn(double t) => t * t;

    private static double EaseOut(double t) => 1 - (1 - t) * (1 - t);

    private static double EaseInOut(double t)
        => t < 0.5
            ? 2 * t * t
            : 1 - 2 * (1 - t) * (1 - t);

    private static Point Lerp(Point from, Point to, double t)
        => new(
            from.X + (to.X - from.X) * t,
            from.Y + (to.Y - from.Y) * t);

    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static List<Point> BuildTrace(Point[] vertices, double progress)
    {
        var points = new List<Point>(8) { vertices[0] };
        var remaining = Math.Clamp(progress, 0, 1) * vertices.Length;
        var segment = 0;

        while (remaining >= 1 && segment < vertices.Length)
        {
            segment++;
            points.Add(vertices[segment % vertices.Length]);
            remaining -= 1;
        }

        if (segment < vertices.Length && remaining > 0)
        {
            var from = vertices[segment % vertices.Length];
            var to = vertices[(segment + 1) % vertices.Length];
            points.Add(Lerp(from, to, remaining));
        }

        return points;
    }
}
