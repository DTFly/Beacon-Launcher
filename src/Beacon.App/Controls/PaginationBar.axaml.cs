using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace Beacon.App.Controls;

/// <summary>
/// 通用分页条：上一页、当前页、下一页。
/// 只负责显示和发出命令，分页数据与加载逻辑由使用它的页面维护。
/// </summary>
public partial class PaginationBar : UserControl
{
    public static readonly StyledProperty<string?> PageTextProperty =
        AvaloniaProperty.Register<PaginationBar, string?>(nameof(PageText), "第 1 页");

    public static readonly StyledProperty<bool> CanGoPreviousProperty =
        AvaloniaProperty.Register<PaginationBar, bool>(nameof(CanGoPrevious));

    public static readonly StyledProperty<bool> CanGoNextProperty =
        AvaloniaProperty.Register<PaginationBar, bool>(nameof(CanGoNext));

    public static readonly StyledProperty<ICommand?> PreviousCommandProperty =
        AvaloniaProperty.Register<PaginationBar, ICommand?>(nameof(PreviousCommand));

    public static readonly StyledProperty<ICommand?> NextCommandProperty =
        AvaloniaProperty.Register<PaginationBar, ICommand?>(nameof(NextCommand));

    public PaginationBar()
    {
        InitializeComponent();
    }

    public string? PageText
    {
        get => GetValue(PageTextProperty);
        set => SetValue(PageTextProperty, value);
    }

    public bool CanGoPrevious
    {
        get => GetValue(CanGoPreviousProperty);
        set => SetValue(CanGoPreviousProperty, value);
    }

    public bool CanGoNext
    {
        get => GetValue(CanGoNextProperty);
        set => SetValue(CanGoNextProperty, value);
    }

    public ICommand? PreviousCommand
    {
        get => GetValue(PreviousCommandProperty);
        set => SetValue(PreviousCommandProperty, value);
    }

    public ICommand? NextCommand
    {
        get => GetValue(NextCommandProperty);
        set => SetValue(NextCommandProperty, value);
    }
}
