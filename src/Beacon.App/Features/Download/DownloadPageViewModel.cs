using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Labs.AnimatedImage;
using Avalonia.Media.Imaging;
using Beacon.App.Animations;
using Beacon.App.Services;
using Beacon.App.Services.Icons;
using Beacon.App.Services.Navigation;
using Beacon.App.Services.Search;
using Beacon.App.ViewModels;
using Beacon.Core.Files;
using Beacon.Core.Install;
using Beacon.Core.Mods;
using Beacon.Core.Utilities;
using Beacon.Core.Versions;

namespace Beacon.App.Features.Download;

public enum DownloadCategoryKind
{
    Vanilla,
    Mod,
    Modpack,
    ResourcePack,
    Shader,
    DataPack,
    Map,
}

public enum DownloadListState
{
    NotLoaded,
    Loading,
    Loaded,
    Empty,
    Failed,
}

public enum VanillaVersionFilter
{
    All,
    Release,
    Snapshot,
    AprilFools,
    Ancient,
}

public sealed record VanillaVersionFilterOption(
    VanillaVersionFilter Value,
    string Name);

public sealed record DownloadCategoryTransitionRequestedEventArgs(
    DownloadCategoryViewModel From,
    DownloadCategoryViewModel To,
    bool Forward);

public sealed class DownloadPageViewModel : ObservableObject
{
    private readonly LauncherContext _context;
    private readonly ResourceSearchService _search;
    private readonly RelayCommand _clearSearchCommand;
    private readonly RelayCommand _previousPageCommand;
    private readonly RelayCommand _nextPageCommand;
    private readonly RelayCommand _retrySearchCommand;
    private DownloadCategoryViewModel _activeCategory = null!;
    private VanillaVersionFilterOption _selectedVanillaFilter = null!;
    private CancellationTokenSource? _detailCts;
    private CancellationTokenSource? _translationCts;
    private NavigationOperation? _detailNavigationOperation;
    private CancellationTokenSource _iconCts = new();
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _searchDebounceCts;
    private ResourceSearchSession? _contentSession;
    private IReadOnlyList<DownloadItemViewModel> _visibleItems = [];
    private IReadOnlyList<DownloadItemViewModel> _vanillaItems = [];
    private string _searchText = string.Empty;
    private int _pageIndex;
    private bool _canGoNext;
    private bool _isSearching;
    private bool _vanillaLoaded;
    private long _searchGeneration;
    private bool _initialized;

    public DownloadPageViewModel(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _search = new ResourceSearchService(context);
        _selectedVanillaFilter = VanillaFilters[1];
        _clearSearchCommand = new RelayCommand(
            () => SearchText = string.Empty,
            () => HasSearchText);
        _previousPageCommand = new RelayCommand(
            () => _ = GoToPageAsync(_pageIndex - 1),
            () => CanGoPrevious);
        _nextPageCommand = new RelayCommand(
            () => _ = GoToPageAsync(_pageIndex + 1),
            () => CanGoNext);
        _retrySearchCommand = new RelayCommand(
            () => _ = LoadActivePageAsync(_pageIndex),
            () => ActiveCategory.State == DownloadListState.Failed && !_isSearching);

        foreach (var (name, kind) in new[]
                 {
                     ("原版", DownloadCategoryKind.Vanilla),
                     ("模组", DownloadCategoryKind.Mod),
                     ("整合包", DownloadCategoryKind.Modpack),
                     ("资源包", DownloadCategoryKind.ResourcePack),
                     ("光影", DownloadCategoryKind.Shader),
                     ("数据包", DownloadCategoryKind.DataPack),
                     ("地图", DownloadCategoryKind.Map),
                 })
        {
            var category = new DownloadCategoryViewModel(name, kind, SelectCategory);
            category.SelectedItemChanged += OnSelectedItemChanged;
            Categories.Add(category);
        }

        _activeCategory = Categories[0];
        _activeCategory.IsActive = true;
    }

    public event EventHandler? CategoryChanged;

    public event EventHandler<DownloadCategoryTransitionRequestedEventArgs>? CategoryTransitionRequested;

    public event EventHandler? DetailChanged;

    /// <summary>当前分类首次加载完成、列表内容已就绪。</summary>
    public event EventHandler? RowsLoaded;

    /// <summary>搜索或筛选改变了当前列表内容，不播放加载入场动画。</summary>
    public event EventHandler? FilterChanged;

    /// <summary>当前分类的选中项发生变化（选中或取消选中）。</summary>
    public event EventHandler? SelectionChanged;

    public ObservableCollection<DownloadCategoryViewModel> Categories { get; } = [];

    public IReadOnlyList<VanillaVersionFilterOption> VanillaFilters { get; } =
    [
        new(VanillaVersionFilter.All, "全部"),
        new(VanillaVersionFilter.Release, "正式版"),
        new(VanillaVersionFilter.Snapshot, "快照"),
        new(VanillaVersionFilter.AprilFools, "愚人节"),
        new(VanillaVersionFilter.Ancient, "远古版本"),
    ];

    public DownloadCategoryViewModel ActiveCategory
    {
        get => _activeCategory;
        private set
        {
            if (ReferenceEquals(_activeCategory, value))
                return;

            _activeCategory = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsRightPaneVisible));
            OnPropertyChanged(nameof(IsVanillaCategoryActive));
            OnPropertyChanged(nameof(IsContentCategoryActive));
            OnPropertyChanged(nameof(IsPagerVisible));
            OnPropertyChanged(nameof(SearchPlaceholder));
            OnPropertyChanged(nameof(IsVanillaSearchNoResults));
            OnPropertyChanged(nameof(IsSearchNoResults));
            OnPropertyChanged(nameof(IsEmptyStateVisible));
        }
    }

    public bool IsRightPaneVisible => ActiveCategory.SelectedItem is not null;

    public bool IsVanillaCategoryActive => ActiveCategory.Kind == DownloadCategoryKind.Vanilla;

    public bool IsContentCategoryActive => !IsVanillaCategoryActive;

    public bool IsPagerVisible => IsContentCategoryActive;

    public string SearchPlaceholder =>
        IsVanillaCategoryActive
            ? "搜索版本号或发布日期"
            : $"搜索{ActiveCategory.Name}…";

    public IReadOnlyList<DownloadItemViewModel> VisibleItems
    {
        get => _visibleItems;
        private set
        {
            if (ReferenceEquals(_visibleItems, value))
                return;

            _visibleItems = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasVisibleItems));
            OnPropertyChanged(nameof(IsVanillaSearchNoResults));
            OnPropertyChanged(nameof(IsSearchNoResults));
            OnPropertyChanged(nameof(IsEmptyStateVisible));
        }
    }

    public bool HasVisibleItems => VisibleItems.Count > 0;

    public bool IsVanillaSearchNoResults =>
        IsVanillaCategoryActive &&
        ActiveCategory.State == DownloadListState.Loaded &&
        VisibleItems.Count == 0;

    public bool IsSearchNoResults =>
        IsContentCategoryActive &&
        ActiveCategory.State == DownloadListState.Empty &&
        HasSearchText;

    public bool IsEmptyStateVisible => ActiveCategory.IsEmpty && !IsSearchNoResults;

    public string SearchText
    {
        get => _searchText;
        set
        {
            value ??= string.Empty;
            if (_searchText == value)
                return;

            _searchText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSearchText));
            OnPropertyChanged(nameof(IsSearchNoResults));
            OnPropertyChanged(nameof(IsEmptyStateVisible));
            _clearSearchCommand.RaiseCanExecuteChanged();

            if (!_initialized)
                return;

            if (IsVanillaCategoryActive)
            {
                ApplyVanillaFilter();
                return;
            }

            _contentSession = null;
            _pageIndex = 0;
            _canGoNext = false;
            UpdatePagerState();
            ScheduleContentSearch();
        }
    }

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    public VanillaVersionFilterOption SelectedVanillaFilter
    {
        get => _selectedVanillaFilter;
        set
        {
            value ??= VanillaFilters[1];
            if (ReferenceEquals(_selectedVanillaFilter, value))
                return;

            _selectedVanillaFilter = value;
            OnPropertyChanged();

            if (_initialized && IsVanillaCategoryActive)
                ApplyVanillaFilter();
        }
    }

    public ICommand ClearSearchCommand => _clearSearchCommand;

    public string PageText => $"第 {_pageIndex + 1} 页";

    public bool CanGoPrevious => IsContentCategoryActive && _pageIndex > 0 && !_isSearching;

    public bool CanGoNext => IsContentCategoryActive && _canGoNext && !_isSearching;

    public ICommand PreviousPageCommand => _previousPageCommand;

    public ICommand NextPageCommand => _nextPageCommand;

    public ICommand RetrySearchCommand => _retrySearchCommand;

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;

        _initialized = true;
        await LoadActivePageAsync(0);
    }

    private void SelectCategory(DownloadCategoryViewModel category)
    {
        if (ReferenceEquals(category, _activeCategory))
            return;

        _iconCts.Cancel();
        _iconCts.Dispose();
        _iconCts = new CancellationTokenSource();
        CancelSearchDebounce();
        CancelSearchOperation();
        _contentSession = null;
        _pageIndex = 0;
        _canGoNext = false;

        var previousCategory = _activeCategory;

        CategoryTransitionRequested?.Invoke(
            this,
            new DownloadCategoryTransitionRequestedEventArgs(
                _activeCategory,
                category,
                Categories.IndexOf(category) > Categories.IndexOf(_activeCategory)));

        _activeCategory.ClearSelection();
        _activeCategory.IsActive = false;
        category.ClearSelection();
        category.IsActive = true;
        ActiveCategory = category;

        VisibleItems = category.Items;
        UpdateSelectionState();
        UpdatePagerState();
        CategoryChanged?.Invoke(this, EventArgs.Empty);

        _ = LoadActivePageAsync(0);
        _ = ReleaseCategoryThumbnailsLaterAsync(previousCategory);
    }

    private async Task LoadActivePageAsync(int pageIndex)
    {
        var category = ActiveCategory;
        var wasUnloaded = category.State == DownloadListState.NotLoaded;

        CancelSearchOperation();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var generation = ++_searchGeneration;
        _isSearching = true;
        category.BeginLoading();
        UpdatePagerState();

        try
        {
            await _context.InitializeAsync();

            IReadOnlyList<DownloadItemViewModel> items;
            if (category.Kind == DownloadCategoryKind.Vanilla)
            {
                var all = await GetVanillaItemsAsync(cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                _vanillaItems = all;
                items = ResourceSearchService.FilterVanilla(
                    all,
                    _searchText,
                    _selectedVanillaFilter.Value);
                category.ApplyItems(all, keepLoadedWhenEmpty: true);
                _pageIndex = 0;
                _canGoNext = false;
            }
            else
            {
                var contentKind = category.Kind.ToContentKind()
                    ?? throw new InstallException("未知的下载分类。");
                _contentSession ??= _search.CreateContentSession(contentKind, _searchText);
                var page = await _contentSession.GetPageAsync(pageIndex, cts.Token);
                items = BuildContentItems(category.Kind, page.Projects);
                category.ApplyItems(items);
                _pageIndex = pageIndex;
                _canGoNext = page.HasNext;
            }

            if (generation != _searchGeneration || cts.IsCancellationRequested)
                return;

            SetVisibleItems(items);
            OnPropertyChanged(nameof(IsVanillaSearchNoResults));
            OnPropertyChanged(nameof(IsSearchNoResults));
            UpdatePagerState();

            if (wasUnloaded)
                RowsLoaded?.Invoke(this, EventArgs.Empty);
            else
                FilterChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _searchGeneration)
            {
                category.FailLoading(DownloadText.SingleLine(ex.Message));
                VisibleItems = [];
                _canGoNext = false;
                OnPropertyChanged(nameof(IsSearchNoResults));
                UpdatePagerState();
                FilterChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            if (generation == _searchGeneration)
            {
                _isSearching = false;
                UpdatePagerState();
            }

            if (ReferenceEquals(_searchCts, cts))
                _searchCts = null;

            cts.Dispose();
        }
    }

    private async Task<IReadOnlyList<DownloadItemViewModel>> GetVanillaItemsAsync(
        CancellationToken cancellationToken)
    {
        if (_vanillaLoaded)
            return _vanillaItems;

        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_context.SelectedFolder is { } folder)
        {
            var installedVersions = await Task.Run(() => _context.Instances.List(folder));
            foreach (var version in installedVersions.Where(version => version.Loader == LoaderKind.Vanilla))
                installed.Add(version.VersionId);
        }

        var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
        var versions = await _context.Installer.GetMinecraftVersionsAsync(
            includeSnapshots: true,
            mirror,
            cancellationToken);

        var items = versions
            .Select(version =>
            {
                var kindLabel = DownloadText.VanillaKindLabel(version.Kind);
                return new DownloadItemViewModel(
                    DownloadCategoryKind.Vanilla,
                    project: null,
                    vanillaVersion: version,
                    title: version.Id,
                    subtitle: $"{kindLabel} · {version.ReleaseTime:yyyy-MM-dd}",
                    description:
                        $"Minecraft Java 版 {version.Id} {DownloadText.VanillaKindDescription(version.Kind)}。",
                    sourceText: "Mojang",
                    iconUrl: null,
                    isInstalled: installed.Contains(version.Id),
                    targetAvailable: _context.SelectedFolder is not null,
                    targetHint: "请先在主页选择游戏文件夹。",
                    install: InstallItemAsync);
            })
            .ToList();

        _vanillaLoaded = true;
        return items;
    }

    private IReadOnlyList<DownloadItemViewModel> BuildContentItems(
        DownloadCategoryKind kind,
        IReadOnlyList<ModProject> projects)
    {
        var installedModpacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (kind == DownloadCategoryKind.Modpack &&
            _context.SelectedFolder is { } folder)
        {
            var versions = _context.Instances.List(folder);
            foreach (var version in versions)
                installedModpacks.Add(version.FolderName);
        }

        var targetAvailable = kind == DownloadCategoryKind.Modpack
            ? _context.SelectedFolder is not null
            : _context.SelectedVersion is not null;
        var targetHint = kind == DownloadCategoryKind.Modpack
            ? "请先在主页选择游戏文件夹。"
            : "请先在主页选择实例。";

        var items = new List<DownloadItemViewModel>(projects.Count);
        foreach (var project in projects)
        {
            var installed = kind == DownloadCategoryKind.Modpack &&
                            installedModpacks.Contains(ProjectInstanceName(project));
            items.Add(new DownloadItemViewModel(
                kind,
                project,
                vanillaVersion: null,
                title: project.Name,
                subtitle: project.Summary,
                description: string.IsNullOrWhiteSpace(project.Summary)
                    ? "暂无简介。"
                    : project.Summary,
                sourceText: project.Source == ModSource.Modrinth ? "Modrinth" : "CurseForge",
                iconUrl: project.IconUrl,
                isInstalled: installed,
                targetAvailable: targetAvailable,
                targetHint: targetHint,
                install: InstallItemAsync));
        }

        return items;
    }

    private void ScheduleContentSearch()
    {
        CancelSearchDebounce();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        _ = RunDebouncedSearchAsync(cts);
    }

    private async Task RunDebouncedSearchAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(350, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!ReferenceEquals(_searchDebounceCts, cts))
            return;

        _searchDebounceCts = null;
        try
        {
            await LoadActivePageAsync(0);
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void CancelSearchDebounce()
    {
        var cts = _searchDebounceCts;
        _searchDebounceCts = null;
        cts?.Cancel();
        cts?.Dispose();
    }

    private void CancelSearchOperation()
    {
        var cts = _searchCts;
        _searchCts = null;
        cts?.Cancel();
        cts?.Dispose();
        _isSearching = false;
    }

    private void ApplyVanillaFilter()
    {
        var filtered = ResourceSearchService.FilterVanilla(
            _vanillaItems,
            _searchText,
            _selectedVanillaFilter.Value);
        SetVisibleItems(filtered);
        OnPropertyChanged(nameof(IsVanillaSearchNoResults));
        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetVisibleItems(IReadOnlyList<DownloadItemViewModel> items)
    {
        VisibleItems = items;
        if (ActiveCategory.SelectedItem is { } selected &&
            !items.Any(item => ReferenceEquals(item, selected)))
        {
            ActiveCategory.ClearSelection();
        }
    }

    private async Task GoToPageAsync(int pageIndex)
    {
        if (pageIndex < 0 || _isSearching || IsVanillaCategoryActive)
            return;

        if (pageIndex > _pageIndex && !_canGoNext)
            return;

        await LoadActivePageAsync(pageIndex);
    }

    private void UpdatePagerState()
    {
        _previousPageCommand.RaiseCanExecuteChanged();
        _nextPageCommand.RaiseCanExecuteChanged();
        _retrySearchCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(IsVanillaSearchNoResults));
        OnPropertyChanged(nameof(IsSearchNoResults));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
    }

    private void OnSelectedItemChanged(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _activeCategory))
            return;

        // 翻译只在点击按钮时发起；切换条目时取消尚未完成的翻译请求。
        CancelTranslationLoad();
        UpdateDetailNavigation(_activeCategory, _activeCategory.SelectedItem);
        UpdateSelectionState();
        SelectionChanged?.Invoke(this, EventArgs.Empty);

        if (_activeCategory.SelectedItem is not { } item)
        {
            CancelDetailLoad();
            return;
        }

        EnsureThumbnail(item);
        EnsureAnimatedIcon(item);
        item.ResetDescriptionDisplay();
        DetailChanged?.Invoke(this, EventArgs.Empty);
        _ = LoadItemDetailsAsync(item);
    }

    /// <summary>只在实际可见或选中时加载缩略图，避免整页解码全部图标。</summary>
    public void EnsureThumbnail(DownloadItemViewModel item)
    {
        if (item.HasThumbnail || item.ThumbnailLoading)
            return;

        if (item.VanillaVersion is not null)
        {
            item.EnsureVersionThumbnail();
            return;
        }

        if (string.IsNullOrWhiteSpace(item.IconUrl))
            return;

        _ = item.LoadThumbnailAsync(_context.ContentIcons, _iconCts.Token);
    }

    /// <summary>动图只在可见或选中时加载；已降采样并限制帧数。</summary>
    public void EnsureAnimatedIcon(DownloadItemViewModel item)
    {
        if (item.HasAnimatedIcon || item.AnimatedLoading || string.IsNullOrWhiteSpace(item.IconUrl))
            return;

        _ = item.LoadAnimatedIconAsync(_context.ContentIcons, _iconCts.Token);
    }

    private async Task ReleaseCategoryThumbnailsLaterAsync(DownloadCategoryViewModel category)
    {
        await Task.Delay(BeaconAnimations.PageDuration + TimeSpan.FromMilliseconds(120));
        if (ReferenceEquals(category, _activeCategory))
            return;

        category.ReleaseItemThumbnails();
        category.ReleaseItemAnimations();
    }

    /// <summary>
    /// 详情打开时压入一条可撤销操作；详情被其他方式关闭时移除，
    /// 保证鼠标第 4 键恢复的总是当前真实存在的状态。
    /// </summary>
    private void UpdateDetailNavigation(
        DownloadCategoryViewModel category,
        DownloadItemViewModel? selected)
    {
        _detailNavigationOperation?.Remove();
        _detailNavigationOperation = null;

        if (selected is null)
            return;

        _detailNavigationOperation = _context.Navigation.Push(
            "查看资源详情",
            category.ClearSelection);
    }

    private void UpdateSelectionState() =>
        OnPropertyChanged(nameof(IsRightPaneVisible));

    private async Task LoadItemDetailsAsync(DownloadItemViewModel item)
    {
        CancelDetailLoad();

        if (item.Kind == DownloadCategoryKind.Vanilla || item.LatestFile is not null)
            return;

        _detailCts = new CancellationTokenSource();
        var token = _detailCts.Token;

        item.SetTargetAvailable(IsTargetAvailable(item.Kind), TargetHint(item.Kind));
        item.BeginDetailLoading();

        try
        {
            var file = await EnsureLatestFileAsync(item, token);
            if (IsContentInstalled(item, file))
                item.MarkInstalled();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            item.FailDetail(DownloadText.SingleLine(ex.Message));
        }
    }

    /// <summary>点击“简介翻译”时才请求译文；已翻译时只在原文和译文之间切换。</summary>
    public async Task<bool> ToggleTranslationAsync(DownloadItemViewModel item)
    {
        if (item.HasTranslatedDescription)
        {
            item.ToggleDescription();
            return true;
        }

        if (!item.CanRequestTranslation)
            return false;

        return await LoadItemTranslationAsync(item);
    }

    /// <summary>只在用户点击翻译按钮时执行；切换选中项会取消尚未完成的请求。</summary>
    private async Task<bool> LoadItemTranslationAsync(DownloadItemViewModel item)
    {
        CancelTranslationLoad();

        if (item.Project is not { } project || !item.CanRequestTranslation)
            return false;

        var cts = new CancellationTokenSource();
        _translationCts = cts;
        item.BeginTranslation();

        try
        {
            var translation = await _context.Translations.TranslateAsync(
                project.Source,
                project.Id,
                cts.Token);

            if (cts.IsCancellationRequested)
            {
                // 请求已完成但条目已不再选中：复位状态，下次点击时重新请求。
                item.CancelTranslation();
                return false;
            }

            if (translation is null)
            {
                item.MarkTranslationUnavailable();
                return false;
            }

            item.ApplyTranslation(translation);
            item.ShowTranslation();
            return true;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            item.CancelTranslation();
            return false;
        }
        catch
        {
            if (!cts.IsCancellationRequested)
                item.FailTranslation();
            return false;
        }
        finally
        {
            if (ReferenceEquals(_translationCts, cts))
                _translationCts = null;

            // 取消时由发起请求的任务负责释放，避免请求仍在读取令牌时提前 Dispose。
            cts.Dispose();
        }
    }

    private void CancelTranslationLoad()
    {
        var cts = _translationCts;
        if (cts is null)
            return;

        _translationCts = null;
        cts.Cancel();
    }

    private async Task<ModFile> EnsureLatestFileAsync(
        DownloadItemViewModel item,
        CancellationToken cancellationToken)
    {
        if (item.LatestFile is { } existing)
            return existing;

        if (item.Source is not { } source || item.Project is not { } project)
            throw new InstallException("无法确定资源来源。");

        var (gameVersion, loader) = GetFileFilter(item);
        var page = await _context.ModCatalog.GetFilesAsync(
            source,
            project.Id,
            gameVersion,
            loader,
            offset: 0,
            pageSize: 1,
            cancellationToken: cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        var file = page.Files.FirstOrDefault()
            ?? throw new InstallException("没有可下载的文件。");

        item.ApplyFile(
            file,
            publishedText: file.Date?.ToLocalTime().ToString("yyyy-MM-dd"),
            sizeText: file.Length > 0 ? ByteFormatter.Format(file.Length) : null);
        return file;
    }

    private (string? GameVersion, LoaderKind? Loader) GetFileFilter(DownloadItemViewModel item)
    {
        var instance = _context.SelectedVersion;
        if (instance is null || item.Kind != DownloadCategoryKind.Mod)
            return (null, null);

        return (
            instance.BaseVersion,
            instance.Loader == LoaderKind.Vanilla ? null : instance.Loader);
    }

    private async Task InstallItemAsync(DownloadItemViewModel item)
    {
        if (!item.CanInstall)
            return;

        if (ReferenceEquals(ActiveCategory.SelectedItem, item))
            CancelDetailLoad();

        item.BeginInstall();
        var progress = new Progress<InstallProgress>(report =>
        {
            var percent = report.Total > 0
                ? (int)Math.Clamp(report.Completed * 100.0 / report.Total, 0, 100)
                : (int?)null;
            item.ReportProgress(percent);
        });

        try
        {
            switch (item.Kind)
            {
                case DownloadCategoryKind.Vanilla:
                    await InstallVanillaAsync(item, progress);
                    break;
                case DownloadCategoryKind.Modpack:
                    await InstallModpackAsync(item, progress);
                    break;
                default:
                    await InstallContentAsync(item, progress);
                    break;
            }

            item.MarkInstalled();
        }
        catch (OperationCanceledException)
        {
            item.CancelInstall();
        }
        catch (Exception ex)
        {
            item.FailInstall(DownloadText.SingleLine(ex.Message));
        }
        finally
        {
            item.EndInstall();
        }
    }

    private async Task InstallVanillaAsync(
        DownloadItemViewModel item,
        IProgress<InstallProgress> progress)
    {
        var folder = _context.SelectedFolder
            ?? throw new InstallException("请先在主页选择游戏文件夹。");
        var version = item.VanillaVersion
            ?? throw new InstallException("没有可安装的原版版本。");
        var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
        var instanceName = _context.Installer.GetAvailableInstanceName(folder, version.Id);

        await _context.Installer.InstallAsync(
            new GameInstallRequest(
                folder,
                instanceName,
                version.Id,
                LoaderKind.Vanilla,
                LoaderVersion: null,
                JavaPath: null,
                mirror),
            progress);
    }

    private async Task InstallModpackAsync(
        DownloadItemViewModel item,
        IProgress<InstallProgress> progress)
    {
        var folder = _context.SelectedFolder
            ?? throw new InstallException("请先在主页选择游戏文件夹。");
        var project = item.Project
            ?? throw new InstallException("无法确定整合包信息。");
        var file = await EnsureLatestFileAsync(item, CancellationToken.None);
        var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
        var instanceName = _context.Installer.GetAvailableInstanceName(
            folder,
            ProjectInstanceName(project));

        await _context.Modpacks.InstallAsync(
            folder,
            project,
            file,
            instanceName,
            mirror,
            progress);
    }

    private async Task InstallContentAsync(
        DownloadItemViewModel item,
        IProgress<InstallProgress> progress)
    {
        var instance = _context.SelectedVersion
            ?? throw new InstallException("请先在主页选择实例。");
        var file = await EnsureLatestFileAsync(item, CancellationToken.None);
        var kind = item.Kind.ToContentKind()
            ?? throw new InstallException("未知的下载分类。");

        string? worldName = null;
        if (kind == ContentKind.DataPack)
        {
            worldName = FindFirstWorld(instance.GameDirectory)
                ?? throw new InstallException("请先在实例中创建世界，再安装数据包。");
        }

        await _context.Mods.InstallAsync(
            instance,
            file,
            progress,
            cancellationToken: default,
            kind: kind,
            worldName: worldName);
    }

    private void CancelDetailLoad()
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = null;
    }

    private bool IsTargetAvailable(DownloadCategoryKind kind) =>
        kind is DownloadCategoryKind.Vanilla or DownloadCategoryKind.Modpack
            ? _context.SelectedFolder is not null
            : _context.SelectedVersion is not null;

    private static string TargetHint(DownloadCategoryKind kind) =>
        kind is DownloadCategoryKind.Vanilla or DownloadCategoryKind.Modpack
            ? "请先在主页选择游戏文件夹。"
            : "请先在主页选择实例。";

    private bool IsContentInstalled(DownloadItemViewModel item, ModFile file)
    {
        if (item.Kind is DownloadCategoryKind.Vanilla or DownloadCategoryKind.Modpack)
            return false;

        var instance = _context.SelectedVersion;
        if (instance is null)
            return false;

        var gameDirectory = instance.GameDirectory;
        var kind = item.Kind.ToContentKind();
        if (kind is null)
            return false;

        try
        {
            return item.Kind switch
            {
                DownloadCategoryKind.Map => Directory.Exists(Path.Combine(
                    gameDirectory,
                    "saves",
                    PathUtility.SanitizeFileName(
                        Path.GetFileNameWithoutExtension(file.FileName),
                        "下载的地图"))),
                DownloadCategoryKind.DataPack => FindFirstWorld(gameDirectory) is { } world &&
                    File.Exists(Path.Combine(world, "datapacks", file.FileName)),
                _ => File.Exists(Path.Combine(
                    gameDirectory,
                    kind.Value.InstallFolder(),
                    file.FileName)),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static string? FindFirstWorld(string gameDirectory)
    {
        var saves = Path.Combine(gameDirectory, "saves");
        if (!Directory.Exists(saves))
            return null;

        try
        {
            return Directory.EnumerateDirectories(saves)
                .FirstOrDefault(path => File.Exists(Path.Combine(path, "level.dat")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string ProjectInstanceName(ModProject project) =>
        PathUtility.SanitizeFileName(
            project.Name,
            "modpack",
            trimTrailingDots: true,
            maxLength: 60);

    /// <summary>详情「返回列表」按钮与鼠标第 4 键共用的统一后退入口。</summary>
    public void GoBack()
    {
        if (!_context.Navigation.GoBack())
            ActiveCategory.ClearSelection();
    }
}

public sealed class DownloadCategoryViewModel : ObservableObject
{
    private readonly Action<DownloadCategoryViewModel> _selectCategory;
    private DownloadListState _state = DownloadListState.NotLoaded;
    private DownloadItemViewModel? _selectedItem;
    private bool _isActive;
    private string _errorMessage = string.Empty;

    public DownloadCategoryViewModel(
        string name,
        DownloadCategoryKind kind,
        Action<DownloadCategoryViewModel> selectCategory)
    {
        Name = name;
        Kind = kind;
        _selectCategory = selectCategory;
        SelectCommand = new RelayCommand(() => _selectCategory(this));
    }

    public event EventHandler? SelectedItemChanged;

    public string Name { get; }

    public DownloadCategoryKind Kind { get; }

    private IReadOnlyList<DownloadItemViewModel> _items = [];

    public IReadOnlyList<DownloadItemViewModel> Items
    {
        get => _items;
        private set
        {
            if (ReferenceEquals(_items, value))
                return;

            _items = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasItems));
        }
    }

    public ICommand SelectCommand { get; }

    public DownloadListState State
    {
        get => _state;
        private set
        {
            if (_state == value)
                return;

            _state = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsWaiting));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(HasItems));
        }
    }

    public bool IsWaiting => State is DownloadListState.NotLoaded or DownloadListState.Loading;

    public bool IsEmpty => State == DownloadListState.Empty;

    public bool IsFailed => State == DownloadListState.Failed;

    public bool HasItems => State == DownloadListState.Loaded && Items.Count > 0;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (_errorMessage == value)
                return;

            _errorMessage = value;
            OnPropertyChanged();
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
                return;

            _isActive = value;
            OnPropertyChanged();
        }
    }

    public DownloadItemViewModel? SelectedItem
    {
        get => _selectedItem;
        private set
        {
            if (ReferenceEquals(_selectedItem, value))
                return;

            _selectedItem = value;
            OnPropertyChanged();
        }
    }

    public void BeginLoading()
    {
        ErrorMessage = string.Empty;
        State = DownloadListState.Loading;
    }

    public void ApplyItems(
        IReadOnlyList<DownloadItemViewModel> items,
        bool keepLoadedWhenEmpty = false)
    {
        foreach (var item in items)
            item.SelectCommand = new RelayCommand(() => SelectItem(item));

        Items = items;
        State = items.Count > 0 || keepLoadedWhenEmpty
            ? DownloadListState.Loaded
            : DownloadListState.Empty;
        OnPropertyChanged(nameof(HasItems));
    }

    public void FailLoading(string message)
    {
        Items = [];
        ErrorMessage = DownloadText.SingleLine(message);
        State = DownloadListState.Failed;
        OnPropertyChanged(nameof(HasItems));
    }

    public void ReleaseItemThumbnails()
    {
        foreach (var item in Items)
            item.ReleaseThumbnail();
    }

    public void ReleaseItemAnimations()
    {
        foreach (var item in Items)
            item.ReleaseAnimatedIcon();
    }

    public void SelectItem(DownloadItemViewModel item)
    {
        if (ReferenceEquals(SelectedItem, item))
        {
            ClearSelection();
            return;
        }

        if (SelectedItem is { } previous)
            previous.IsSelected = false;

        SelectedItem = item;
        item.IsSelected = true;
        SelectedItemChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSelection()
    {
        if (SelectedItem is not { } selected)
            return;

        selected.IsSelected = false;
        SelectedItem = null;
        SelectedItemChanged?.Invoke(this, EventArgs.Empty);
    }

}

public enum DescriptionTranslationState
{
    None,
    Translating,
    Ready,
    Unavailable,
    Failed,
}

public sealed class DownloadItemViewModel : ObservableObject
{
    private readonly Func<DownloadItemViewModel, Task> _install;
    private readonly AsyncRelayCommand _installCommand;
    private string _originalDescription;
    private string? _translatedDescription;
    private DescriptionTranslationState _translationState;
    private bool _showTranslatedDescription;
    private bool _isSelected;
    private bool _isInstalled;
    private bool _isInstalling;
    private bool _isDetailLoading;
    private bool _detailReady;
    private bool _targetAvailable;
    private int? _progressPercent;
    private string _versionText;
    private string? _publishedText;
    private string? _sizeText;
    private string _detailError = string.Empty;
    private string _installError = string.Empty;
    private string _targetHint;
    private ModFile? _latestFile;
    private Bitmap? _thumbnail;
    private bool _thumbnailLoading;
    private IAnimatedBitmap? _animatedIcon;
    private bool _animatedLoading;
    private bool _animationRequested;
    private int _animationEpoch;

    public DownloadItemViewModel(
        DownloadCategoryKind kind,
        ModProject? project,
        MinecraftVersionInfo? vanillaVersion,
        string title,
        string subtitle,
        string description,
        string sourceText,
        string? iconUrl,
        bool isInstalled,
        bool targetAvailable,
        string targetHint,
        Func<DownloadItemViewModel, Task> install)
    {
        Kind = kind;
        Project = project;
        VanillaVersion = vanillaVersion;
        Title = title;
        Subtitle = subtitle;
        _originalDescription = description;
        SupportsTranslation = project is not null && !LooksChinese(description);
        ProjectUrl = BuildProjectUrl(kind, project);
        ProjectLinkText = project is null
            ? string.Empty
            : project.Source == ModSource.CurseForge
                ? "转到 CurseForge"
                : "转到 Modrinth";
        SourceText = sourceText;
        IconUrl = iconUrl;
        _isInstalled = isInstalled;
        _targetAvailable = targetAvailable;
        _targetHint = targetHint;
        _detailReady = true;
        _versionText = vanillaVersion is not null
            ? DownloadText.VanillaKindLabel(vanillaVersion.Kind)
            : "最新版本";
        if (vanillaVersion is not null)
            _thumbnail = AssetIconLoader.LoadVersionBitmap(vanillaVersion.Kind);
        _publishedText = vanillaVersion?.ReleaseTime.ToLocalTime().ToString("yyyy-MM-dd");
        _install = install;
        _installCommand = new AsyncRelayCommand(
            () => _install(this),
            () => CanInstall);
    }

    public DownloadCategoryKind Kind { get; }

    public ModProject? Project { get; }

    public MinecraftVersionInfo? VanillaVersion { get; }

    public string Title { get; }

    public bool SupportsMcmod => Kind == DownloadCategoryKind.Mod;

    public string McmodSearchUrl =>
        "https://search.mcmod.cn/s?key=" +
        Uri.EscapeDataString(Title) +
        "&site=all&filter=0";

    public string Subtitle { get; }

    public string Description => _originalDescription;

    public string? ProjectUrl { get; }

    public bool HasProjectUrl => ProjectUrl is not null;

    public string ProjectLinkText { get; }

    /// <summary>原版版本暂时没有资源链接类按钮，等后续单独设计。</summary>
    public bool ShowDetailActions => Project is not null;

    /// <summary>简介不是中文时才请求译文；中文简介没有翻译的必要。</summary>
    public bool SupportsTranslation { get; }

    public bool IsPlainDescription => !SupportsTranslation;

    /// <summary>简介区当前显示原文（未切换到译文）。</summary>
    public bool ShowOriginalDescription =>
        SupportsTranslation && !_showTranslatedDescription;

    /// <summary>简介区当前显示译文，直接替换原文。</summary>
    public bool ShowTranslatedDescription =>
        SupportsTranslation &&
        _showTranslatedDescription &&
        HasTranslatedDescription;

    public bool IsShowingTranslation => _showTranslatedDescription;

    public bool ShowTranslationToggle => SupportsTranslation;

    /// <summary>已翻译时可在原文/译文间切换；未翻译时点击才会发起请求。</summary>
    public bool CanClickTranslationToggle =>
        HasTranslatedDescription || CanRequestTranslation;

    public string TranslationToggleText =>
        _showTranslatedDescription ? "原文简介" : "简介翻译";

    public string? TranslatedDescription => _translatedDescription;

    public bool HasTranslatedDescription => !string.IsNullOrWhiteSpace(_translatedDescription);

    public bool IsTranslating => _translationState == DescriptionTranslationState.Translating;

    public bool ShowTranslationStatus =>
        _translationState is
            DescriptionTranslationState.Translating or
            DescriptionTranslationState.Unavailable or
            DescriptionTranslationState.Failed;

    public string TranslationStatusText => _translationState switch
    {
        DescriptionTranslationState.Translating => "正在翻译…",
        DescriptionTranslationState.Unavailable => "暂无译文。",
        DescriptionTranslationState.Failed => "翻译加载失败，可再次点击重试。",
        _ => string.Empty,
    };

    public bool CanRequestTranslation =>
        SupportsTranslation &&
        _translationState is DescriptionTranslationState.None or DescriptionTranslationState.Failed;

    public string SourceText { get; }

    public ModSource? Source => Project?.Source;

    public string? IconUrl { get; }

    public ICommand? SelectCommand { get; internal set; }

    public ICommand InstallCommand => _installCommand;

    public ModFile? LatestFile => _latestFile;

    public Bitmap? Thumbnail => _thumbnail;

    public bool HasThumbnail => _thumbnail is not null;

    public bool ThumbnailLoading => _thumbnailLoading;

    public bool ShowThumbnail => _thumbnail is not null && _animatedIcon is null;

    public bool ShowPlaceholder => _thumbnail is null && _animatedIcon is null;

    public IAnimatedBitmap? AnimatedIcon => _animatedIcon;

    public bool HasAnimatedIcon => _animatedIcon is not null;

    public bool AnimatedLoading => _animatedLoading;

    public bool IsAnimationPlaying => _animationRequested || IsSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;

            _isSelected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsAnimationPlaying));

            if (!value && !_animationRequested)
                ScheduleAnimatedIconRelease();
        }
    }

    public bool IsInstalled
    {
        get => _isInstalled;
        private set
        {
            if (_isInstalled == value)
                return;

            _isInstalled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTargetHint));
            NotifyStatus();
        }
    }

    public bool IsInstalling
    {
        get => _isInstalling;
        private set
        {
            if (_isInstalling == value)
                return;

            _isInstalling = value;
            OnPropertyChanged();
            NotifyStatus();
        }
    }

    public bool IsDetailLoading
    {
        get => _isDetailLoading;
        private set
        {
            if (_isDetailLoading == value)
                return;

            _isDetailLoading = value;
            OnPropertyChanged();
        }
    }

    public bool DetailReady
    {
        get => _detailReady;
        private set
        {
            if (_detailReady == value)
                return;

            _detailReady = value;
            OnPropertyChanged();
        }
    }

    public bool TargetAvailable
    {
        get => _targetAvailable;
        private set
        {
            if (_targetAvailable == value)
                return;

            _targetAvailable = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasTargetHint));
        }
    }

    public string TargetHint
    {
        get => _targetHint;
        private set
        {
            if (_targetHint == value)
                return;

            _targetHint = value;
            OnPropertyChanged();
        }
    }

    public bool HasTargetHint => !TargetAvailable && !IsInstalled;

    public string VersionText
    {
        get => _versionText;
        private set
        {
            if (_versionText == value)
                return;

            _versionText = value;
            OnPropertyChanged();
        }
    }

    public string? PublishedText
    {
        get => _publishedText;
        private set
        {
            if (_publishedText == value)
                return;

            _publishedText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasPublished));
        }
    }

    public bool HasPublished => !string.IsNullOrWhiteSpace(PublishedText);

    public string? SizeText
    {
        get => _sizeText;
        private set
        {
            if (_sizeText == value)
                return;

            _sizeText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSize));
        }
    }

    public bool HasSize => !string.IsNullOrWhiteSpace(SizeText);

    public string DetailError
    {
        get => _detailError;
        private set
        {
            if (_detailError == value)
                return;

            _detailError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasDetailError));
        }
    }

    public bool HasDetailError => !string.IsNullOrWhiteSpace(DetailError);

    public string InstallError
    {
        get => _installError;
        private set
        {
            if (_installError == value)
                return;

            _installError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasInstallError));
        }
    }

    public bool HasInstallError => !string.IsNullOrWhiteSpace(InstallError);

    public bool HasStatus => IsInstalling || IsInstalled;

    public string StatusText => IsInstalling ? "下载中" : IsInstalled ? "已安装" : string.Empty;

    public bool IsDownloading => IsInstalling;

    public string ActionText => IsInstalling
        ? (_progressPercent is { } percent ? $"下载中 {percent}%" : "下载中…")
        : IsInstalled
            ? "已安装"
            : "下载";

    public bool CanInstall =>
        TargetAvailable &&
        !IsInstalled &&
        !IsInstalling;

    public void BeginTranslation()
    {
        if (!CanRequestTranslation)
            return;

        _translationState = DescriptionTranslationState.Translating;
        NotifyTranslation();
    }

    public void ApplyTranslation(ModTranslation translation)
    {
        _translationState = DescriptionTranslationState.Ready;
        _translatedDescription = translation.Translated;

        // 翻译接口会返回它实际翻译的原文；以这份原文为准，避免原文与译文对不上。
        if (!string.IsNullOrWhiteSpace(translation.Original) &&
            !string.Equals(_originalDescription, translation.Original, StringComparison.Ordinal))
        {
            _originalDescription = translation.Original;
            OnPropertyChanged(nameof(Description));
        }

        NotifyTranslation();
    }

    public void MarkTranslationUnavailable()
    {
        _translationState = DescriptionTranslationState.Unavailable;
        _translatedDescription = null;
        ResetDescriptionDisplay();
        NotifyTranslation();
    }

    public void FailTranslation()
    {
        _translationState = DescriptionTranslationState.Failed;
        _translatedDescription = null;
        ResetDescriptionDisplay();
        NotifyTranslation();
    }

    public void CancelTranslation()
    {
        if (_translationState != DescriptionTranslationState.Translating)
            return;

        _translationState = DescriptionTranslationState.None;
        ResetDescriptionDisplay();
        NotifyTranslation();
    }

    /// <summary>在原文和译文之间切换显示，直接替换简介内容。</summary>
    public void ToggleDescription()
    {
        if (!HasTranslatedDescription)
            return;

        _showTranslatedDescription = !_showTranslatedDescription;
        NotifyDescriptionDisplay();
    }

    /// <summary>译文刚加载完成时直接显示译文。</summary>
    public void ShowTranslation()
    {
        if (!HasTranslatedDescription || _showTranslatedDescription)
            return;

        _showTranslatedDescription = true;
        NotifyDescriptionDisplay();
    }

    /// <summary>重新选中条目时回到原文视图。</summary>
    public void ResetDescriptionDisplay()
    {
        if (!_showTranslatedDescription)
            return;

        _showTranslatedDescription = false;
        NotifyDescriptionDisplay();
    }

    private void NotifyDescriptionDisplay()
    {
        OnPropertyChanged(nameof(ShowOriginalDescription));
        OnPropertyChanged(nameof(ShowTranslatedDescription));
        OnPropertyChanged(nameof(IsShowingTranslation));
        OnPropertyChanged(nameof(TranslationToggleText));
    }

    private void NotifyTranslation()
    {
        OnPropertyChanged(nameof(TranslatedDescription));
        OnPropertyChanged(nameof(HasTranslatedDescription));
        OnPropertyChanged(nameof(IsTranslating));
        OnPropertyChanged(nameof(ShowTranslationStatus));
        OnPropertyChanged(nameof(TranslationStatusText));
        OnPropertyChanged(nameof(CanRequestTranslation));
        OnPropertyChanged(nameof(CanClickTranslationToggle));
        OnPropertyChanged(nameof(ShowTranslatedDescription));
    }

    private static string? BuildProjectUrl(
        DownloadCategoryKind kind,
        ModProject? project)
    {
        if (project is null || string.IsNullOrWhiteSpace(project.Slug))
            return null;

        var slug = Uri.EscapeDataString(project.Slug);
        if (project.Source == ModSource.Modrinth)
        {
            var type = kind switch
            {
                DownloadCategoryKind.Mod => "mod",
                DownloadCategoryKind.Modpack => "modpack",
                DownloadCategoryKind.ResourcePack => "resourcepack",
                DownloadCategoryKind.Shader => "shader",
                DownloadCategoryKind.DataPack => "datapack",
                _ => null,
            };

            return type is null
                ? null
                : $"https://modrinth.com/{type}/{slug}";
        }

        var curseForgeType = kind switch
        {
            DownloadCategoryKind.Mod => "mc-mods",
            DownloadCategoryKind.Modpack => "modpacks",
            DownloadCategoryKind.ResourcePack => "texture-packs",
            DownloadCategoryKind.Shader => "shaders",
            DownloadCategoryKind.DataPack => "data-packs",
            DownloadCategoryKind.Map => "worlds",
            _ => null,
        };

        return curseForgeType is null
            ? null
            : $"https://www.curseforge.com/minecraft/{curseForgeType}/{slug}";
    }

    private static bool LooksChinese(string text)
    {
        var han = 0;
        var letters = 0;

        foreach (var ch in text)
        {
            if (IsHan(ch))
            {
                han++;
            }
            else if (char.IsLetter(ch))
            {
                letters++;
            }
        }

        return han > 0 && han * 2 >= letters;
    }

    private static bool IsHan(char ch)
    {
        var code = (int)ch;
        return (code >= 0x3400 && code <= 0x4DBF) ||
               (code >= 0x4E00 && code <= 0x9FFF) ||
               (code >= 0xF900 && code <= 0xFAFF);
    }

    public void ReleaseThumbnail()
    {
        if (_thumbnail is null)
            return;

        // 原版图标是所有条目共享的静态资源，不能随分类释放；
        // 否则缓存中会留下已释放的位图，切回原版分类时图标全部消失。
        if (VanillaVersion is not null)
            return;

        _thumbnail.Dispose();
        _thumbnail = null;
        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(HasThumbnail));
        NotifyIconVisibility();
    }

    /// <summary>原版图标失败或缺失时，从共享资源重新取一次。</summary>
    public void EnsureVersionThumbnail()
    {
        if (_thumbnail is not null || VanillaVersion is not { } version)
            return;

        _thumbnail = AssetIconLoader.LoadVersionBitmap(version.Kind);
        if (_thumbnail is null)
            return;

        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(HasThumbnail));
        NotifyIconVisibility();
    }

    public void BeginAnimation()
    {
        _animationEpoch++;
        if (_animationRequested)
            return;

        _animationRequested = true;
        OnPropertyChanged(nameof(IsAnimationPlaying));
    }

    public void EndAnimation()
    {
        if (!_animationRequested)
            return;

        _animationRequested = false;
        OnPropertyChanged(nameof(IsAnimationPlaying));

        if (!IsSelected)
            ScheduleAnimatedIconRelease();
    }

    public void ReleaseAnimatedIcon()
    {
        var icon = _animatedIcon;
        if (icon is null)
            return;

        // 先让绑定把 Source 置空，再释放帧，避免控件仍引用已释放的位图。
        _animatedIcon = null;
        OnPropertyChanged(nameof(AnimatedIcon));
        OnPropertyChanged(nameof(HasAnimatedIcon));
        NotifyIconVisibility();
        icon.Dispose();
    }

    public async Task LoadAnimatedIconAsync(
        ContentIconLoader loader,
        CancellationToken cancellationToken)
    {
        if (_animatedIcon is not null || _animatedLoading || string.IsNullOrWhiteSpace(IconUrl))
            return;

        _animatedLoading = true;
        try
        {
            var icon = await loader.LoadAnimatedThumbnailAsync(IconUrl, cancellationToken);
            if (icon is null)
                return;

            if (cancellationToken.IsCancellationRequested ||
                (!_animationRequested && !IsSelected))
            {
                icon.Dispose();
                return;
            }

            _animatedIcon = icon;
            OnPropertyChanged(nameof(AnimatedIcon));
            OnPropertyChanged(nameof(HasAnimatedIcon));
            NotifyIconVisibility();
        }
        catch (OperationCanceledException)
        {
            // 切换分类时取消；下次可见时重新加载。
        }
        catch
        {
            // 动图只是装饰，失败时继续显示静态首帧。
        }
        finally
        {
            _animatedLoading = false;
        }
    }

    private void ScheduleAnimatedIconRelease()
    {
        var epoch = ++_animationEpoch;
        _ = ReleaseAnimatedIconLaterAsync(epoch);
    }

    private async Task ReleaseAnimatedIconLaterAsync(int epoch)
    {
        await Task.Delay(250);
        if (epoch == _animationEpoch && !_animationRequested && !IsSelected)
            ReleaseAnimatedIcon();
    }

    private void NotifyIconVisibility()
    {
        OnPropertyChanged(nameof(ShowThumbnail));
        OnPropertyChanged(nameof(ShowPlaceholder));
    }

    public async Task LoadThumbnailAsync(
        ContentIconLoader loader,
        CancellationToken cancellationToken)
    {
        if (_thumbnail is not null || _thumbnailLoading || string.IsNullOrWhiteSpace(IconUrl))
            return;

        _thumbnailLoading = true;
        try
        {
            var thumbnail = await loader.LoadStaticAsync(
                IconUrl,
                decodeWidth: 128,
                cancellationToken);
            if (thumbnail is null || cancellationToken.IsCancellationRequested)
            {
                thumbnail?.Dispose();
                return;
            }

            _thumbnail = thumbnail;
            OnPropertyChanged(nameof(Thumbnail));
            OnPropertyChanged(nameof(HasThumbnail));
            NotifyIconVisibility();
        }
        catch (OperationCanceledException)
        {
            // 切换分类时取消；下次可见时重新加载。
        }
        catch
        {
            // 图标只是装饰，加载失败时保留占位。
        }
        finally
        {
            _thumbnailLoading = false;
        }
    }

    public void BeginDetailLoading()
    {
        IsDetailLoading = true;
        DetailError = string.Empty;
        if (string.IsNullOrWhiteSpace(VersionText))
            VersionText = "最新版本";
        NotifyCanInstall();
    }

    public void ApplyFile(ModFile file, string? publishedText, string? sizeText)
    {
        _latestFile = file;
        VersionText = string.IsNullOrWhiteSpace(file.DisplayName)
            ? file.FileName
            : file.DisplayName;
        PublishedText = publishedText;
        SizeText = sizeText;
        DetailError = string.Empty;
        IsDetailLoading = false;
        DetailReady = true;
        OnPropertyChanged(nameof(LatestFile));
        NotifyCanInstall();
    }

    public void FailDetail(string message)
    {
        DetailError = DownloadText.SingleLine(message, "无法获取版本信息。");
        if (string.IsNullOrWhiteSpace(VersionText))
            VersionText = "最新版本";
        IsDetailLoading = false;
        NotifyCanInstall();
    }

    public void SetTargetAvailable(bool available, string hint)
    {
        TargetAvailable = available;
        TargetHint = hint;
        NotifyCanInstall();
    }

    public void MarkInstalled()
    {
        IsInstalled = true;
        IsInstalling = false;
        NotifyCanInstall();
    }

    public void BeginInstall()
    {
        IsInstalling = true;
        _progressPercent = null;
        InstallError = string.Empty;
        DetailError = string.Empty;
        NotifyStatus();
        NotifyCanInstall();
    }

    public void ReportProgress(int? percent)
    {
        if (_progressPercent == percent)
            return;

        _progressPercent = percent;
        OnPropertyChanged(nameof(ActionText));
    }

    public void FailInstall(string message)
    {
        InstallError = DownloadText.SingleLine(message, "下载失败。");
        IsInstalling = false;
        _progressPercent = null;
        NotifyStatus();
        NotifyCanInstall();
    }

    public void CancelInstall()
    {
        IsInstalling = false;
        _progressPercent = null;
        NotifyStatus();
        NotifyCanInstall();
    }

    public void EndInstall()
    {
        if (!IsInstalling)
            return;

        IsInstalling = false;
        NotifyStatus();
        NotifyCanInstall();
    }

    private void NotifyStatus()
    {
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(ActionText));
    }

    private void NotifyCanInstall()
    {
        OnPropertyChanged(nameof(CanInstall));
        _installCommand.RaiseCanExecuteChanged();
    }

}

internal static class DownloadCategoryKindInfo
{
    public static ContentKind? ToContentKind(this DownloadCategoryKind kind) => kind switch
    {
        DownloadCategoryKind.Mod => ContentKind.Mod,
        DownloadCategoryKind.Modpack => ContentKind.Modpack,
        DownloadCategoryKind.ResourcePack => ContentKind.ResourcePack,
        DownloadCategoryKind.Shader => ContentKind.Shader,
        DownloadCategoryKind.DataPack => ContentKind.DataPack,
        DownloadCategoryKind.Map => ContentKind.World,
        _ => null,
    };
}

internal static class DownloadText
{
    public static string VanillaKindLabel(MinecraftVersionKind kind) => kind switch
    {
        MinecraftVersionKind.Release => "正式版",
        MinecraftVersionKind.Snapshot => "快照",
        MinecraftVersionKind.AprilFools => "愚人节",
        MinecraftVersionKind.OldBeta => "远古 Beta",
        MinecraftVersionKind.OldAlpha => "远古 Alpha",
        _ => "未知版本",
    };

    public static string VanillaKindDescription(MinecraftVersionKind kind) => kind switch
    {
        MinecraftVersionKind.Release => "正式版",
        MinecraftVersionKind.Snapshot => "快照",
        MinecraftVersionKind.AprilFools => "愚人节版本",
        MinecraftVersionKind.OldBeta => "远古 Beta 版本",
        MinecraftVersionKind.OldAlpha => "远古 Alpha 版本",
        _ => "版本",
    };

    public static string SingleLine(string? message, string fallback = "操作失败。")
    {
        if (string.IsNullOrWhiteSpace(message))
            return fallback;

        var firstLine = message
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?
            .Trim();

        if (string.IsNullOrEmpty(firstLine))
            return fallback;

        return firstLine.Length > 160
            ? firstLine[..160] + "…"
            : firstLine;
    }
}
