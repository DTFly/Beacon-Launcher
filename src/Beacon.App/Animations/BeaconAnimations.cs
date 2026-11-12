using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Layout;
using Avalonia.Media;

namespace Beacon.App.Animations;

public static class BeaconAnimations
{
    private const uint SpiGetClientAreaAnimation = 0x1042;

    /// <summary>
    /// 遵循 Windows“显示动画”辅助功能设置；关闭后所有代码驱动动画立即完成。
    /// </summary>
    public static bool AnimationsEnabled { get; } = QueryAnimationsEnabled();

    public static readonly TimeSpan PressDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(90) : TimeSpan.Zero;

    public static readonly TimeSpan HoverDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(140) : TimeSpan.Zero;

    public static readonly TimeSpan SelectionDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(220) : TimeSpan.Zero;

    // 宽度动画必然触发布局；比其他动画更短，减少每帧重排时间。
    public static readonly TimeSpan SidebarDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(260) : TimeSpan.Zero;

    public static readonly TimeSpan PageDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;

    public static readonly TimeSpan ModalDuration =
        AnimationsEnabled ? TimeSpan.FromMilliseconds(160) : TimeSpan.Zero;

    private static readonly Transitions HorizontalSlideTransitions =
        Slide(TranslateTransform.XProperty);

    private static readonly Transitions VerticalSlideTransitions =
        Slide(TranslateTransform.YProperty);

    private static readonly Transitions WidthTransitions = CreateWidth();
    private static readonly Transitions OpacityTransitions = CreateOpacity();
    private static readonly Transitions ScaleTransitions = CreateScale();
    private static readonly Transitions DetailsPanelTransitions = CreateDetailsPanel();
    private static readonly Transitions LoaderPanelTransitions = CreateLoaderPanel();
    private static readonly Transitions ChevronTransitions = CreateChevron();

    public static Transitions HorizontalSlide() => HorizontalSlideTransitions;

    public static Transitions VerticalSlide() => VerticalSlideTransitions;

    public static Transitions SidebarWidth() => WidthTransitions;

    public static Transitions Opacity() => OpacityTransitions;

    public static Transitions Scale() => ScaleTransitions;

    /// <summary>
    /// 下载页详情卡的宽度、间距和透明度；横向位移由 HorizontalSlide 负责。
    /// </summary>
    public static Transitions DetailsPanel() => DetailsPanelTransitions;

    /// <summary>
    /// 下载页加载器下拉框的高度和透明度。
    /// </summary>
    public static Transitions LoaderPanel() => LoaderPanelTransitions;

    /// <summary>
    /// 加载器下拉框右侧箭头的旋转。
    /// </summary>
    public static Transitions Chevron() => ChevronTransitions;

    public static IPageTransition PageFade() => new CrossFade(PageDuration);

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
                Easing = new CubicEaseOut(),
            },
        };
    }

    private static Transitions CreateWidth()
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = Layoutable.WidthProperty,
                Duration = SidebarDuration,
                Easing = new CubicEaseOut(),
            },
        };
    }

    private static Transitions CreateOpacity()
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = ModalDuration,
                Easing = new CubicEaseOut(),
            },
        };
    }

    private static Transitions CreateLoaderPanel()
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = Layoutable.MaxHeightProperty,
                Duration = SelectionDuration,
                Easing = new CubicEaseOut(),
            },
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = SelectionDuration,
                Easing = new CubicEaseOut(),
            },
        };
    }

    private static Transitions CreateChevron()
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = RotateTransform.AngleProperty,
                Duration = SelectionDuration,
                Easing = new CubicEaseOut(),
            },
        };
    }

    private static Transitions CreateDetailsPanel()
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = Layoutable.WidthProperty,
                Duration = SelectionDuration,
                Easing = new CubicEaseOut(),
            },
            new ThicknessTransition
            {
                Property = Layoutable.MarginProperty,
                Duration = SelectionDuration,
                Easing = new CubicEaseOut(),
            },
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = SelectionDuration,
                Easing = new CubicEaseOut(),
            },
        };
    }

    private static Transitions CreateScale()
    {
        if (!AnimationsEnabled)
            return new Transitions();

        return new Transitions
        {
            new DoubleTransition
            {
                Property = ScaleTransform.ScaleXProperty,
                Duration = ModalDuration,
                Easing = new CubicEaseOut(),
            },
            new DoubleTransition
            {
                Property = ScaleTransform.ScaleYProperty,
                Duration = ModalDuration,
                Easing = new CubicEaseOut(),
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
