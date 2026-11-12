using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Beacon.App.Animations;
using Beacon.App.Services;
using Beacon.App.Views.Account;
using Beacon.App.Views.Download;
using Beacon.App.Views.Home;
using Beacon.App.Views.Instance;
using Beacon.App.Views.Settings;
using Beacon.Core.Auth;
using Beacon.Core.Java;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.App.Views;

public partial class MainWindow : Window
{
    private const double NavButtonWidth = 96;
    private const double NavSpacing = 10;

    private static readonly double[] SidebarWidths = [300, 110, 280, 260];

    private readonly WindowSizeStore _windowSizeStore = new();
    private readonly LauncherContext _context;
    private readonly HomeSidebarView _homeSidebar;
    private readonly HomeView _homeView;
    private readonly DownloadSidebarView _downloadSidebar;
    private readonly DownloadView _downloadView;
    private readonly SettingsView _settingsView;
    private readonly SettingsSidebarView _settingsSidebar;
    private readonly Button[] _navButtons;
    private readonly Control[] _pages;
    private readonly Control[] _sidebarContents;
    private TranslateTransform? _navIndicatorTransform;
    private int _selectedNavIndex;
    private int _modalVersion;
    private bool _initialized;
    private bool _launching;

    public MainWindow()
    {
        InitializeComponent();

        if (_windowSizeStore.Load() is { } savedSize)
        {
            Width = savedSize.Width;
            Height = savedSize.Height;
        }

        _context = new LauncherContext();
        _homeSidebar = new HomeSidebarView();
        _homeView = new HomeView();
        _downloadSidebar = new DownloadSidebarView();
        _downloadView = new DownloadView(_context);
        _settingsView = new SettingsView(_context);
        _settingsSidebar = new SettingsSidebarView();

        _navButtons = [HomeNavButton, DownloadNavButton, SettingsNavButton, MoreNavButton];
        _pages =
        [
            _homeView,
            _downloadView,
            _settingsView,
            new Panel(),
        ];
        _sidebarContents =
        [
            _homeSidebar,
            _downloadSidebar,
            _settingsSidebar,
            new Panel(),
        ];

        _downloadSidebar.SelectionChanged += OnDownloadSectionChanged;
        _downloadView.ShowSection(_downloadSidebar.SelectedSection);

        _settingsSidebar.SelectionChanged += OnSettingsSectionChanged;
        _settingsView.ShowSection(_settingsSidebar.SelectedSection);

        _homeSidebar.AccountRequested += OnAccountRequested;
        _homeSidebar.LaunchRequested += OnLaunchRequested;
        _homeSidebar.InstanceSelectRequested += OnInstanceRequested;
        _homeSidebar.InstanceManageRequested += OnInstanceRequested;
        _context.StateChanged += OnContextStateChanged;
        Loaded += OnLoaded;

        Sidebar.Transitions = BeaconAnimations.SidebarWidth();
        SidebarHost.PageTransition = BeaconAnimations.PageFade();
        PageHost.PageTransition = BeaconAnimations.PageSlideFade();

        ModalLayer.Transitions = BeaconAnimations.Opacity();
        var modalScale = new ScaleTransform(1, 1)
        {
            Transitions = BeaconAnimations.Scale(),
        };
        ModalPanel.RenderTransform = modalScale;
        ModalPanel.RenderTransformOrigin =
            new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        if (NavIndicator.RenderTransform is TranslateTransform transform)
        {
            transform.Transitions = BeaconAnimations.HorizontalSlide();
            _navIndicatorTransform = transform;
        }

        // 鼠标第 4 键（XButton1）统一返回：冒泡阶段监听并带 handledEventsToo，
        // 即使子控件先处理了指针事件也能收到，所有页面共用这一处逻辑。
        AddHandler(
            PointerPressedEvent,
            OnBackButtonPressed,
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        SelectNav(0);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        if (OperatingSystem.IsWindows())
            Win32Properties.SetWindowCornerPreference(this, Win32Properties.WindowCornerPreference.Round);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _windowSizeStore.Save(Width, Height);
        base.OnClosing(e);
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;
        _homeView.SetStatus("正在扫描本机实例...");

        try
        {
            await _context.InitializeAsync();
            UpdateHomeState();
            _homeView.SetStatus("就绪。");
        }
        catch (Exception ex)
        {
            _homeView.SetStatus($"初始化失败：{ex.Message}", isError: true);
        }
    }

    private void OnAccountRequested(object? sender, EventArgs e) => OpenAccountView();

    private void OnInstanceRequested(object? sender, EventArgs e) => OpenInstanceView();

    private void OnContextStateChanged(object? sender, EventArgs e) => UpdateHomeState();

    private void OnDownloadSectionChanged(object? sender, EventArgs e)
        => _downloadView.ShowSection(_downloadSidebar.SelectedSection);

    private void OnSettingsSectionChanged(object? sender, EventArgs e)
        => _settingsView.ShowSection(_settingsSidebar.SelectedSection);

    private void OnBackButtonPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind !=
            PointerUpdateKind.XButton1Pressed)
        {
            return;
        }

        e.Handled = true;
        NavigateBack();
    }

    private void NavigateBack()
    {
        // 弹窗优先关闭；否则回到主页；已经在主页时不动作。
        if (ModalLayer.IsVisible)
        {
            CloseModal();
            return;
        }

        if (_selectedNavIndex != 0)
            SelectNav(0);
    }

    private void OpenAccountView()
    {
        var view = new AccountView(_context);
        view.CloseRequested += (_, _) => CloseModal();
        ShowModal("账号", view, 420);
    }

    private void OpenInstanceView()
    {
        var view = new InstanceView(_context);
        view.CloseRequested += (_, _) => CloseModal();
        ShowModal("实例", view, 360);
    }

    private void ShowModal(string title, Control content, double height)
    {
        _modalVersion++;
        var wasVisible = ModalLayer.IsVisible;

        ModalTitleText.Text = title;
        ModalPanel.Height = height;
        ModalHost.Content = content;

        if (wasVisible)
        {
            ModalLayer.Opacity = 1;
            SetModalScale(1);
            return;
        }

        ModalLayer.Opacity = 0;
        SetModalScale(0.97);
        ModalLayer.IsVisible = true;

        Dispatcher.UIThread.Post(() =>
        {
            ModalLayer.Opacity = 1;
            SetModalScale(1);
        });
    }

    private void CloseModal()
    {
        if (!ModalLayer.IsVisible)
        {
            ModalHost.Content = null;
            UpdateHomeState();
            return;
        }

        var version = ++_modalVersion;
        ModalLayer.Opacity = 0;
        SetModalScale(0.97);
        _ = HideModalAsync(version);
    }

    private async Task HideModalAsync(int version)
    {
        if (BeaconAnimations.ModalDuration > TimeSpan.Zero)
            await Task.Delay(BeaconAnimations.ModalDuration);

        if (version != _modalVersion)
            return;

        ModalLayer.IsVisible = false;
        ModalHost.Content = null;
        ModalLayer.Opacity = 1;
        SetModalScale(1);
        UpdateHomeState();
    }

    private void SetModalScale(double value)
    {
        if (ModalPanel.RenderTransform is ScaleTransform scale)
        {
            scale.ScaleX = value;
            scale.ScaleY = value;
        }
    }

    private void OnModalCloseClick(object? sender, RoutedEventArgs e) => CloseModal();

    private async void OnLaunchRequested(object? sender, EventArgs e)
    {
        if (_launching)
            return;

        if (_context.SelectedAccount is not { } account)
        {
            _homeView.SetStatus("请先添加并选择账号。", isError: true);
            OpenAccountView();
            return;
        }

        if (_context.SelectedFolder is not { Exists: true } folder ||
            _context.SelectedVersion is not { } version)
        {
            _homeView.SetStatus("请先选择可用的实例。", isError: true);
            OpenInstanceView();
            return;
        }

        _launching = true;
        _homeSidebar.SetLaunchEnabled(false);

        try
        {
            LaunchSession? session = null;
            if (AccountService.IsMicrosoft(account))
            {
                _homeView.SetStatus("正在刷新微软登录...");
                try
                {
                    session = await _context.Microsoft.RefreshSessionAsync(
                        account,
                        new Progress<string>(message => _homeView.SetStatus(message)));
                }
                catch (MicrosoftAuthException ex)
                {
                    _homeView.SetStatus($"微软登录失败：{ex.Message}", isError: true);
                    OpenAccountView();
                    return;
                }
            }

            _homeView.SetStatus("正在检测 Java 并生成启动计划...");

            var javas = await Task.Run(() =>
                new JavaScanner(_context.Paths.RuntimeDirectory).Scan().Javas);
            var plan = await Task.Run(() => _context.PlanBuilder.Build(
                folder,
                version,
                new LaunchOptions(AccountIdOrName: account.Id.ToString("N"), Session: session),
                javas));

            if (plan.MissingFiles.Count > 0)
            {
                _homeView.SetStatus(
                    $"缺少 {plan.MissingFiles.Count} 个文件，请打开“实例管理”修复。\n" +
                    $"例如：{plan.MissingFiles[0].Path}",
                    isError: true);
                OpenInstanceView();
                return;
            }

            var launcher = new GameLauncher(_context.Paths);
            var logPath = launcher.CreateLogPath(plan);
            var javaHint = string.IsNullOrWhiteSpace(plan.JavaWarning)
                ? string.Empty
                : $"Java 提示：{plan.JavaWarning}\n";

            _homeView.SetStatus($"{javaHint}正在启动 {plan.VersionName}...\n日志：{logPath}");

            var result = await launcher.LaunchAsync(plan, logPath);

            if (result.CrashReportPath is not null)
            {
                _homeView.SetStatus(
                    $"游戏崩溃，崩溃报告：{result.CrashReportPath}\n启动器日志：{result.LogPath}",
                    isError: true);
            }
            else if (result.ExitCode != 0)
            {
                _homeView.SetStatus(
                    $"游戏异常退出（退出码 {result.ExitCode}）。\n启动器日志：{result.LogPath}",
                    isError: true);
            }
            else
            {
                _homeView.SetStatus(
                    $"游戏正常退出，用时 {result.Duration:hh\\:mm\\:ss}。\n日志：{result.LogPath}");
            }
        }
        catch (Exception ex)
        {
            _homeView.SetStatus($"启动失败：{ex.Message}", isError: true);
        }
        finally
        {
            _launching = false;
            _homeSidebar.SetLaunchEnabled(true);
        }
    }

    private void UpdateHomeState()
    {
        _homeSidebar.SetAccountName(_context.SelectedAccount?.Name);

        var version = _context.SelectedVersion;
        if (version is null)
        {
            _homeView.SetInstance("未选择实例", "点击左侧“实例选择”选择游戏文件夹和版本。");
            return;
        }

        var folder = _context.SelectedFolder?.Name ?? "未知文件夹";
        var java = version.JavaMajor is { } major ? $"Java {major}" : "Java 未知";
        _homeView.SetInstance(version.FolderName, $"{folder} · {LoaderName(version)} · {java}");
    }

    private static string LoaderName(VersionSummary version)
    {
        var name = version.Loader switch
        {
            LoaderKind.Vanilla => "原版",
            LoaderKind.Fabric => "Fabric",
            LoaderKind.Quilt => "Quilt",
            LoaderKind.Forge => "Forge",
            LoaderKind.NeoForge => "NeoForge",
            _ => version.Loader.ToString(),
        };

        return string.IsNullOrWhiteSpace(version.LoaderVersion)
            ? name
            : $"{name} {version.LoaderVersion}";
    }

    private void OnNavClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
            return;

        var index = Array.IndexOf(_navButtons, button);
        if (index < 0 || index == _selectedNavIndex)
            return;

        SelectNav(index);
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void SelectNav(int index)
    {
        if (index < 0 || index >= _navButtons.Length)
            return;

        _selectedNavIndex = index;
        for (var i = 0; i < _navButtons.Length; i++)
        {
            if (i == index)
                _navButtons[i].Classes.Add("selected");
            else
                _navButtons[i].Classes.Remove("selected");
        }

        SidebarHost.Content = _sidebarContents[index];
        Sidebar.Width = SidebarWidths[index];
        PageHost.Content = _pages[index];

        if (_navIndicatorTransform is not null)
            _navIndicatorTransform.X = index * (NavButtonWidth + NavSpacing);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void OnCloseClick(object? sender, RoutedEventArgs e)
        => Close();
}
