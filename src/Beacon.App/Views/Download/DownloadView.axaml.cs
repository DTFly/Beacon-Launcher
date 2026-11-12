using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Beacon.App.Animations;
using Beacon.App.Services;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Versions;

namespace Beacon.App.Views.Download;

public partial class DownloadView : UserControl
{
    private const double DetailsCardWidth = 360;
    private const double DetailsCardGap = 28;

    private static readonly IBrush NormalBrush =
        new SolidColorBrush(Color.Parse("#1F2937"));

    private static readonly IBrush ErrorBrush =
        new SolidColorBrush(Color.Parse("#B42318"));

    private readonly LauncherContext _context;
    private List<ManifestVersionItem> _allVersions = [];
    private ManifestVersionItem? _selected;
    private VersionManifest? _manifest;
    private DownloadSection _section = DownloadSection.Vanilla;
    private string _filter = "release";
    private string _search = string.Empty;
    private string? _loadError;
    private bool _attached;
    private bool _loading;
    private bool _installing;
    private bool _clearingSelection;
    private ListBoxItem? _pressedSelectedItem;
    private TranslateTransform? _detailsTransform;
    private CancellationTokenSource? _installCts;

    private LoaderKind? _selectedLoader;
    private string? _selectedLoaderVersion;
    private bool _fabricExpanded;
    private bool _quiltExpanded;
    private bool _fabricLoaded;
    private bool _quiltLoaded;
    private CancellationTokenSource? _loaderCts;
    private RotateTransform? _fabricChevronTransform;
    private RotateTransform? _quiltChevronTransform;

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
        QuiltLoaderPanel.Transitions = BeaconAnimations.LoaderPanel();
        if (FabricChevron.RenderTransform is RotateTransform fabricChevron)
        {
            fabricChevron.Transitions = BeaconAnimations.Chevron();
            _fabricChevronTransform = fabricChevron;
        }

        if (QuiltChevron.RenderTransform is RotateTransform quiltChevron)
        {
            quiltChevron.Transitions = BeaconAnimations.Chevron();
            _quiltChevronTransform = quiltChevron;
        }

        // 再次点击已选中的版本时取消选择；等 ListBox 处理完释放事件后再清除，
        // 避免被 ListBox 自己的选择逻辑重新选中。
        VersionList.AddHandler(
            PointerPressedEvent,
            OnVersionListPointerPressed,
            RoutingStrategies.Tunnel);
        VersionList.AddHandler(
            PointerReleasedEvent,
            OnVersionListPointerReleased,
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        _context.StateChanged += OnContextStateChanged;
        UpdateTargetFolder();
        ShowSection(DownloadSection.Vanilla);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;

        if (_section == DownloadSection.Vanilla && _manifest is not null && !_installing)
            ClearSelection();

        if (_section == DownloadSection.Vanilla && _manifest is null && !_loading)
            _ = LoadManifestAsync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        base.OnDetachedFromVisualTree(e);
    }

    public void ShowSection(DownloadSection section)
    {
        var sectionChanged = _section != section;
        _section = section;
        var title = DownloadSectionInfo.Title(section);

        if (section != DownloadSection.Vanilla)
        {
            VanillaHost.IsVisible = false;
            LoadingPanel.IsVisible = false;
            ErrorPanel.IsVisible = false;
            Loader.IsActive = false;
            InstallLoader.IsActive = false;
            PlaceholderPanel.IsVisible = true;
            PlaceholderTitle.Text = "尚未接入";
            PlaceholderText.Text =
                $"“{title}”的下载源还在后续里程碑中；当前可以先安装“原版游戏”。";
            return;
        }

        PlaceholderPanel.IsVisible = false;

        if (_manifest is not null)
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
            var manifest = await _context.Manifests.GetAsync(mirror);
            _manifest = manifest;
            _allVersions = manifest.Versions
                .Select(entry => new ManifestVersionItem(
                    entry.Id,
                    entry.Type,
                    TypeLabel(entry.Type),
                    ReleaseText(entry),
                    entry))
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
        SelectedVersionText.Text = item.Id;
        SelectedVersionMetaText.Text = $"{item.TypeLabel} · {item.ReleaseText}";
        ShowActionStatus(string.Empty);
        UpdateTargetFolder();
        SetDetailsVisible(true);
        SetLoaderPanel(LoaderKind.Fabric, expanded: true);
    }

    private void OnVersionListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressedSelectedItem = null;

        if (!e.GetCurrentPoint(VersionList).Properties.IsLeftButtonPressed ||
            e.Source is not Visual source)
        {
            return;
        }

        var item = source.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (item is { IsSelected: true })
            _pressedSelectedItem = item;
    }

    private void OnVersionListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var pressed = _pressedSelectedItem;
        _pressedSelectedItem = null;

        if (pressed is null ||
            e.GetCurrentPoint(VersionList).Properties.PointerUpdateKind !=
            PointerUpdateKind.LeftButtonReleased ||
            e.Source is not Visual source)
        {
            return;
        }

        var released = source.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (!ReferenceEquals(released, pressed))
            return;

        var selected = pressed.DataContext;
        Dispatcher.UIThread.Post(
            () =>
            {
                if (ReferenceEquals(VersionList.SelectedItem, selected))
                    ClearSelection();
            },
            DispatcherPriority.Input);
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
        SelectedVersionText.Text = "选择一个版本";
        SelectedVersionMetaText.Text = string.Empty;
        InstallButton.IsEnabled = false;
        ShowActionStatus(string.Empty);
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

    private void OnFabricLoaderClick(object? sender, RoutedEventArgs e) =>
        ToggleLoaderPanel(LoaderKind.Fabric);

    private void OnQuiltLoaderClick(object? sender, RoutedEventArgs e) =>
        ToggleLoaderPanel(LoaderKind.Quilt);

    private void ToggleLoaderPanel(LoaderKind loader)
    {
        if (_selected is null)
            return;

        var expanded = loader == LoaderKind.Fabric ? _fabricExpanded : _quiltExpanded;
        SetLoaderPanel(loader, !expanded);
    }

    private void SetLoaderPanel(LoaderKind loader, bool expanded)
    {
        if (expanded && _selected is null)
            return;

        if (expanded)
        {
            if (loader == LoaderKind.Fabric && _quiltExpanded)
                SetLoaderPanel(LoaderKind.Quilt, expanded: false);
            else if (loader == LoaderKind.Quilt && _fabricExpanded)
                SetLoaderPanel(LoaderKind.Fabric, expanded: false);
        }

        var panel = loader == LoaderKind.Fabric ? FabricLoaderPanel : QuiltLoaderPanel;
        var chevron = loader == LoaderKind.Fabric
            ? _fabricChevronTransform
            : _quiltChevronTransform;

        panel.MaxHeight = expanded ? 200 : 0;
        panel.Opacity = expanded ? 1 : 0;
        panel.IsEnabled = expanded;
        panel.IsHitTestVisible = expanded;
        if (chevron is not null)
            chevron.Angle = expanded ? 90 : 0;

        if (loader == LoaderKind.Fabric)
            _fabricExpanded = expanded;
        else
            _quiltExpanded = expanded;

        if (!expanded && _selectedLoader == loader)
            ClearLoaderSelection();

        if (expanded && !(loader == LoaderKind.Fabric ? _fabricLoaded : _quiltLoaded))
            _ = LoadLoaderVersionsAsync(loader);
    }

    private void ResetLoaderSection()
    {
        _loaderCts?.Cancel();
        _loaderCts?.Dispose();
        _loaderCts = null;

        _selectedLoader = null;
        _selectedLoaderVersion = null;
        _fabricLoaded = false;
        _quiltLoaded = false;

        FabricLoaderVersionList.Children.Clear();
        QuiltLoaderVersionList.Children.Clear();
        FabricLoaderStatusText.Text = "可以添加";
        QuiltLoaderStatusText.Text = "可以添加";

        SetLoaderPanel(LoaderKind.Fabric, expanded: false);
        SetLoaderPanel(LoaderKind.Quilt, expanded: false);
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
            var versions = await _context.LoaderMeta
                .GetLoaderVersionsAsync(loader, game.Id, cts.Token)
                .ConfigureAwait(true);

            if (cts.IsCancellationRequested ||
                !ReferenceEquals(_loaderCts, cts) ||
                _selected?.Id != game.Id)
            {
                return;
            }

            PopulateLoaderVersions(loader, versions);
            if (loader == LoaderKind.Fabric)
                _fabricLoaded = true;
            else
                _quiltLoaded = true;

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
                ShowActionStatus(
                    $"获取 {LoaderMetaClient.LoaderDisplayName(loader)} 版本失败：{ex.Message}",
                    isError: true);
            }
        }
    }

    private void PopulateLoaderVersions(
        LoaderKind loader,
        IReadOnlyList<LoaderVersion> versions)
    {
        var list = loader == LoaderKind.Fabric
            ? FabricLoaderVersionList
            : QuiltLoaderVersionList;
        list.Children.Clear();

        var latest = versions.FirstOrDefault(version => version.Stable)
                     ?? versions.FirstOrDefault();

        foreach (var version in versions)
        {
            var selection = new LoaderVersionSelection(loader, version.Version);
            var row = new Button
            {
                Tag = selection,
                Classes = { "loader-version-row" },
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            if (_selectedLoader == loader &&
                string.Equals(_selectedLoaderVersion, version.Version, StringComparison.OrdinalIgnoreCase))
            {
                row.Classes.Add("selected");
            }

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            };

            grid.Children.Add(new StackPanel
            {
                Spacing = 0,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = version.Version,
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.Parse("#1F2937")),
                    },
                    new TextBlock
                    {
                        Text = version.Stable ? "稳定版" : "测试版",
                        FontSize = 9,
                        Foreground = new SolidColorBrush(Color.Parse("#8A919C")),
                    },
                },
            });

            if (latest is not null &&
                string.Equals(latest.Version, version.Version, StringComparison.Ordinal))
            {
                var tag = new TextBlock
                {
                    Text = "最新",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.Parse("#8A919C")),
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

        if (_selectedLoader == selection.Loader &&
            string.Equals(_selectedLoaderVersion, selection.Version, StringComparison.OrdinalIgnoreCase))
        {
            ClearLoaderSelection();
            return;
        }

        _selectedLoader = selection.Loader;
        _selectedLoaderVersion = selection.Version;
        UpdateLoaderVersionSelection();
        UpdateInstallButtonLabel();
    }

    private void ClearLoaderSelection()
    {
        _selectedLoader = null;
        _selectedLoaderVersion = null;
        UpdateLoaderVersionSelection();
        UpdateInstallButtonLabel();
    }

    private void UpdateLoaderVersionSelection()
    {
        foreach (var list in new[] { FabricLoaderVersionList, QuiltLoaderVersionList })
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

        InstallButton.Content = _selectedLoader is { } loader &&
                                _selectedLoaderVersion is { } version
            ? $"安装 {LoaderMetaClient.LoaderDisplayName(loader)} {version}"
            : "安装到当前文件夹";
    }

    private void SetLoaderStatus(LoaderKind loader, string status)
    {
        if (loader == LoaderKind.Fabric)
            FabricLoaderStatusText.Text = status;
        else
            QuiltLoaderStatusText.Text = status;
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
        TargetFolderText.Text = folder is null
            ? "尚未选择游戏文件夹"
            : $"{folder.Name} · {folder.Path}";
        InstallButton.IsEnabled = !_installing && folder is not null && _selected is not null;
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (_installing)
            return;

        if (_selected is not { } item)
        {
            ShowInstallResult("请选择一个版本。", isError: true);
            return;
        }

        if (_context.SelectedFolder is not { } folder)
        {
            ShowInstallResult("请先在主页选择游戏文件夹。", isError: true);
            return;
        }

        var loader = _selectedLoader;
        var loaderVersion = _selectedLoaderVersion;
        var clearLoaderSelection = false;

        _installing = true;
        InstallButton.Content = "正在安装…";
        InstallButton.IsEnabled = false;
        InstallResultText.IsVisible = false;
        InstallProgressPanel.IsVisible = true;
        InstallLoader.IsActive = true;
        InstallLoader.Restart();
        InstallProgressBar.Value = 0;
        InstallStatusText.Text = loader is { } loaderKind && loaderVersion is { } lv
            ? $"正在安装 {LoaderMetaClient.LoaderDisplayName(loaderKind)} {lv}"
            : $"正在安装 {item.Id}";
        InstallDetailText.Text = "正在准备…";
        CancelInstallButton.IsVisible = true;
        CancelInstallButton.IsEnabled = true;
        _installCts = new CancellationTokenSource();

        var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
        var progress = new Progress<RepairProgress>(OnInstallProgress);

        try
        {
            string installedVersionId;
            bool succeeded;
            int failed;
            string? failureMessage;

            if (loader is { } selectedLoader && loaderVersion is { } selectedLoaderVersion)
            {
                var result = await _context.LoaderInstaller.InstallAsync(
                    folder.Id,
                    item.Id,
                    selectedLoader,
                    selectedLoaderVersion,
                    mirror,
                    progress,
                    _installCts.Token);

                installedVersionId = result.VersionId;
                succeeded = result.Succeeded;
                failed = result.Repair.Failed;
                failureMessage = result.Repair.Failures.FirstOrDefault()?.Message;
            }
            else
            {
                var result = await _context.Installer.InstallAsync(
                    folder.Id,
                    item.Id,
                    mirror,
                    progress,
                    _installCts.Token);

                installedVersionId = result.VersionId;
                succeeded = result.Succeeded;
                failed = result.Repair.Failed;
                failureMessage = result.Repair.Failures.FirstOrDefault()?.Message;
            }

            InstallLoader.IsActive = false;
            CancelInstallButton.IsVisible = false;

            if (succeeded)
            {
                InstallStatusText.Text = $"已安装 {installedVersionId}";
                InstallDetailText.Text = "可以在主页启动该版本。";
                ShowInstallResult($"安装完成：{installedVersionId}", isError: false);
                clearLoaderSelection = loader is not null;
            }
            else
            {
                InstallStatusText.Text = $"安装完成，但有 {failed} 个文件失败";
                InstallDetailText.Text = failureMessage ?? "请查看日志。";
                ShowInstallResult(
                    $"安装未完全成功：{failed} 个文件失败。",
                    isError: true);
            }

            await RefreshAfterInstallAsync(folder, installedVersionId);
        }
        catch (OperationCanceledException)
        {
            InstallLoader.IsActive = false;
            CancelInstallButton.IsVisible = false;
            InstallStatusText.Text = "安装已取消";
            InstallDetailText.Text = "已下载的有效文件会保留。";
            ShowInstallResult("安装已取消。", isError: false);
        }
        catch (Exception ex)
        {
            InstallLoader.IsActive = false;
            CancelInstallButton.IsVisible = false;
            InstallStatusText.Text = "安装失败";
            InstallDetailText.Text = ex.Message;
            ShowInstallResult($"安装失败：{ex.Message}", isError: true);
        }
        finally
        {
            _installing = false;
            _installCts?.Dispose();
            _installCts = null;

            if (clearLoaderSelection)
                ClearLoaderSelection();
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

    private void OnWikiClick(object? sender, RoutedEventArgs e)
    {
        if (_selected is not { } item)
            return;

        try
        {
            var url = VersionWiki.GetUrl(item.Id);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            ShowActionStatus(string.Empty);
        }
        catch (Exception ex)
        {
            ShowActionStatus($"打开 Wiki 失败：{ex.Message}", isError: true);
        }
    }

    private void ShowActionStatus(string message, bool isError = false)
    {
        VersionActionStatusText.Text = message;
        VersionActionStatusText.Foreground = isError ? ErrorBrush : NormalBrush;
        VersionActionStatusText.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    private void OnInstallProgress(RepairProgress progress)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnInstallProgress(progress));
            return;
        }

        InstallStatusText.Text = progress.Total > 0
            ? $"{progress.Phase}  {progress.Completed}/{progress.Total}"
            : progress.Phase;
        InstallProgressBar.Value = progress.Total > 0
            ? progress.Completed * 100.0 / progress.Total
            : 0;

        var detail =
            $"{FormatBytes(progress.BytesDownloaded)} · {FormatBytes(progress.BytesPerSecond)}/s";
        if (!string.IsNullOrWhiteSpace(progress.CurrentFile))
            detail += $" · {progress.CurrentFile}";
        InstallDetailText.Text = detail;
    }

    private async Task RefreshAfterInstallAsync(GameFolder folder, string versionId)
    {
        try
        {
            var scan = await _context.ScanVersionsAsync(folder);
            var version = scan.Versions.FirstOrDefault(item =>
                string.Equals(item.FolderName, versionId, StringComparison.OrdinalIgnoreCase));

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

    private void ShowInstallResult(string message, bool isError)
    {
        InstallResultText.Text = message;
        InstallResultText.Foreground = isError ? ErrorBrush : NormalBrush;
        InstallResultText.IsVisible = true;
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

    private static string ReleaseText(VersionManifestEntry entry) =>
        entry.ReleaseTime?.ToLocalTime().ToString("yyyy-MM-dd") ?? "未知日期";

    private static string FormatBytes(long bytes)
    {
        const double unit = 1024;
        if (bytes < unit)
            return $"{bytes} B";

        var value = bytes / unit;
        if (value < unit)
            return $"{value:0.0} KB";

        value /= unit;
        if (value < unit)
            return $"{value:0.0} MB";

        return $"{value / unit:0.00} GB";
    }
}
