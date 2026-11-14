using Beacon.App.Ui;
using Beacon.Core.Utilities;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Labs.AnimatedImage;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beacon.App.Animations;
using Beacon.App.Services;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Mods;
using Beacon.Core.Versions;

namespace Beacon.App.Views.Download;

public partial class DownloadView : UserControl
{
    private const double DetailsCardWidth = 360;
    private const double DetailsCardGap = 28;

    private static readonly IBrush NormalBrush = new SolidColorBrush(Color.Parse("#1F2937"));
    private static readonly IBrush HintBrush = new SolidColorBrush(Color.Parse("#8A919C"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#B42318"));

    private readonly LauncherContext _context;
    private readonly Dictionary<DownloadSection, ModDownloadView> _contentViews = [];
    private ModDownloadView? _activeContentView;
    private Bitmap? _iconRelease;
    private Bitmap? _iconSnapshot;
    private IAnimatedBitmap? _iconSnapshotAnimated;
    private Bitmap? _iconAprilFools;
    private Bitmap? _iconOld;
    private List<ManifestVersionItem> _allVersions = [];
    private ManifestVersionItem? _selected;
    private DownloadSection _section = DownloadSection.Vanilla;
    private string _filter = "release";
    private string _search = string.Empty;
    private string? _loadError;
    private bool _attached;
    private bool _loading;
    private bool _installing;
    private bool _clearingSelection;
    private TranslateTransform? _detailsTransform;
    private CancellationTokenSource? _installCts;

    private LoaderKind? _selectedLoader;
    private string? _selectedLoaderVersion;
    private string _instanceName = string.Empty;
    private bool _instanceNameAuto;
    private bool _updatingInstanceName;
    private bool _fabricExpanded;
    private bool _forgeExpanded;
    private bool _neoForgeExpanded;
    private bool _fabricLoaded;
    private bool _forgeLoaded;
    private bool _neoForgeLoaded;
    private CancellationTokenSource? _loaderCts;
    private RotateTransform? _fabricChevronTransform;
    private RotateTransform? _forgeChevronTransform;
    private RotateTransform? _neoForgeChevronTransform;

    private sealed record LoaderVersionSelection(LoaderKind Loader, string Version);

    public DownloadView() : this(new LauncherContext())
    {
    }

    public DownloadView(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        InitializeComponent();

        DetailsCard.Transitions = BeaconAnimations.DetailsPanel();
        if (DetailsCard.RenderTransform is TranslateTransform detailsTransform)
        {
            detailsTransform.Transitions = BeaconAnimations.HorizontalSlide();
            _detailsTransform = detailsTransform;
        }

        FabricLoaderPanel.Transitions = BeaconAnimations.LoaderPanel();
        ForgeLoaderPanel.Transitions = BeaconAnimations.LoaderPanel();
        NeoForgeLoaderPanel.Transitions = BeaconAnimations.LoaderPanel();
        if (FabricChevron.RenderTransform is RotateTransform fabricChevron)
        {
            fabricChevron.Transitions = BeaconAnimations.Chevron();
            _fabricChevronTransform = fabricChevron;
        }

        if (ForgeChevron.RenderTransform is RotateTransform forgeChevron)
        {
            forgeChevron.Transitions = BeaconAnimations.Chevron();
            _forgeChevronTransform = forgeChevron;
        }

        if (NeoForgeChevron.RenderTransform is RotateTransform neoForgeChevron)
        {
            neoForgeChevron.Transitions = BeaconAnimations.Chevron();
            _neoForgeChevronTransform = neoForgeChevron;
        }

        _iconRelease = LoadAsset("VersionRelease.png");
        _iconSnapshot = LoadAsset("VersionSnapshot.png");
        _iconSnapshotAnimated = LoadAnimatedAsset("VersionSnapshot.gif");
        _iconAprilFools = LoadAsset("VersionAprilFools.png");
        _iconOld = LoadAsset("VersionOld.png");

        _context.StateChanged += OnContextStateChanged;
        UpdateTargetFolder();
        ShowSection(DownloadSection.Vanilla);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;

        if (_section == DownloadSection.Vanilla && _allVersions.Count > 0 && !_installing)
            ClearSelection();

        if (_section == DownloadSection.Vanilla && _allVersions.Count == 0 && !_loading)
            _ = LoadManifestAsync();

        if (_section != DownloadSection.Vanilla)
            _activeContentView?.Activate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        _activeContentView?.Deactivate();
        base.OnDetachedFromVisualTree(e);
    }

    public void ShowSection(DownloadSection section)
    {
        var sectionChanged = _section != section;
        _section = section;

        if (section != DownloadSection.Vanilla)
        {
            VanillaHost.IsVisible = false;
            LoadingPanel.IsVisible = false;
            ErrorPanel.IsVisible = false;
            Loader.IsActive = false;
            InstallLoader.IsActive = false;
            PlaceholderPanel.IsVisible = false;
            CategoryHost.IsVisible = true;

            _activeContentView?.Deactivate();
            if (!_contentViews.TryGetValue(section, out var contentView))
            {
                var kind = section switch
                {
                    DownloadSection.Modpack => ContentKind.Modpack,
                    DownloadSection.ResourcePack => ContentKind.ResourcePack,
                    DownloadSection.DataPack => ContentKind.DataPack,
                    DownloadSection.ShaderPack => ContentKind.Shader,
                    DownloadSection.Map => ContentKind.World,
                    _ => ContentKind.Mod,
                };
                contentView = new ModDownloadView(_context, kind);
                _contentViews[section] = contentView;
            }

            _activeContentView = contentView;
            CategoryHost.Content = contentView;
            contentView.Activate();
            return;
        }

        CategoryHost.IsVisible = false;
        _activeContentView?.Deactivate();
        _activeContentView = null;

        PlaceholderPanel.IsVisible = false;

        if (_allVersions.Count > 0)
        {
            ShowBrowser();
            if (sectionChanged)
                ClearSelection();

            if (_installing)
            {
                InstallProgressPanel.IsVisible = true;
                InstallLoader.IsActive = true;
            }

            return;
        }

        if (_loadError is not null)
        {
            ShowError(_loadError);
            return;
        }

        ShowLoadingPanel(restart: false);
        if (_attached)
            _ = LoadManifestAsync();
    }

    private async Task LoadManifestAsync()
    {
        if (_loading)
            return;

        _loading = true;
        _loadError = null;
        ShowLoadingPanel(restart: true);
        LoadingText.Text = "正在获取版本清单…";

        try
        {
            var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
            var versions = await _context.Installer
                .GetMinecraftVersionsAsync(
                    includeSnapshots: true,
                    mirror,
                    CancellationToken.None)
                .ConfigureAwait(true);

            _allVersions = versions
                .Select(CreateVersionItem)
                .ToList();
            ApplyFilter();

            if (_section == DownloadSection.Vanilla)
                ShowBrowser();
        }
        catch (Exception ex)
        {
            _loadError = ex.Message;
            if (_section == DownloadSection.Vanilla)
                ShowError(ex.Message);
        }
        finally
        {
            _loading = false;
        }
    }

    private void ShowLoadingPanel(bool restart)
    {
        VanillaHost.IsVisible = false;
        ErrorPanel.IsVisible = false;
        PlaceholderPanel.IsVisible = false;
        LoadingPanel.IsVisible = true;
        Loader.IsActive = true;
        if (restart)
            Loader.Restart();
    }

    private void ShowBrowser()
    {
        LoadingPanel.IsVisible = false;
        ErrorPanel.IsVisible = false;
        PlaceholderPanel.IsVisible = false;
        VanillaHost.IsVisible = true;
        Loader.IsActive = false;
    }

    private void ShowError(string message)
    {
        VanillaHost.IsVisible = false;
        LoadingPanel.IsVisible = false;
        PlaceholderPanel.IsVisible = false;
        ErrorPanel.IsVisible = true;
        ErrorText.Text = message;
        Loader.IsActive = false;
        InstallLoader.IsActive = false;
    }

    private void ApplyFilter()
    {
        IEnumerable<ManifestVersionItem> source = _filter switch
        {
            "snapshot" => _allVersions.Where(item => item.Type == "snapshot"),
            "all" => _allVersions,
            _ => _allVersions.Where(item => item.Type == "release"),
        };

        var query = _search.Trim();
        if (query.Length > 0)
        {
            source = source.Where(item =>
                item.Id.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        var items = source.ToList();
        ClearSelection();
        VersionList.ItemsSource = items;

        VersionEmptyText.Text = query.Length > 0
            ? "没有匹配的版本"
            : "没有可用版本";
        VersionEmptyText.IsVisible = items.Count == 0;
    }

    private void OnVersionSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var search = VersionSearchBox.Text ?? string.Empty;
        if (string.Equals(search, _search, StringComparison.Ordinal))
            return;

        _search = search;
        ApplyFilter();
    }

    private void OnFilterClick(object? sender, RoutedEventArgs e)
    {
        if (sender == ReleaseFilterButton)
            _filter = "release";
        else if (sender == SnapshotFilterButton)
            _filter = "snapshot";
        else if (sender == AllFilterButton)
            _filter = "all";
        else
            return;

        SetSelected(ReleaseFilterButton, _filter == "release");
        SetSelected(SnapshotFilterButton, _filter == "snapshot");
        SetSelected(AllFilterButton, _filter == "all");
        ApplyFilter();
    }

    private static void SetSelected(Button button, bool selected)
    {
        if (selected)
            button.Classes.Add("selected");
        else
            button.Classes.Remove("selected");
    }

    private void OnVersionSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_clearingSelection)
            return;

        if (VersionList.SelectedItem is not ManifestVersionItem item)
        {
            ClearSelection();
            return;
        }

        ResetLoaderSection();
        _selected = item;
        _instanceNameAuto = true;
        _instanceName = string.Empty;
        UpdateInstanceNameFromDefault();
        UpdateTargetFolder();
        SetDetailsVisible(true);
    }

    private void ClearSelection()
    {
        _clearingSelection = true;
        try
        {
            VersionList.SelectedItem = null;
        }
        finally
        {
            _clearingSelection = false;
        }

        _selected = null;
        _instanceNameAuto = true;
        SetInstanceName(string.Empty);
        SelectedVersionMetaText.Text = string.Empty;
        InstallButton.IsEnabled = false;
        ResetLoaderSection();
        SetDetailsVisible(false);
    }

    private void SetDetailsVisible(bool visible)
    {
        DetailsCard.Width = visible ? DetailsCardWidth : 0;
        DetailsCard.Margin = visible
            ? new Thickness(DetailsCardGap, 0, 0, 0)
            : new Thickness(0);
        DetailsCard.Opacity = visible ? 1 : 0;
        DetailsCard.IsHitTestVisible = visible;
        DetailsCard.IsEnabled = visible;

        if (_detailsTransform is not null)
            _detailsTransform.X = visible ? 0 : 12;
    }

    private void UpdateInstanceNameFromDefault()
    {
        if (!_instanceNameAuto || _selected is not { } item)
            return;

        var loader = _selectedLoader ?? LoaderKind.Vanilla;
        var name = GameInstallService.GetDefaultInstanceName(item.Id, loader);
        if (_context.SelectedFolder is { Exists: true } folder)
        {
            try
            {
                name = _context.Installer.GetAvailableInstanceName(folder, name);
            }
            catch
            {
                // 名称探测失败时保留默认名，安装阶段还会再校验一次。
            }
        }

        SetInstanceName(name);
    }

    private void SetInstanceName(string name)
    {
        _instanceName = name;
        _updatingInstanceName = true;
        try
        {
            InstanceNameBox.Text = name;
            InstanceNameBox.CaretIndex = name.Length;
        }
        finally
        {
            _updatingInstanceName = false;
        }

        InstanceNameErrorText.IsVisible = false;
        UpdateInstanceHeader();
        UpdateInstallButtonLabel();
    }

    private void OnInstanceNameTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_updatingInstanceName)
            return;

        var name = (InstanceNameBox.Text ?? string.Empty).Trim();
        if (!string.Equals(name, _instanceName, StringComparison.Ordinal))
        {
            _instanceName = name;
            _instanceNameAuto = false;
        }

        InstanceNameErrorText.IsVisible = false;
        UpdateInstanceHeader();
        UpdateInstallButtonLabel();
    }

    private void UpdateInstanceHeader()
    {
        if (_selected is not { } item)
            return;

        var parts = new List<string>();
        if (!string.Equals(_instanceName, item.Id, StringComparison.Ordinal))
            parts.Add($"Minecraft {item.Id}");
        parts.Add(item.TypeLabel);
        parts.Add(item.ReleaseText);

        if (_selectedLoader is { } loader)
        {
            var loaderName = loader.DisplayName();
            parts.Add(_selectedLoaderVersion is { } version
                ? $"{loaderName} {version}"
                : loaderName);
        }
        else
        {
            parts.Add("原版");
        }

        SelectedVersionMetaText.Text = string.Join(" · ", parts);
    }

    private void ShowInstanceNameError(string message)
    {
        InstanceNameErrorText.Text = message;
        InstanceNameErrorText.IsVisible = true;
    }

    private bool InstanceNameExists(GameFolder folder, string name) =>
        _context.Instances.List(folder).Any(version =>
            string.Equals(version.FolderName, name, StringComparison.OrdinalIgnoreCase));

    private void OnFabricLoaderClick(object? sender, RoutedEventArgs e) =>
        ToggleLoaderPanel(LoaderKind.Fabric);

    private void OnForgeLoaderClick(object? sender, RoutedEventArgs e) =>
        ToggleLoaderPanel(LoaderKind.Forge);

    private void OnNeoForgeLoaderClick(object? sender, RoutedEventArgs e) =>
        ToggleLoaderPanel(LoaderKind.NeoForge);

    private void ToggleLoaderPanel(LoaderKind loader)
    {
        if (_selected is null)
            return;

        var expanded = loader switch
        {
            LoaderKind.Fabric => _fabricExpanded,
            LoaderKind.Forge => _forgeExpanded,
            _ => _neoForgeExpanded,
        };

        SetLoaderPanel(loader, !expanded);
    }

    private void SetLoaderPanel(LoaderKind loader, bool expanded)
    {
        if (expanded && _selected is null)
            return;

        if (expanded)
        {
            if (loader != LoaderKind.Fabric)
                SetLoaderPanel(LoaderKind.Fabric, expanded: false);
            if (loader != LoaderKind.Forge)
                SetLoaderPanel(LoaderKind.Forge, expanded: false);
            if (loader != LoaderKind.NeoForge)
                SetLoaderPanel(LoaderKind.NeoForge, expanded: false);
        }

        var panel = LoaderPanel(loader);
        var chevron = LoaderChevron(loader);

        panel.MaxHeight = expanded ? 200 : 0;
        panel.Opacity = expanded ? 1 : 0;
        panel.IsEnabled = expanded;
        panel.IsHitTestVisible = expanded;
        if (chevron is not null)
            chevron.Angle = expanded ? 90 : 0;

        switch (loader)
        {
            case LoaderKind.Fabric:
                _fabricExpanded = expanded;
                break;
            case LoaderKind.Forge:
                _forgeExpanded = expanded;
                break;
            default:
                _neoForgeExpanded = expanded;
                break;
        }

        if (expanded)
        {
            if (_selectedLoader is { } selected && selected != loader)
                ClearLoaderSelection();

            if (!IsLoaderLoaded(loader))
                _ = LoadLoaderVersionsAsync(loader);
        }
        else if (_selectedLoader == loader)
        {
            ClearLoaderSelection();
        }
    }

    private void ResetLoaderSection()
    {
        _loaderCts?.Cancel();
        _loaderCts?.Dispose();
        _loaderCts = null;

        _selectedLoader = null;
        _selectedLoaderVersion = null;
        _fabricLoaded = false;
        _forgeLoaded = false;
        _neoForgeLoaded = false;

        FabricLoaderVersionList.Children.Clear();
        ForgeLoaderVersionList.Children.Clear();
        NeoForgeLoaderVersionList.Children.Clear();

        FabricLoaderStatusText.Text = "可以添加";
        ForgeLoaderStatusText.Text = "可以添加";
        NeoForgeLoaderStatusText.Text = "可以添加";

        SetLoaderPanel(LoaderKind.Fabric, expanded: false);
        SetLoaderPanel(LoaderKind.Forge, expanded: false);
        SetLoaderPanel(LoaderKind.NeoForge, expanded: false);
        UpdateInstallButtonLabel();
    }

    private async Task LoadLoaderVersionsAsync(LoaderKind loader)
    {
        if (_selected is not { } game)
            return;

        var cts = new CancellationTokenSource();
        var previous = _loaderCts;
        _loaderCts = cts;
        previous?.Cancel();

        SetLoaderStatus(loader, "正在加载…");
        try
        {
            var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
            var versions = await _context.Installer
                .GetLoaderVersionsAsync(loader, game.Id, mirror, cts.Token)
                .ConfigureAwait(true);

            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_loaderCts, cts) ||
                _selected?.Id != game.Id)
            {
                return;
            }

            PopulateLoaderVersions(loader, versions);
            SetLoaderLoaded(loader);
            SetLoaderStatus(loader, versions.Count > 0 ? "可以添加" : "无可用版本");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_loaderCts, cts))
            {
                SetLoaderStatus(loader, "加载失败");
                InstallResultText.Text = $"获取 {loader.DisplayName()} 版本失败：{ex.Message}";
                InstallResultText.Foreground = ErrorBrush;
                InstallResultText.IsVisible = true;
            }
        }
    }

    private void PopulateLoaderVersions(
        LoaderKind loader,
        IReadOnlyList<LoaderVersionInfo> versions)
    {
        var list = LoaderVersionList(loader);
        list.Children.Clear();

        var latest = versions.FirstOrDefault();

        foreach (var version in versions)
        {
            var selection = new LoaderVersionSelection(loader, version.Version);
            var row = new Button
            {
                Tag = selection,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            row.Classes.Add("loader-version-row");

            if (_selectedLoader == loader &&
                string.Equals(_selectedLoaderVersion, version.Version, StringComparison.OrdinalIgnoreCase))
            {
                row.Classes.Add("selected");
            }

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            };

            var text = new StackPanel
            {
                Spacing = 0,
                VerticalAlignment = VerticalAlignment.Center,
            };
            text.Children.Add(new TextBlock
            {
                Text = version.Version,
                FontSize = 12,
                Foreground = NormalBrush,
            });
            text.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(version.Label)
                    ? version.Stable ? "稳定版" : "测试版"
                    : version.Label,
                FontSize = 9,
                Foreground = HintBrush,
            });
            grid.Children.Add(text);

            if (latest is not null &&
                string.Equals(latest.Version, version.Version, StringComparison.Ordinal) &&
                !string.Equals(version.Label, "最新", StringComparison.Ordinal))
            {
                var tag = new TextBlock
                {
                    Text = "最新",
                    FontSize = 10,
                    Foreground = HintBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(tag, 1);
                grid.Children.Add(tag);
            }

            row.Content = grid;
            row.Click += OnLoaderVersionClick;
            list.Children.Add(row);
        }
    }

    private void OnLoaderVersionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LoaderVersionSelection selection })
            return;

        _selectedLoader = selection.Loader;
        _selectedLoaderVersion = selection.Version;
        SetLoaderStatus(selection.Loader, $"已选择 {selection.Version}");
        UpdateLoaderVersionSelection();
        UpdateInstanceNameFromDefault();
        UpdateInstanceHeader();
        UpdateInstallButtonLabel();
    }

    private void ClearLoaderSelection(bool refreshName = true, bool refreshHeader = true)
    {
        if (_selectedLoader is { } previous)
            ResetLoaderStatus(previous);

        _selectedLoader = null;
        _selectedLoaderVersion = null;
        UpdateLoaderVersionSelection();
        if (refreshName)
            UpdateInstanceNameFromDefault();
        if (refreshHeader)
            UpdateInstanceHeader();
        UpdateInstallButtonLabel();
    }

    private void ResetLoaderStatus(LoaderKind loader)
    {
        var hasVersions = LoaderVersionList(loader).Children.Count > 0;
        SetLoaderStatus(
            loader,
            IsLoaderLoaded(loader) && !hasVersions ? "无可用版本" : "可以添加");
    }

    private void UpdateLoaderVersionSelection()
    {
        foreach (var list in new[]
                 {
                     FabricLoaderVersionList,
                     ForgeLoaderVersionList,
                     NeoForgeLoaderVersionList,
                 })
        {
            foreach (var row in list.Children.OfType<Button>())
            {
                if (row.Tag is not LoaderVersionSelection selection)
                    continue;

                var selected = _selectedLoader == selection.Loader &&
                               string.Equals(
                                   _selectedLoaderVersion,
                                   selection.Version,
                                   StringComparison.OrdinalIgnoreCase);

                if (selected)
                {
                    if (!row.Classes.Contains("selected"))
                        row.Classes.Add("selected");
                }
                else
                {
                    row.Classes.Remove("selected");
                }
            }
        }
    }

    private void UpdateInstallButtonLabel()
    {
        if (_installing)
            return;

        InstallButtonText.Text = string.IsNullOrWhiteSpace(_instanceName)
            ? "安装到当前文件夹"
            : $"安装 {_instanceName}";
    }

    private void SetLoaderStatus(LoaderKind loader, string status)
    {
        var target = loader switch
        {
            LoaderKind.Fabric => FabricLoaderStatusText,
            LoaderKind.Forge => ForgeLoaderStatusText,
            _ => NeoForgeLoaderStatusText,
        };
        target.Text = status;
    }

    private Border LoaderPanel(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => FabricLoaderPanel,
        LoaderKind.Forge => ForgeLoaderPanel,
        _ => NeoForgeLoaderPanel,
    };

    private StackPanel LoaderVersionList(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => FabricLoaderVersionList,
        LoaderKind.Forge => ForgeLoaderVersionList,
        _ => NeoForgeLoaderVersionList,
    };

    private RotateTransform? LoaderChevron(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => _fabricChevronTransform,
        LoaderKind.Forge => _forgeChevronTransform,
        _ => _neoForgeChevronTransform,
    };

    private bool IsLoaderLoaded(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => _fabricLoaded,
        LoaderKind.Forge => _forgeLoaded,
        _ => _neoForgeLoaded,
    };

    private void SetLoaderLoaded(LoaderKind loader)
    {
        switch (loader)
        {
            case LoaderKind.Fabric:
                _fabricLoaded = true;
                break;
            case LoaderKind.Forge:
                _forgeLoaded = true;
                break;
            default:
                _neoForgeLoaded = true;
                break;
        }
    }

    private void OnContextStateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(UpdateTargetFolder);
            return;
        }

        UpdateTargetFolder();
    }

    private void UpdateTargetFolder()
    {
        var folder = _context.SelectedFolder;
        InstallButton.IsEnabled = !_installing && folder is not null && _selected is not null;
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (_installing)
            return;

        if (_selected is not { } item)
        {
            StatusText.ShowResult(InstallResultText, "请选择一个版本。", isError: true);
            return;
        }

        if (_context.SelectedFolder is not { Exists: true } folder)
        {
            StatusText.ShowResult(InstallResultText, "请先在主页选择游戏文件夹。", isError: true);
            return;
        }

        var instanceName = _instanceName.Trim();
        if (!GameInstallService.IsValidInstanceName(instanceName))
        {
            ShowInstanceNameError(instanceName.Length == 0
                ? "实例名称不能为空。"
                : "名称不能包含路径分隔符或非法字符。");
            return;
        }

        if (InstanceNameExists(folder, instanceName))
        {
            ShowInstanceNameError("已存在同名实例，请换一个名称。");
            return;
        }

        var loader = _selectedLoader;
        var loaderVersion = _selectedLoaderVersion;
        var clearLoaderSelection = false;

        _installing = true;
        InstanceNameBox.IsEnabled = false;
        InstallButtonText.Text = "正在安装…";
        InstallButton.IsEnabled = false;
        InstallResultText.IsVisible = false;
        InstallProgressPanel.IsVisible = true;
        InstallLoader.IsActive = true;
        InstallLoader.Restart();
        InstallProgressBar.Value = 0;
        InstallStatusText.Text = loader is { } loaderKind && loaderVersion is { } version
            ? $"正在安装 {loaderKind.DisplayName()} {version}"
            : $"正在安装 {item.Id}";
        InstallDetailText.Text = "正在准备…";
        CancelInstallButton.IsVisible = true;
        CancelInstallButton.IsEnabled = true;
        _installCts = new CancellationTokenSource();

        var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
        var progress = new Progress<InstallProgress>(OnInstallProgress);

        try
        {
            var request = new GameInstallRequest(
                folder,
                instanceName,
                item.Id,
                loader ?? LoaderKind.Vanilla,
                loaderVersion,
                null,
                mirror);
            var result = await _context.Installer
                .InstallAsync(request, progress, _installCts.Token)
                .ConfigureAwait(true);

            InstallLoader.IsActive = false;
            CancelInstallButton.IsVisible = false;
            InstallStatusText.Text = $"已安装 {result.InstanceName}";
            InstallDetailText.Text = "可以在主页启动该实例。";
            StatusText.ShowResult(InstallResultText, $"安装完成：{result.InstanceName}", isError: false);
            clearLoaderSelection = loader is not null;

            await RefreshAfterInstallAsync(folder, result.InstanceName);
        }
        catch (OperationCanceledException)
        {
            InstallLoader.IsActive = false;
            CancelInstallButton.IsVisible = false;
            InstallStatusText.Text = "安装已取消";
            InstallDetailText.Text = "已下载的有效文件会保留。";
            StatusText.ShowResult(InstallResultText, "安装已取消。", isError: false);
        }
        catch (Exception ex)
        {
            InstallLoader.IsActive = false;
            CancelInstallButton.IsVisible = false;
            InstallStatusText.Text = "安装失败";
            InstallDetailText.Text = ex.Message;
            StatusText.ShowResult(InstallResultText, $"安装失败：{ex.Message}", isError: true);
        }
        finally
        {
            _installing = false;
            InstanceNameBox.IsEnabled = true;
            _installCts?.Dispose();
            _installCts = null;

            if (clearLoaderSelection)
                ClearLoaderSelection(refreshName: false, refreshHeader: false);
            else
                UpdateInstallButtonLabel();

            UpdateTargetFolder();
        }
    }

    private void OnCancelInstallClick(object? sender, RoutedEventArgs e)
    {
        CancelInstallButton.IsEnabled = false;
        _installCts?.Cancel();
    }

    private void OnInstallProgress(InstallProgress progress)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnInstallProgress(progress));
            return;
        }

        InstallStatusText.Text = progress.Total > 0
            ? progress.IsBytes
                ? $"{progress.Phase}  {ByteFormatter.Format(progress.Completed)} / {ByteFormatter.Format(progress.Total)}"
                : $"{progress.Phase}  {progress.Completed}/{progress.Total}"
            : progress.Phase;
        InstallProgressBar.Value = progress.Total > 0
            ? progress.Completed * 100.0 / progress.Total
            : 0;
        InstallDetailText.Text = string.IsNullOrWhiteSpace(progress.CurrentItem)
            ? "正在准备…"
            : progress.CurrentItem;
    }

    private async Task RefreshAfterInstallAsync(GameFolder folder, string instanceName)
    {
        try
        {
            var scan = await _context.ScanVersionsAsync(folder);
            var version = scan.Versions.FirstOrDefault(item =>
                string.Equals(item.FolderName, instanceName, StringComparison.OrdinalIgnoreCase));

            if (version is not null && _context.SelectedFolder?.Id == folder.Id)
                _context.ApplySelection(folder, version);
            else
                await _context.InitializeAsync();
        }
        catch
        {
            await _context.InitializeAsync();
        }
    }

    private void OnRetryClick(object? sender, RoutedEventArgs e)
    {
        if (_loading)
            return;

        _loadError = null;
        _ = LoadManifestAsync();
    }

    private static string TypeLabel(string type) => type switch
    {
        "release" => "正式版",
        "snapshot" => "快照",
        "old_beta" => "旧版 Beta",
        "old_alpha" => "旧版 Alpha",
        _ => type,
    };

    private static string ReleaseText(MinecraftVersionInfo version) =>
        version.ReleaseTime == default
            ? "未知日期"
            : version.ReleaseTime.ToLocalTime().ToString("yyyy-MM-dd");

    private ManifestVersionItem CreateVersionItem(MinecraftVersionInfo version)
    {
        var (icon, animatedIcon) = VersionIcon(version);
        return new ManifestVersionItem(
            version.Id,
            version.Type,
            TypeLabel(version.Type),
            ReleaseText(version),
            version,
            icon,
            animatedIcon);
    }

    private (Bitmap? Icon, IAnimatedBitmap? AnimatedIcon) VersionIcon(MinecraftVersionInfo version)
    {
        if (string.Equals(version.Type, "old_beta", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(version.Type, "old_alpha", StringComparison.OrdinalIgnoreCase))
        {
            return (_iconOld, null);
        }

        if (string.Equals(version.Type, "snapshot", StringComparison.OrdinalIgnoreCase))
        {
            var date = version.ReleaseTime.ToLocalTime();
            if (date.Month == 4 && date.Day == 1)
                return (_iconAprilFools, null);

            if (_iconSnapshotAnimated is not null)
                return (null, _iconSnapshotAnimated);

            return (_iconSnapshot, null);
        }

        return (_iconRelease, null);
    }

    private static Bitmap? LoadAsset(string name)
    {
        try
        {
            return new Bitmap(AssetLoader.Open(
                new Uri($"avares://Beacon.App/Assets/Icons/{name}")));
        }
        catch
        {
            return null;
        }
    }

    private static IAnimatedBitmap? LoadAnimatedAsset(string name)
    {
        Stream? stream = null;
        try
        {
            stream = AssetLoader.Open(
                new Uri($"avares://Beacon.App/Assets/Icons/{name}"));
            return IAnimatedBitmap.Load(stream, disposeStream: true);
        }
        catch
        {
            stream?.Dispose();
            return null;
        }
    }

}
