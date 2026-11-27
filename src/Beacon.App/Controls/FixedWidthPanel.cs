using Avalonia;
using Avalonia.Controls;

namespace Beacon.App.Controls;

/// <summary>
/// 用固定宽度排版内容，自身只随父容器伸缩并裁切多出的部分。
/// 下载页的卡片在详情动画中改变宽度时，内部控件保持原布局，不会被挤压重排。
/// </summary>
public sealed class FixedWidthPanel : Panel
{
    public static readonly StyledProperty<double> FullWidthProperty =
        AvaloniaProperty.Register<FixedWidthPanel, double>(nameof(FullWidth), double.NaN);

    public static readonly StyledProperty<double> InsetProperty =
        AvaloniaProperty.Register<FixedWidthPanel, double>(nameof(Inset));

    static FixedWidthPanel()
    {
        AffectsMeasure<FixedWidthPanel>(FullWidthProperty, InsetProperty);
        AffectsArrange<FixedWidthPanel>(FullWidthProperty, InsetProperty);
    }

    public FixedWidthPanel()
    {
        ClipToBounds = true;
    }

    /// <summary>内容排版使用的完整宽度；NaN 时退回当前可用宽度。</summary>
    public double FullWidth
    {
        get => GetValue(FullWidthProperty);
        set => SetValue(FullWidthProperty, value);
    }

    /// <summary>从完整宽度中扣除的边框宽度，保证内容和卡片展开后的内宽一致。</summary>
    public double Inset
    {
        get => GetValue(InsetProperty);
        set => SetValue(InsetProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return default;

        var width = ResolveWidth(availableSize.Width);
        var child = Children[0];
        child.Measure(new Size(width, availableSize.Height));

        return new Size(
            Math.Min(width, double.IsFinite(availableSize.Width) ? availableSize.Width : width),
            child.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count > 0)
            Children[0].Arrange(new Rect(0, 0, ResolveWidth(finalSize.Width), finalSize.Height));

        return finalSize;
    }

    private double ResolveWidth(double fallback)
    {
        if (!double.IsFinite(FullWidth) || FullWidth <= 0)
            return Math.Max(0, fallback);

        return Math.Max(0, FullWidth - Inset);
    }
}
