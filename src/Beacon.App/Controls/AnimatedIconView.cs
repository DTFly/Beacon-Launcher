using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Labs.AnimatedImage;
using Avalonia.Media;
using Avalonia.Threading;

namespace Beacon.App.Controls;

/// <summary>
/// 轻量动图播放控件：按帧自身的延迟逐帧切换，只重绘自身。
/// 相比通用动图控件，避免持续按屏幕刷新率合成，适合列表里同时显示多张动图。
/// </summary>
public sealed class AnimatedIconView : Control
{
    private const int MinDelayMilliseconds = 30;
    private const int MaxDelayMilliseconds = 1000;

    public static readonly StyledProperty<IAnimatedBitmap?> SourceProperty =
        AvaloniaProperty.Register<AnimatedIconView, IAnimatedBitmap?>(nameof(Source));

    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<AnimatedIconView, bool>(nameof(IsPlaying), true);

    private readonly DispatcherTimer _timer;
    private Window? _window;
    private bool _attached;
    private int _frameIndex;

    static AnimatedIconView()
    {
        AffectsRender<AnimatedIconView>(SourceProperty);
    }

    public AnimatedIconView()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render);
        _timer.Tick += OnTick;
    }

    public IAnimatedBitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public bool IsPlaying
    {
        get => GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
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

        StartFromFirstFrame();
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

        if (change.Property == SourceProperty)
        {
            StartFromFirstFrame();
            InvalidateVisual();
        }
        else if (change.Property == IsPlayingProperty)
        {
            if (IsPlaying)
                StartFromFirstFrame();
            else
                _timer.Stop();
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

    private void StartFromFirstFrame()
    {
        _frameIndex = 0;

        if (CanRun())
        {
            SetNextInterval();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        InvalidateVisual();
    }

    private void UpdateTimer()
    {
        if (CanRun())
        {
            if (!_timer.IsEnabled)
            {
                SetNextInterval();
                _timer.Start();
            }
        }
        else
        {
            _timer.Stop();
        }
    }

    private bool CanRun()
    {
        var source = Source;
        return _attached
            && IsPlaying
            && source is { IsInitialized: true, FrameCount: > 1 }
            && _window is { WindowState: not WindowState.Minimized, IsActive: true };
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var source = Source;
        if (!CanRun() || source is null)
        {
            _timer.Stop();
            return;
        }

        _frameIndex = (_frameIndex + 1) % source.FrameCount;
        SetNextInterval();
        InvalidateVisual();
    }

    private void SetNextInterval()
    {
        var source = Source;
        var delay = 100;
        if (source is not null && source.Delays.Count > 0)
            delay = source.Delays[_frameIndex % source.Delays.Count];

        _timer.Interval = TimeSpan.FromMilliseconds(
            Math.Clamp(delay, MinDelayMilliseconds, MaxDelayMilliseconds));
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var source = Source;
        if (source is null || source.FrameCount == 0)
            return;

        var frame = source.Frames[_frameIndex % source.FrameCount];
        if (frame.PixelSize.Width <= 0 || frame.PixelSize.Height <= 0)
            return;

        var frameWidth = frame.PixelSize.Width;
        var frameHeight = frame.PixelSize.Height;
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var scale = Math.Min(Bounds.Width / frameWidth, Bounds.Height / frameHeight);
        var width = frameWidth * scale;
        var height = frameHeight * scale;
        var destination = new Rect(
            (Bounds.Width - width) / 2,
            (Bounds.Height - height) / 2,
            width,
            height);

        context.DrawImage(frame, destination);
    }
}
