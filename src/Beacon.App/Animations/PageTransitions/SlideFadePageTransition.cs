using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Styling;

namespace Beacon.App.Animations.PageTransitions;

/// <summary>
/// 页面切换：旧页面淡出，新页面淡入并轻微上/下滑入。
/// 只动画 Opacity 和 RenderTransform，不触发布局。
/// </summary>
public sealed class SlideFadePageTransition : IPageTransition
{
    private long _generation;

    public async Task Start(
        Visual? from,
        Visual? to,
        bool forward,
        CancellationToken cancellationToken)
    {
        var generation = System.Threading.Interlocked.Increment(ref _generation);

        if (from is null && to is null)
            return;

        if (!BeaconAnimations.AnimationsEnabled)
        {
            if (from is not null)
                from.Opacity = 0;
            if (to is not null)
                to.Opacity = 1;
            return;
        }

        var tasks = new List<Task>();
        TranslateTransform? fromTranslate = null;
        if (from is not null)
        {
            fromTranslate = new TranslateTransform();
            from.RenderTransform = fromTranslate;
            tasks.Add(FadeAsync(from, from.Opacity, 0, cancellationToken));
            tasks.Add(SlideAsync(
                fromTranslate,
                0,
                forward ? -BeaconAnimations.PageSlideOffset : BeaconAnimations.PageSlideOffset,
                cancellationToken));
        }

        TranslateTransform? translate = null;
        if (to is not null)
        {
            var offset = forward
                ? BeaconAnimations.PageSlideOffset
                : -BeaconAnimations.PageSlideOffset;
            translate = new TranslateTransform(0, offset);
            to.RenderTransform = translate;
            to.Opacity = 0;

            tasks.Add(FadeAsync(to, 0, 1, cancellationToken));
            tasks.Add(SlideAsync(translate, offset, 0, cancellationToken));
        }

        try
        {
            await Task.WhenAll(tasks);
        }
        finally
        {
            // 只允许最后一次过渡落位；被取消的旧过渡不能覆盖新页面状态。
            if (generation == System.Threading.Volatile.Read(ref _generation))
            {
                if (from is not null)
                {
                    from.Opacity = 0;
                    from.RenderTransform = null;
                }

                if (to is not null)
                {
                    to.Opacity = 1;
                    to.RenderTransform = null;
                }
            }
        }
    }

    private static Task FadeAsync(
        Visual target,
        double from,
        double to,
        CancellationToken cancellationToken)
        => new Animation
        {
            Duration = BeaconAnimations.PageDuration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters = { new Setter(Visual.OpacityProperty, from) },
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters = { new Setter(Visual.OpacityProperty, to) },
                },
            },
        }.RunAsync(target, cancellationToken);

    private static Task SlideAsync(
        TranslateTransform transform,
        double from,
        double to,
        CancellationToken cancellationToken)
        => new Animation
        {
            Duration = BeaconAnimations.PageDuration,
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters = { new Setter(TranslateTransform.YProperty, from) },
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters = { new Setter(TranslateTransform.YProperty, to) },
                },
            },
        }.RunAsync(transform, cancellationToken);
}
