using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Beacon.App.Animations.PageTransitions;

namespace Beacon.App.Animations;

public static class BeaconAnimations
{
    private const uint SpiGetClientAreaAnimation = 0x1042;

    /// <summary>
    /// 遵循 Windows“显示动画”辅助功能设置；关闭后所有代码驱动动画立即完成。
    /// </summary>
    public static bool AnimationsEnabled { get; } = QueryAnimationsEnabled();

    public static readonly TimeSpan PressDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(100) : TimeSpan.Zero;

    public static readonly TimeSpan HoverDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(140) : TimeSpan.Zero;

    public static readonly TimeSpan SelectionDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(220) : TimeSpan.Zero;

    /// <summary>详情页从右侧铺满内容区的时长。</summary>
    public static readonly TimeSpan DetailRevealDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(400) : TimeSpan.Zero;

    /// <summary>
    /// 详情页大位移使用正弦缓出：启动仍然利落，末端减速更均匀，不会在贴边前长时间缓慢爬行。
    /// </summary>
    public static SineEaseOut DetailRevealEasing { get; } = new();

    public static readonly TimeSpan PageDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;

    public static readonly TimeSpan OverlayDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(160) : TimeSpan.Zero;

    /// <summary>列表首次加载完成时，逐行淡入并轻微上浮。</summary>
    public static readonly TimeSpan ListRevealDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;

    public const int ListRevealStaggerMilliseconds = 30;
    public const int ListRevealMaxStaggerIndex = 12;
    public const double ListRevealOffset = 8;

    public const double PageSlideOffset = 10;

    public static CubicEaseOut StandardEasing { get; } = new();

    private static readonly Transitions VerticalSlideTransitions =
        Slide(TranslateTransform.YProperty);

    private static readonly Transitions HorizontalSlideTransitions =
        Slide(TranslateTransform.XProperty);

    public static Transitions VerticalSlide() => VerticalSlideTransitions;

    public static Transitions HorizontalSlide() => HorizontalSlideTransitions;

    public static IPageTransition PageSlideFade() => new SlideFadePageTransition();

    private static Transitions Slide(AvaloniaProperty<double> property)
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = property,
                Duration = SelectionDuration,
                Easing = StandardEasing,
            },
        };
    }

    private static bool QueryAnimationsEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return true;

        try
        {
            return SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var enabled, 0)
                   && enabled != 0;
        }
        catch
        {
            return true;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(
        uint uiAction,
        uint uiParam,
        out int pvParam,
        uint fWinIni);
}
