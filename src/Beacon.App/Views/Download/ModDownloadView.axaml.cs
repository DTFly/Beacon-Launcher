using Beacon.App.Ui;
using Beacon.Core.Utilities;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Labs.AnimatedImage;
using Avalonia.Media;
using Avalonia.Threading;
using Beacon.App.Services;
using Beacon.Core.Files;
using Beacon.Core.Install;
using Beacon.Core.Mods;
using Beacon.Core.Versions;

namespace Beacon.App.Views.Download;

public partial class ModDownloadView : UserControl
{
    private const int PageSize = 20;
    private const int FilePageSize = 5000;

    private static readonly IBrush NormalBrush = new SolidColorBrush(Color.Parse("#1F2937"));
    private static readonly IBrush HintBrush = new SolidColorBrush(Color.Parse("#8A919C"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#B42318"));
    private static readonly IBrush ReleaseBrush = new SolidColorBrush(Color.Parse("#1F7A4D"));
    private static readonly IBrush BetaBrush = new SolidColorBrush(Color.Parse("#B45309"));
    private static readonly IBrush AlphaBrush = new SolidColorBrush(Color.Parse("#B42318"));
    private static readonly IBrush UnknownReleaseBrush = new SolidColorBrush(Color.Parse("#6B7280"));

    private readonly LauncherContext _context;
    private readonly ContentKind _kind;
    private readonly string _kindName;
    private readonly DispatcherTimer _searchTimer;
    private static readonly Dictionary<string, string> CfCategoryAliases =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["API and Library"] = "library",
            ["Adventure and RPG"] = "adventure",
            ["Armor, Tools, and Weapons"] = "equipment",
            ["Cosmetic"] = "decoration",
            ["Farming"] = "food",
            ["Map and Information"] = "utility",
            ["Miscellaneous"] = "utility",
            ["Server Utility"] = "management",
            ["Redstone"] = "game-mechanics",
            ["World Gen"] = "worldgen",
            ["Energy"] = "technology",
            ["Create"] = "technology",
        };

    private static readonly HashSet<string> LoaderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fabric",
        "Forge",
        "NeoForge",
        "Quilt",
        "LiteLoader",
        "Rift",
    };

    private readonly List<VersionSummary> _targets = [];
    private readonly List<string> _versionOptions = [];
    private readonly List<CategoryChoice> _categories = [];
    private readonly List<ModFile> _loadedFiles = [];
    private readonly List<Button> _fileRows = [];
    private readonly Dictionary<string, FileGroupView> _fileGroupViews =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _expandedFileGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seenProjects = new(StringComparer.OrdinalIgnoreCase);

    private sealed class FileGroupView
    {
        public required string Group { get; init; }
        public required IReadOnlyList<ModFile> Files { get; init; }
        public required StackPanel Content { get; init; }
        public required RotateTransform Chevron { get; init; }
        public required List<Button> Rows { get; init; }
    }

    private sealed record CategoryChoice(
        string Name,
        string? CurseForgeId,
        string? ModrinthId);

    private VersionSummary? _target;
    private ModProject? _selectedMod;
    private ModFile? _selectedFile;
    private string? _fileVersionFilter;
    private string? _fileLoaderFilter;
    private int? _fileReleaseFilter;
    private bool _updatingFileFilters;
    private CategoryChoice? _selectedCategory;
    private string? _folderId;
    private string? _gameVersion;
    private LoaderKind? _loaderFilter;
    private ModSource? _sourceFilter;
    private ModSort _sort = ModSort.Default;
    private int _pageIndex;
    private int _totalCount;
    private int _filesLoaded;
    private int _filesTotal;
    private bool _activated;
    private bool _filtersLoaded;
    private bool _updatingFilters;
    private bool _updatingTarget;
    private bool _updatingWorld;
    private string? _worldName;
    private bool _searching;
    private bool _loadingFiles;
    private bool _installing;
    private bool _targetsDirty;
    private CancellationTokenSource? _filtersCts;
    private CancellationTokenSource? _categoryCts;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _filesCts;
    private CancellationTokenSource? _installCts;

    public ModDownloadView() : this(new LauncherContext(), ContentKind.Mod)
    {
    }

    public ModDownloadView(LauncherContext context) : this(context, ContentKind.Mod)
    {
    }

    public ModDownloadView(LauncherContext context, ContentKind kind)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _kind = kind;
        _kindName = kind.DisplayName();
        InitializeComponent();

        _searchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450),
        };
        _searchTimer.Tick += OnSearchTimerTick;

        SearchBox.PlaceholderText = $"搜索 {_kindName}…";
        ModTitle.Text = $"选择一个{_kindName}";
        LoaderFilterCombo.IsVisible = kind.SupportsLoader();
        FileLoaderCombo.IsVisible = kind.SupportsLoader();
        WorldRow.IsVisible = kind == ContentKind.DataPack;
        if (!kind.SupportsLoader() && FileFilterGrid is not null)
        {
            FileFilterGrid.ColumnDefinitions = new ColumnDefinitions("*,8,*");
            Grid.SetColumn(FileReleaseCombo, 2);
        }

        _context.StateChanged += OnContextStateChanged;

        _updatingFilters = true;
        try
        {
            LoaderFilterCombo.ItemsSource = new List<string>
            {
                "全部加载器",
                "Fabric",
                "Forge",
                "NeoForge",
                "Quilt",
            };
            LoaderFilterCombo.SelectedIndex = 0;

            SourceCombo.ItemsSource = kind.SupportsModrinth()
                ? new List<string> { "全部", "CurseForge", "Modrinth" }
                : new List<string> { "全部", "CurseForge" };
            SourceCombo.SelectedIndex = 0;

            SortCombo.ItemsSource = new List<string> { "默认", "下载量" };
            SortCombo.SelectedIndex = 0;
        }
        finally
        {
            _updatingFilters = false;
        }

        UpdateInstallButtonText();
    }

    public void Activate()
    {
        _activated = true;

        if (!_filtersLoaded)
            _ = InitializeAsync();
        else if (_targetsDirty)
            LoadTargets(force: true);
    }

    public void Deactivate()
    {
        _activated = false;
        _searchTimer.Stop();
    }

    private async Task InitializeAsync()
    {
        if (_filtersCts is not null)
            return;

        var cts = new CancellationTokenSource();
        _filtersCts = cts;
        _filtersLoaded = true;

        try
        {
            LoadTargets(force: true);

            var defaultVersion = _target?.BaseVersion;

            // 先让列表可以搜索，版本清单和分类在后台补充，避免首屏等待两三个请求。
            _versionOptions.Clear();
            if (!string.IsNullOrWhiteSpace(defaultVersion))
                _versionOptions.Add(defaultVersion);

            _updatingFilters = true;
            try
            {
                var initialVersions = new List<string> { "全部版本" };
                initialVersions.AddRange(_versionOptions);
                GameVersionCombo.ItemsSource = initialVersions;
                GameVersionCombo.SelectedIndex = 0;

                LoaderFilterCombo.SelectedIndex = 0;

                CategoryCombo.ItemsSource = new List<string> { "全部分类" };
                CategoryCombo.SelectedIndex = 0;
            }
            finally
            {
                _updatingFilters = false;
            }

            ReadFilters();
            _ = SearchAsync(0);

            var categoriesTask = ReloadCategoriesAsync();
            await LoadVersionsAsync(defaultVersion, cts.Token).ConfigureAwait(true);
            await categoriesTask.ConfigureAwait(true);
        }
        finally
        {
            _filtersCts = null;
            cts.Dispose();
        }
    }

    private async Task LoadVersionsAsync(string? defaultVersion, CancellationToken cancellationToken)
    {
        List<string> releases;
        try
        {
            var mirror = MirrorResolver.Parse(_context.Settings.Get().Mirror);
            var versions = await _context.Installer
                .GetMinecraftVersionsAsync(
                    includeSnapshots: true,
                    mirror,
                    cancellationToken)
                .ConfigureAwait(true);

            releases = versions
                .Where(version => version.IsRelease)
                .Select(version => version.Id)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(defaultVersion) &&
            !releases.Contains(defaultVersion, StringComparer.OrdinalIgnoreCase))
        {
            releases.Insert(0, defaultVersion);
        }

        _versionOptions.Clear();
        _versionOptions.AddRange(releases);

        var currentSelection = GameVersionCombo.SelectedItem as string;

        _updatingFilters = true;
        try
        {
            var items = new List<string> { "全部版本" };
            items.AddRange(_versionOptions);
            GameVersionCombo.ItemsSource = items;

            var selectedIndex = 0;
            if (!string.IsNullOrWhiteSpace(currentSelection) &&
                !string.Equals(currentSelection, "全部版本", StringComparison.Ordinal))
            {
                var index = _versionOptions.FindIndex(version =>
                    string.Equals(version, currentSelection, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    selectedIndex = index + 1;
            }
            else if (string.IsNullOrWhiteSpace(currentSelection) &&
                     !string.IsNullOrWhiteSpace(defaultVersion))
            {
                var index = _versionOptions.FindIndex(version =>
                    string.Equals(version, defaultVersion, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    selectedIndex = index + 1;
            }

            GameVersionCombo.SelectedIndex = selectedIndex;
        }
        finally
        {
            _updatingFilters = false;
        }

        ReadFilters();
    }

    private async Task ReloadCategoriesAsync()
    {
        _categoryCts?.Cancel();
        _categoryCts?.Dispose();
        var cts = new CancellationTokenSource();
        _categoryCts = cts;
        var filter = _sourceFilter;

        List<CategoryChoice> choices;
        try
        {
            choices = await LoadCategoryChoicesAsync(filter, cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            choices = [];
        }

        if (filter != _sourceFilter)
            return;

        _categories.Clear();
        _categories.AddRange(choices);

        _updatingFilters = true;
        try
        {
            var items = new List<string> { "全部分类" };
            items.AddRange(_categories.Select(category => category.Name));
            CategoryCombo.ItemsSource = items;
            CategoryCombo.SelectedIndex = 0;
        }
        finally
        {
            _updatingFilters = false;
        }

        ReadFilters();
    }

    private async Task<List<CategoryChoice>> LoadCategoryChoicesAsync(
        ModSource? filter,
        CancellationToken cancellationToken)
    {
        if (filter is { } source)
        {
            var categories = await _context.ModCatalog
                .GetCategoriesAsync(source, _kind, cancellationToken)
                .ConfigureAwait(true);

            return categories
                .Select(category => new CategoryChoice(
                    category.Name,
                    source == ModSource.CurseForge ? category.Id : null,
                    source == ModSource.Modrinth ? category.Id : null))
                .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        if (!_kind.SupportsModrinth())
        {
            try
            {
                var onlyCurseForge = await _context.ModCatalog
                    .GetCategoriesAsync(ModSource.CurseForge, _kind, cancellationToken)
                    .ConfigureAwait(true);
                return onlyCurseForge
                    .Select(category => new CategoryChoice(category.Name, category.Id, null))
                    .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                return [];
            }
        }

        IReadOnlyList<ModCategory> curseForge;
        IReadOnlyList<ModCategory> modrinth;

        try
        {
            curseForge = await _context.ModCatalog
                .GetCategoriesAsync(ModSource.CurseForge, _kind, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            curseForge = [];
        }

        try
        {
            modrinth = await _context.ModCatalog
                .GetCategoriesAsync(ModSource.Modrinth, _kind, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            modrinth = [];
        }

        var choices = new List<CategoryChoice>();
        var usedModrinth = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var category in curseForge)
        {
            var modrinthId = MapCurseForgeCategory(category.Name, modrinth);
            if (modrinthId is not null)
                usedModrinth.Add(modrinthId);

            choices.Add(new CategoryChoice(category.Name, category.Id, modrinthId));
        }

        foreach (var category in modrinth)
        {
            if (usedModrinth.Add(category.Id))
                choices.Add(new CategoryChoice(category.Name, null, category.Id));
        }

        return choices
            .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string? MapCurseForgeCategory(
        string curseForgeName,
        IReadOnlyList<ModCategory> modrinth)
    {
        if (CfCategoryAliases.TryGetValue(curseForgeName, out var alias) &&
            modrinth.Any(category =>
                string.Equals(category.Id, alias, StringComparison.OrdinalIgnoreCase)))
        {
            return alias;
        }

        var key = NormalizeCategoryKey(curseForgeName);
        return modrinth
            .FirstOrDefault(category =>
                string.Equals(
                    NormalizeCategoryKey(category.Id),
                    key,
                    StringComparison.OrdinalIgnoreCase))
            ?.Id;
    }

    private static string NormalizeCategoryKey(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private void OnSourceChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingFilters)
            return;

        var source = SourceCombo.SelectedIndex switch
        {
            1 => ModSource.CurseForge,
            2 => ModSource.Modrinth,
            _ => (ModSource?)null,
        };

        if (source == _sourceFilter)
            return;

        _sourceFilter = source;
        ClearModSelection();
        _categoryCts?.Cancel();
        _categories.Clear();
        _selectedCategory = null;

        _updatingFilters = true;
        try
        {
            CategoryCombo.ItemsSource = new List<string> { "全部分类" };
            CategoryCombo.SelectedIndex = 0;
        }
        finally
        {
            _updatingFilters = false;
        }

        ReadFilters();

        if (!_filtersLoaded)
            return;

        _ = ReloadCategoriesAsync();
        _ = SearchAsync(0);
    }

    private void LoadTargets(bool force)
    {
        var folder = _context.SelectedFolder;
        var folderId = folder?.Id;

        if (!force &&
            string.Equals(_folderId, folderId, StringComparison.OrdinalIgnoreCase) &&
            _targets.Count > 0)
        {
            return;
        }

        _targetsDirty = false;
        _folderId = folderId;
        var previousName = _target?.FolderName;
        _targets.Clear();

        if (_kind == ContentKind.Modpack)
        {
            _updatingTarget = true;
            try
            {
                TargetCombo.ItemsSource = folder is null
                    ? new List<string>()
                    : new List<string> { "新建实例 · " + folder.Name };
                TargetCombo.SelectedIndex = folder is null ? -1 : 0;
                TargetCombo.IsEnabled = folder is not null && !_installing;
                TargetCombo.PlaceholderText = folder is null
                    ? "没有可用游戏文件夹"
                    : "新建实例";
                _target = null;
            }
            finally
            {
                _updatingTarget = false;
            }

            UpdateInstallButtonText();
            return;
        }

        if (folder is not null)
        {
            try
            {
                _targets.AddRange(
                    _context.Instances
                        .List(folder)
                        .Where(version =>
                            !_kind.SupportsLoader() ||
                            version.Loader != LoaderKind.Vanilla)
                        .OrderBy(version => version.FolderName, StringComparer.CurrentCultureIgnoreCase));
            }
            catch
            {
                _targets.Clear();
            }
        }

        _updatingTarget = true;
        try
        {
            TargetCombo.ItemsSource = _targets
                .Select(version =>
                    $"{version.FolderName} · {version.Loader.DisplayName()} " +
                    $"{version.LoaderVersion} · {version.BaseVersion ?? "版本未知"}")
                .ToList();

            var selectedIndex = -1;
            if (!string.IsNullOrWhiteSpace(previousName))
            {
                selectedIndex = _targets.FindIndex(version =>
                    string.Equals(version.FolderName, previousName, StringComparison.OrdinalIgnoreCase));
            }

            if (selectedIndex < 0 && _context.SelectedVersion is { } current)
            {
                selectedIndex = _targets.FindIndex(version =>
                    string.Equals(version.FolderName, current.FolderName, StringComparison.OrdinalIgnoreCase));
            }

            if (selectedIndex < 0 && _targets.Count > 0)
                selectedIndex = 0;

            TargetCombo.SelectedIndex = selectedIndex;
            TargetCombo.IsEnabled = _targets.Count > 0 && !_installing;
            TargetCombo.PlaceholderText = _targets.Count > 0
                ? "选择实例"
                : "没有可安装实例";
            _target = selectedIndex >= 0 ? _targets[selectedIndex] : null;
        }
        finally
        {
            _updatingTarget = false;
        }

        if (_kind == ContentKind.DataPack)
            LoadWorlds();

        UpdateInstallButtonText();
    }

    private void OnTargetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingTarget)
            return;

        if (_kind == ContentKind.Modpack)
        {
            _target = null;
            UpdateInstallButtonText();
            return;
        }

        var index = TargetCombo.SelectedIndex;
        _target = index >= 0 && index < _targets.Count ? _targets[index] : null;

        if (_kind == ContentKind.DataPack)
            LoadWorlds();

        if (_selectedMod is not null &&
            (_selectedFile is null || !IsFileCompatible(_selectedFile)))
        {
            _selectedFile = ChoosePreferredFile(GetVisibleFiles());
            RenderFileGroups(reset: false, CancellationToken.None);
        }

        UpdateInstallButtonText();
    }

    private void OnWorldChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingWorld)
            return;

        _worldName = WorldCombo.SelectedIndex >= 0
            ? WorldCombo.SelectedItem as string
            : null;
        UpdateInstallButtonText();
    }

    private void LoadWorlds()
    {
        var worlds = new List<string>();
        if (_kind == ContentKind.DataPack &&
            _target?.GameDirectory is { } gameDirectory)
        {
            var saves = Path.Combine(gameDirectory, "saves");
            try
            {
                if (Directory.Exists(saves))
                {
                    worlds.AddRange(
                        Directory.EnumerateDirectories(saves)
                            .Where(path => File.Exists(Path.Combine(path, "level.dat")))
                            .Select(path => Path.GetFileName(path))
                            .Where(name => !string.IsNullOrWhiteSpace(name))
                            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase));
                }
            }
            catch
            {
                worlds.Clear();
            }
        }

        _updatingWorld = true;
        try
        {
            WorldCombo.ItemsSource = worlds;
            WorldCombo.SelectedIndex = worlds.Count > 0 ? 0 : -1;
            WorldCombo.IsEnabled = worlds.Count > 0;
            WorldCombo.PlaceholderText = worlds.Count > 0
                ? "选择世界"
                : "没有可用世界";
            _worldName = worlds.Count > 0 ? worlds[0] : null;
        }
        finally
        {
            _updatingWorld = false;
        }
    }

    private void OnContextStateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnContextStateChanged(sender, e));
            return;
        }

        if (_installing)
            return;

        if (_activated)
            LoadTargets(force: true);
        else
            _targetsDirty = true;
    }

    private void OnFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingFilters || !_filtersLoaded)
            return;

        ReadFilters();
        ClearModSelection();
        _ = SearchAsync(0);
    }

    private void ReadFilters()
    {
        var versionIndex = GameVersionCombo.SelectedIndex;
        _gameVersion = versionIndex > 0 && versionIndex - 1 < _versionOptions.Count
            ? _versionOptions[versionIndex - 1]
            : null;

        _loaderFilter = _kind.SupportsLoader()
            ? LoaderFilterCombo.SelectedIndex switch
            {
                1 => LoaderKind.Fabric,
                2 => LoaderKind.Forge,
                3 => LoaderKind.NeoForge,
                4 => LoaderKind.Quilt,
                _ => null,
            }
            : null;

        var categoryIndex = CategoryCombo.SelectedIndex;
        _selectedCategory = categoryIndex > 0 && categoryIndex - 1 < _categories.Count
            ? _categories[categoryIndex - 1]
            : null;

        _sort = SortCombo.SelectedIndex == 1
            ? ModSort.Downloads
            : ModSort.Default;
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_activated)
            return;

        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        _searchTimer.Stop();
        _ = SearchAsync(0);
    }

    private void OnSearchTimerTick(object? sender, EventArgs e)
    {
        _searchTimer.Stop();
        _ = SearchAsync(0);
    }

    private async Task SearchAsync(int pageIndex)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var token = cts.Token;
        var filter = _sourceFilter;

        if (pageIndex == 0)
            _seenProjects.Clear();

        _searching = true;
        PrevPageButton.IsEnabled = false;
        NextPageButton.IsEnabled = false;
        ShowListLoading();

        try
        {
            List<ModProject> projects;
            var totalCount = 0;

            if (filter is { } source)
            {
                var result = await _context.ModCatalog
                    .SearchAsync(
                        source,
                        _gameVersion,
                        _loaderFilter,
                        CategoryIdFor(source),
                        SearchBox.Text,
                        pageIndex * PageSize,
                        PageSize,
                        _sort,
                        _kind,
                        token)
                    .ConfigureAwait(true);

                if (token.IsCancellationRequested || filter != _sourceFilter)
                    return;

                projects = result.Projects.ToList();
                if (_sort == ModSort.Default)
                    ModRanking.SortDefault(projects, SearchBox.Text);
                totalCount = result.TotalCount;
            }
            else
            {
                var category = _selectedCategory;
                var pending = new List<(Task<ModSearchResult> Task, ModSource Source)>();
                var errors = new List<string>();

                if (category is null || !string.IsNullOrWhiteSpace(category.CurseForgeId))
                {
                    pending.Add((
                        _context.ModCatalog.SearchAsync(
                            ModSource.CurseForge,
                            _gameVersion,
                            _loaderFilter,
                            category?.CurseForgeId,
                            SearchBox.Text,
                            pageIndex * PageSize,
                            PageSize,
                            _sort,
                            _kind,
                            token),
                        ModSource.CurseForge));
                }

                if (_kind.SupportsModrinth() &&
                    (category is null || !string.IsNullOrWhiteSpace(category.ModrinthId)))
                {
                    pending.Add((
                        _context.ModCatalog.SearchAsync(
                            ModSource.Modrinth,
                            _gameVersion,
                            _loaderFilter,
                            category?.ModrinthId,
                            SearchBox.Text,
                            pageIndex * PageSize,
                            PageSize,
                            _sort,
                            _kind,
                            token),
                        ModSource.Modrinth));
                }

                if (pending.Count == 0)
                {
                    ShowListStatus($"当前分类没有可查询的{_kindName}来源。");
                    return;
                }

                var multiSource = pending.Count > 1;
                var combined = new List<ModProject>();
                var partialRendered = false;

                while (pending.Count > 0)
                {
                    var completed = await Task
                        .WhenAny(pending.Select(item => item.Task))
                        .ConfigureAwait(true);
                    var entry = pending.First(item =>
                        ReferenceEquals(item.Task, completed));
                    pending.Remove(entry);

                    try
                    {
                        var result = await completed.ConfigureAwait(true);
                        combined.AddRange(result.Projects);
                        totalCount += result.TotalCount;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{SourceName(entry.Source)}：{ex.Message}");
                    }

                    if (token.IsCancellationRequested || filter != _sourceFilter)
                        return;

                    // 先把已经返回的来源画出来；CurseForge 较慢时不用空白等待。
                    if (multiSource && pageIndex == 0 && !partialRendered && combined.Count > 0)
                    {
                        var partial = BuildMergedPage(
                            combined,
                            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        if (partial.Count > 0)
                        {
                            RenderMods(partial);
                            PageText.Text = "正在加载完整结果…";
                            partialRendered = true;
                        }
                    }
                }

                if (combined.Count == 0 && errors.Count > 0)
                {
                    ShowListStatus($"加载失败：{string.Join("；", errors)}");
                    return;
                }

                if (pageIndex == 0)
                    _seenProjects.Clear();
                projects = BuildMergedPage(combined, _seenProjects);
            }

            if (token.IsCancellationRequested || filter != _sourceFilter)
                return;

            _pageIndex = pageIndex;
            _totalCount = totalCount;
            RenderMods(projects);
            UpdatePager();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
                ShowListStatus($"加载失败：{ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searching = false;
                UpdatePager();
            }
        }
    }

    private string? CategoryIdFor(ModSource source) => source switch
    {
        ModSource.CurseForge => _selectedCategory?.CurseForgeId,
        ModSource.Modrinth => _selectedCategory?.ModrinthId,
        _ => null,
    };

    private static string ProjectKey(ModProject project)
    {
        var name = Regex.Replace(project.Name, @"\([^)]*\)", string.Empty);
        var key = NormalizeCategoryKey(name);
        return key.Length >= 3 ? key : NormalizeCategoryKey(project.Slug);
    }

    private void SortProjects(List<ModProject> projects, string? query)
    {
        if (_sort == ModSort.Default)
        {
            ModRanking.SortDefault(projects, query);
            return;
        }

        projects.Sort(CompareMergedProjects);
    }

    private List<ModProject> BuildMergedPage(
        List<ModProject> combined,
        HashSet<string> seen)
    {
        SortProjects(combined, SearchBox.Text);
        var page = new List<ModProject>(PageSize);
        foreach (var project in combined)
        {
            if (!seen.Add(ProjectKey(project)))
                continue;

            page.Add(project);
            if (page.Count >= PageSize)
                break;
        }

        return page;
    }

    private int CompareMergedProjects(ModProject left, ModProject right) => _sort switch
    {
        ModSort.Updated or ModSort.Newest =>
            (right.UpdatedAt ?? DateTimeOffset.MinValue)
            .CompareTo(left.UpdatedAt ?? DateTimeOffset.MinValue),
        ModSort.Name => string.Compare(
            left.Name,
            right.Name,
            StringComparison.OrdinalIgnoreCase),
        _ => right.DownloadCount.CompareTo(left.DownloadCount),
    };

    private void RenderMods(IReadOnlyList<ModProject> mods)
    {
        ModList.Children.Clear();
        ModLoading.IsActive = false;
        ModLoading.IsVisible = false;

        if (mods.Count == 0)
        {
            ShowListStatus($"没有找到{_kindName}。");
            return;
        }

        ListStatusText.IsVisible = false;

        foreach (var mod in mods)
        {
            var title = new TextBlock
            {
                Text = mod.Name,
                FontSize = 13,
                FontWeight = FontWeight.Medium,
                Foreground = NormalBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var summary = new TextBlock
            {
                Text = mod.Summary,
                FontSize = 10,
                Foreground = HintBrush,
                MaxLines = 2,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0),
            };

            var meta = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Margin = new Thickness(0, 3, 0, 0),
            };
            var downloads = new TextBlock
            {
                Text = $"{mod.Author ?? "未知作者"} · {mod.DownloadCount:N0} 次下载",
                FontSize = 9,
                Foreground = HintBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var source = new TextBlock
            {
                Text = SourceName(mod.Source),
                FontSize = 9,
                Foreground = HintBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            meta.Children.Add(downloads);
            Grid.SetColumn(source, 1);
            meta.Children.Add(source);

            var icon = new AnimatedImage
            {
                Width = 40,
                Height = 40,
                Stretch = Stretch.Uniform,
                IsPlaying = true,
            };
            var iconHost = new Border
            {
                Width = 44,
                Height = 44,
                Background = new SolidColorBrush(Color.Parse("#F7F9FB")),
                BorderBrush = new SolidColorBrush(Color.Parse("#DCE2E9")),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = icon,
            };

            var content = new StackPanel
            {
                Spacing = 0,
                Children = { title, summary, meta },
            };

            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            };
            row.Children.Add(iconHost);
            Grid.SetColumn(content, 1);
            row.Children.Add(content);

            var button = new Button
            {
                Tag = mod,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = row,
            };
            button.Classes.Add("mod-row");

            if (!string.IsNullOrWhiteSpace(mod.IconUrl))
                _ = LoadModIconAsync(mod.IconUrl, icon);
            if (string.Equals(_selectedMod?.Id, mod.Id, StringComparison.OrdinalIgnoreCase))
                button.Classes.Add("selected");
            button.Click += OnModClick;
            ModList.Children.Add(button);
        }
    }

    private async Task LoadModIconAsync(string url, AnimatedImage target)
    {
        try
        {
            var bitmap = await _context.ModIcons.LoadAsync(url).ConfigureAwait(true);
            if (bitmap is not null && Dispatcher.UIThread.CheckAccess())
                target.Source = bitmap;
        }
        catch
        {
            // 图标只是装饰，失败时保留空占位。
        }
    }

    private void ShowListLoading()
    {
        ModList.Children.Clear();
        ListStatusText.IsVisible = false;
        ModLoading.IsVisible = true;
        ModLoading.IsActive = true;
        ModLoading.Restart();
        UpdatePager();
    }

    private void ShowListStatus(string message)
    {
        ModList.Children.Clear();
        ModLoading.IsActive = false;
        ModLoading.IsVisible = false;
        ListStatusText.Text = message;
        ListStatusText.IsVisible = true;
        UpdatePager();
    }

    private void UpdatePager()
    {
        if (_searching)
            return;

        var pages = _totalCount > 0
            ? Math.Max(1, (_totalCount + PageSize - 1) / PageSize)
            : 0;
        var cap = _sourceFilter == ModSource.CurseForge && _totalCount >= 10000
            ? "（CurseForge 上限 10000 条）"
            : string.Empty;
        PageText.Text = pages > 0
            ? $"第 {_pageIndex + 1} / {pages} 页{cap}"
            : string.Empty;
        PrevPageButton.IsEnabled = _pageIndex > 0;
        NextPageButton.IsEnabled = _totalCount > 0 && (_pageIndex + 1) * PageSize < _totalCount;
    }

    private void OnPrevPageClick(object? sender, RoutedEventArgs e)
    {
        if (_pageIndex <= 0 || _searching)
            return;

        _ = SearchAsync(_pageIndex - 1);
    }

    private void OnNextPageClick(object? sender, RoutedEventArgs e)
    {
        if (_searching || (_pageIndex + 1) * PageSize >= _totalCount)
            return;

        _ = SearchAsync(_pageIndex + 1);
    }

    private async void OnModClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModProject mod })
            return;

        _selectedMod = mod;

        foreach (var row in ModList.Children.OfType<Button>())
        {
            if (row.Tag is ModProject item &&
                string.Equals(item.Id, mod.Id, StringComparison.OrdinalIgnoreCase))
            {
                row.Classes.Add("selected");
            }
            else
            {
                row.Classes.Remove("selected");
            }
        }

        ShowModDetails(mod);
        await LoadFilesAsync(reset: true);
    }

    private void ShowModDetails(ModProject mod)
    {
        ModTitle.Text = mod.Name;
        ModMetaText.Text =
            $"{SourceName(mod.Source)} · {mod.Author ?? "未知作者"} · " +
            $"{mod.DownloadCount:N0} 次下载" +
            (mod.UpdatedAt is { } modified
                ? $" · 更新于 {modified.ToLocalTime():yyyy-MM-dd}"
                : string.Empty);
        ModSummaryText.Text = string.IsNullOrWhiteSpace(mod.Summary)
            ? "暂无简介。"
            : mod.Summary;

        FileList.Children.Clear();
        _fileRows.Clear();
        _fileGroupViews.Clear();
        _loadedFiles.Clear();
        _expandedFileGroups.Clear();
        _fileVersionFilter = null;
        _fileLoaderFilter = null;
        _fileReleaseFilter = null;
        _updatingFileFilters = true;
        try
        {
            FileVersionCombo.ItemsSource = null;
            FileLoaderCombo.ItemsSource = null;
            FileReleaseCombo.ItemsSource = null;
        }
        finally
        {
            _updatingFileFilters = false;
        }

        _selectedFile = null;
        _filesLoaded = 0;
        _filesTotal = 0;
        FileStatusText.Text = "正在加载文件…";
        FileStatusText.Foreground = HintBrush;
        FileStatusText.IsVisible = true;
        CompatibilityText.IsVisible = false;
        UpdateInstallButtonText();
    }

    private async Task LoadFilesAsync(bool reset)
    {
        if (_selectedMod is not { } mod)
            return;

        _filesCts?.Cancel();
        _filesCts?.Dispose();
        var cts = new CancellationTokenSource();
        _filesCts = cts;
        var token = cts.Token;

        if (reset)
        {
            FileList.Children.Clear();
            _fileRows.Clear();
            _fileGroupViews.Clear();
            _loadedFiles.Clear();
            _expandedFileGroups.Clear();
            _fileVersionFilter = null;
            _fileLoaderFilter = null;
            _fileReleaseFilter = null;
            _updatingFileFilters = true;
            try
            {
                FileVersionCombo.ItemsSource = null;
                FileLoaderCombo.ItemsSource = null;
                FileReleaseCombo.ItemsSource = null;
            }
            finally
            {
                _updatingFileFilters = false;
            }

            _selectedFile = null;
            _filesLoaded = 0;
            _filesTotal = 0;
            FileStatusText.Text = "正在加载文件…";
            FileStatusText.Foreground = HintBrush;
            FileStatusText.IsVisible = true;
        }

        _loadingFiles = true;
        UpdateInstallButtonText();

        var source = mod.Source;

        try
        {
            var page = await _context.ModCatalog
                .GetFilesAsync(
                    source,
                    mod.Id,
                    _gameVersion,
                    _loaderFilter,
                    _filesLoaded,
                    FilePageSize,
                    token)
                .ConfigureAwait(true);

            if (token.IsCancellationRequested)
                return;

            _filesTotal = page.TotalCount;
            _loadedFiles.AddRange(page.Files);
            _filesLoaded = _loadedFiles.Count;

            // 自动读完剩余分页，不提供“加载更多”按钮。
            while (_filesLoaded < _filesTotal && !token.IsCancellationRequested)
            {
                var before = _loadedFiles.Count;
                var next = await _context.ModCatalog
                    .GetFilesAsync(
                        source,
                        mod.Id,
                        _gameVersion,
                        _loaderFilter,
                        _filesLoaded,
                        FilePageSize,
                        token)
                    .ConfigureAwait(true);
                if (next.Files.Count == 0)
                    break;

                _filesTotal = next.TotalCount;
                _loadedFiles.AddRange(next.Files);
                _filesLoaded = _loadedFiles.Count;
                if (_loadedFiles.Count == before)
                    break;
            }

            RefreshFileFilterOptions(resetToTarget: reset);

            var visibleFiles = GetVisibleFiles();
            if (reset && _selectedFile is null)
            {
                _selectedFile = ChoosePreferredFile(visibleFiles);
            }
            else if (_selectedFile is not null &&
                     !visibleFiles.Any(file => string.Equals(
                         file.Id,
                         _selectedFile.Id,
                         StringComparison.OrdinalIgnoreCase)))
            {
                _selectedFile = ChoosePreferredFile(visibleFiles);
            }

            RenderFileGroups(reset, token);
            UpdateFileStatus();
            UpdateInstallButtonText();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                FileStatusText.Text = $"加载文件失败：{ex.Message}";
                FileStatusText.Foreground = ErrorBrush;
                FileStatusText.IsVisible = true;
            }
        }
        finally
        {
            if (ReferenceEquals(_filesCts, cts))
            {
                _loadingFiles = false;
                UpdateInstallButtonText();
            }
        }
    }

    private List<ModFile> GetVisibleFiles()
    {
        if (_fileVersionFilter is null && _fileLoaderFilter is null)
            return _loadedFiles;

        return _loadedFiles.Where(MatchesFileFilters).ToList();
    }

    private bool MatchesFileFilters(ModFile file)
    {
        if (_fileVersionFilter is { } version &&
            !FileGameVersions(file).Any(value => string.Equals(
                FileGroupKey(value),
                version,
                StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (_fileLoaderFilter is { } loader &&
            !file.Loaders.Any(value => string.Equals(
                LoaderKindInfo.NormalizeToken(value),
                loader,
                StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (_fileReleaseFilter is { } releaseType &&
            file.ReleaseType != releaseType)
        {
            return false;
        }

        return true;
    }

    private ModFile? ChoosePreferredFile(IReadOnlyList<ModFile> files)
    {
        if (files.Count == 0)
            return null;

        IReadOnlyList<ModFile> candidates = files;
        if (_kind is not ContentKind.Mod and not ContentKind.Modpack &&
            _target?.BaseVersion is { } targetVersion)
        {
            var matching = files
                .Where(file =>
                    file.GameVersions.Count == 0 ||
                    file.GameVersions.Any(version => string.Equals(
                        version,
                        targetVersion,
                        StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (matching.Count > 0)
                candidates = matching;
        }

        return candidates.FirstOrDefault(file =>
                   file.ReleaseType == 1 && IsFileCompatible(file))
               ?? candidates.FirstOrDefault(IsFileCompatible)
               ?? candidates.FirstOrDefault(file => file.ReleaseType == 1)
               ?? candidates[0];
    }

    private void UpdateFileStatus()
    {
        if (_filesTotal <= 0)
        {
            FileStatusText.Text = "没有适配当前筛选条件的文件。";
        }
        else
        {
            var parts = new List<string> { $"共 {_filesTotal} 个文件" };
            if (_filesLoaded < _filesTotal)
                parts.Add($"已加载 {_filesLoaded} 个");
            if (_fileVersionFilter is not null ||
                _fileLoaderFilter is not null ||
                _fileReleaseFilter is not null)
            {
                parts.Add($"筛选出 {GetVisibleFiles().Count} 个");
            }
            FileStatusText.Text = string.Join(" · ", parts);
        }

        FileStatusText.Foreground = HintBrush;
        FileStatusText.IsVisible = true;
    }

    private void RefreshFileFilterOptions(bool resetToTarget)
    {
        var versions = new SortedSet<string>(
            Comparer<string>.Create(CompareFileGroups));
        foreach (var file in _loadedFiles)
        {
            foreach (var version in FileGameVersions(file))
                versions.Add(FileGroupKey(version));
        }

        var loaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in _loadedFiles)
        {
            foreach (var loader in file.Loaders)
            {
                if (!string.IsNullOrWhiteSpace(loader))
                    loaders.Add(LoaderKindInfo.NormalizeToken(loader));
            }
        }

        var loaderItems = loaders
            .OrderBy(LoaderRank)
            .ThenBy(loader => loader, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var desiredVersion = resetToTarget ? null : _fileVersionFilter;
        var desiredLoader = resetToTarget ? null : _fileLoaderFilter;

        var versionItems = new List<string> { "全部版本" };
        versionItems.AddRange(versions);

        var allLoaderItems = new List<string> { "全部加载器" };
        allLoaderItems.AddRange(loaderItems);

        var releaseItems = new List<string> { "全部类型", "正式版", "测试版", "Alpha" };
        var releaseIndex = resetToTarget
            ? 0
            : _fileReleaseFilter switch
            {
                1 => 1,
                2 => 2,
                3 => 3,
                _ => 0,
            };

        _updatingFileFilters = true;
        try
        {
            FileVersionCombo.ItemsSource = versionItems;
            FileLoaderCombo.ItemsSource = allLoaderItems;
            FileReleaseCombo.ItemsSource = releaseItems;
            FileReleaseCombo.SelectedIndex = releaseIndex;

            var versionIndex = 0;
            if (!string.IsNullOrWhiteSpace(desiredVersion))
            {
                var found = versionItems.FindIndex(item => string.Equals(
                    item,
                    desiredVersion,
                    StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                    versionIndex = found;
            }

            var loaderIndex = 0;
            if (!string.IsNullOrWhiteSpace(desiredLoader))
            {
                var found = allLoaderItems.FindIndex(item => string.Equals(
                    item,
                    desiredLoader,
                    StringComparison.OrdinalIgnoreCase));
                if (found >= 0)
                    loaderIndex = found;
            }

            FileVersionCombo.SelectedIndex = versionIndex;
            FileLoaderCombo.SelectedIndex = loaderIndex;
        }
        finally
        {
            _updatingFileFilters = false;
        }

        _fileVersionFilter = FileVersionCombo.SelectedIndex > 0
            ? FileVersionCombo.SelectedItem as string
            : null;
        _fileLoaderFilter = FileLoaderCombo.SelectedIndex > 0
            ? FileLoaderCombo.SelectedItem as string
            : null;
        _fileReleaseFilter = FileReleaseCombo.SelectedIndex switch
        {
            1 => 1,
            2 => 2,
            3 => 3,
            _ => null,
        };
    }

    private static int LoaderRank(string loader) => loader switch
    {
        "Fabric" => 0,
        "Forge" => 1,
        "NeoForge" => 2,
        "Quilt" => 3,
        _ => 4,
    };

    private static string ReleaseFilterLabel(int releaseType) => releaseType switch
    {
        1 => "正式版",
        2 => "测试版",
        3 => "Alpha",
        _ => "全部类型",
    };

    private void OnFileFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingFileFilters)
            return;

        _fileVersionFilter = FileVersionCombo.SelectedIndex > 0
            ? FileVersionCombo.SelectedItem as string
            : null;
        _fileLoaderFilter = FileLoaderCombo.SelectedIndex > 0
            ? FileLoaderCombo.SelectedItem as string
            : null;
        _fileReleaseFilter = FileReleaseCombo.SelectedIndex switch
        {
            1 => 1,
            2 => 2,
            3 => 3,
            _ => null,
        };

        var visibleFiles = GetVisibleFiles();
        if (_selectedFile is null ||
            !visibleFiles.Any(file => string.Equals(
                file.Id,
                _selectedFile.Id,
                StringComparison.OrdinalIgnoreCase)))
        {
            _selectedFile = ChoosePreferredFile(visibleFiles);
        }

        _expandedFileGroups.Clear();
        if (_fileVersionFilter is not null)
            _expandedFileGroups.Add(_fileVersionFilter);

        RenderFileGroups(reset: false, CancellationToken.None);
        UpdateFileStatus();
        UpdateInstallButtonText();
    }

    private void ResetFileFilters()
    {
        _updatingFileFilters = true;
        try
        {
            FileVersionCombo.SelectedIndex = 0;
            FileLoaderCombo.SelectedIndex = 0;
            FileReleaseCombo.SelectedIndex = 0;
        }
        finally
        {
            _updatingFileFilters = false;
        }

        _fileVersionFilter = null;
        _fileLoaderFilter = null;
        _fileReleaseFilter = null;
        _selectedFile = ChoosePreferredFile(GetVisibleFiles());
        _expandedFileGroups.Clear();
        RenderFileGroups(reset: false, CancellationToken.None);
        UpdateFileStatus();
        UpdateInstallButtonText();
    }

    private void AddFileFilterEmpty()
    {
        var version = _fileVersionFilter is null
            ? null
            : FileGroupLabel(_fileVersionFilter);
        var loader = _fileLoaderFilter;
        var release = _fileReleaseFilter is { } releaseType
            ? ReleaseFilterLabel(releaseType)
            : null;

        var filters = new List<string>();
        if (release is not null)
            filters.Add(release);
        if (loader is not null)
            filters.Add(loader);
        if (version is not null)
            filters.Add(version);
        var target = filters.Count > 0 ? string.Join(" · ", filters) : null;
        var message = target is not null
            ? $"该{_kindName}没有 {target} 的文件。"
            : "当前没有可显示的文件。";

        var content = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(4, 12, 4, 4),
        };
        content.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 11,
            Foreground = HintBrush,
            TextWrapping = TextWrapping.Wrap,
        });

        if (_fileVersionFilter is not null ||
            _fileLoaderFilter is not null ||
            _fileReleaseFilter is not null)
        {
            var reset = new Button
            {
                Content = "显示全部文件",
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            reset.Classes.Add("dialog-button");
            reset.Click += (_, _) => ResetFileFilters();
            content.Children.Add(reset);
        }

        FileList.Children.Add(content);
    }

    private void RenderFileGroups(bool reset, CancellationToken token)
    {
        FileList.Children.Clear();
        _fileRows.Clear();
        _fileGroupViews.Clear();

        if (_loadedFiles.Count == 0)
            return;

        var visibleFiles = GetVisibleFiles();
        if (visibleFiles.Count == 0)
        {
            AddFileFilterEmpty();
            return;
        }

        var groups = BuildFileGroups(visibleFiles, _fileVersionFilter);
        if (groups.Count == 0)
        {
            AddFileFilterEmpty();
            return;
        }

        if (reset)
        {
            _expandedFileGroups.Clear();
            _expandedFileGroups.Add(PreferredFileGroup(groups.Keys) ?? groups.Keys.First());
        }

        if (_fileVersionFilter is { } versionFilter &&
            groups.ContainsKey(versionFilter))
        {
            _expandedFileGroups.Add(versionFilter);
        }
        else if (_expandedFileGroups.Count == 0)
        {
            _expandedFileGroups.Add(groups.Keys.First());
        }

        if (_selectedFile is { } selected)
        {
            var selectedGroup = groups.FirstOrDefault(pair =>
                pair.Value.Any(file => string.Equals(
                    file.Id,
                    selected.Id,
                    StringComparison.OrdinalIgnoreCase)));
            if (!string.IsNullOrEmpty(selectedGroup.Key))
                _expandedFileGroups.Add(selectedGroup.Key);
        }

        if (!_expandedFileGroups.Any(groups.ContainsKey))
            _expandedFileGroups.Add(groups.Keys.First());

        foreach (var group in groups)
        {
            if (token.IsCancellationRequested)
                return;
            AddFileGroup(group.Key, group.Value, token);
        }
    }

    private void AddFileGroup(string group, IReadOnlyList<ModFile> files, CancellationToken token)
    {
        var expanded = _expandedFileGroups.Contains(group);
        var content = new StackPanel
        {
            Spacing = 0,
            IsVisible = expanded,
        };
        var rotate = new RotateTransform(expanded ? 90 : 0);
        var chevron = new Border
        {
            Width = 12,
            Height = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = rotate,
            Child = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 4 1 L 8 6 L 4 11"),
                Stroke = HintBrush,
                StrokeThickness = 1.5,
                Width = 12,
                Height = 12,
                Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = FileGroupLabel(group),
                            FontSize = 11,
                            FontWeight = FontWeight.Medium,
                            Foreground = NormalBrush,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                        new TextBlock
                        {
                            Text = $"{files.Count} 个文件",
                            FontSize = 9,
                            Foreground = HintBrush,
                            Margin = new Thickness(6, 1, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    },
                },
            },
        };
        Grid.SetColumn(chevron, 1);
        headerGrid.Children.Add(chevron);

        var view = new FileGroupView
        {
            Group = group,
            Files = files,
            Content = content,
            Chevron = rotate,
            Rows = [],
        };
        _fileGroupViews[group] = view;

        var header = new Button
        {
            Content = headerGrid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        header.Classes.Add("file-group-header");
        header.Click += (_, _) =>
        {
            var nowExpanded = !content.IsVisible;
            content.IsVisible = nowExpanded;
            if (nowExpanded)
            {
                _expandedFileGroups.Add(group);
                RenderGroupRows(view, CancellationToken.None);
            }
            else
            {
                _expandedFileGroups.Remove(group);
                ClearGroupRows(view);
            }

            rotate.Angle = nowExpanded ? 90 : 0;
        };

        FileList.Children.Add(header);
        FileList.Children.Add(content);

        if (expanded)
            RenderGroupRows(view, token);
    }

    private void RenderGroupRows(FileGroupView view, CancellationToken token)
    {
        ClearGroupRows(view);
        foreach (var file in view.Files)
        {
            if (token.IsCancellationRequested)
                return;

            var row = AddFileRow(file, view.Content);
            view.Rows.Add(row);
        }
    }

    private void ClearGroupRows(FileGroupView view)
    {
        foreach (var row in view.Rows)
            _fileRows.Remove(row);

        view.Rows.Clear();
        view.Content.Children.Clear();
    }

    private Button AddFileRow(ModFile file, Panel host)
    {
        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(file.DisplayName)
                ? file.FileName
                : file.DisplayName,
            FontSize = 12,
            Foreground = NormalBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var titleRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        titleRow.Children.Add(title);
        var badge = CreateReleaseBadge(file);
        Grid.SetColumn(badge, 1);
        titleRow.Children.Add(badge);

        var versions = new TextBlock
        {
            Text = $"{FormatGameVersions(file)} · {FormatLoaders(file)}",
            FontSize = 10,
            Foreground = NormalBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 0),
        };
        var meta = new TextBlock
        {
            Text = $"{FormatDate(file.Date)} · {ByteFormatter.Format(file.Length)}",
            FontSize = 9,
            Foreground = HintBrush,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var button = new Button
        {
            Tag = file,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Spacing = 0,
                Children = { titleRow, versions, meta },
            },
        };
        button.Classes.Add("file-row");
        if (string.Equals(_selectedFile?.Id, file.Id, StringComparison.OrdinalIgnoreCase))
            button.Classes.Add("selected");
        button.Click += OnFileClick;
        host.Children.Add(button);
        _fileRows.Add(button);
        return button;
    }

    private static Border CreateReleaseBadge(ModFile file)
    {
        var brush = file.ReleaseType switch
        {
            1 => ReleaseBrush,
            2 => BetaBrush,
            3 => AlphaBrush,
            _ => UnknownReleaseBrush,
        };

        return new Border
        {
            Background = brush,
            Padding = new Thickness(5, 1),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = file.ReleaseLabel,
                FontSize = 9,
                Foreground = Brushes.White,
            },
        };
    }

    private static SortedDictionary<string, List<ModFile>> BuildFileGroups(
        IEnumerable<ModFile> files,
        string? versionFilter)
    {
        var groups = new SortedDictionary<string, List<ModFile>>(
            Comparer<string>.Create(CompareFileGroups));
        var seen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var keys = FileGameVersions(file)
                .Select(FileGroupKey)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (versionFilter is not null)
            {
                keys = keys
                    .Where(key => string.Equals(
                        key,
                        versionFilter,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            if (keys.Count == 0)
            {
                if (versionFilter is not null)
                    continue;
                keys.Add("其他");
            }

            foreach (var key in keys)
            {
                if (!groups.TryGetValue(key, out var list))
                {
                    list = [];
                    groups[key] = list;
                    seen[key] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                if (!seen[key].Add(file.Id))
                    continue;
                list.Add(file);
            }
        }

        foreach (var list in groups.Values)
        {
            list.Sort((left, right) =>
                (right.Date ?? DateTimeOffset.MinValue)
                .CompareTo(left.Date ?? DateTimeOffset.MinValue));
        }

        return groups;
    }

    private string? PreferredFileGroup(IEnumerable<string> groups)
    {
        var version = _gameVersion;
        if (string.IsNullOrWhiteSpace(version) && _target?.BaseVersion is { } targetVersion)
            version = targetVersion;
        if (string.IsNullOrWhiteSpace(version))
            return null;

        var key = FileGroupKey(version);
        return groups.FirstOrDefault(group =>
            string.Equals(group, key, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> FileGameVersions(ModFile file) =>
        file.GameVersions.Where(IsGameVersionToken);

    private static bool IsGameVersionToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            LoaderNames.Contains(value) ||
            value.Equals("Client", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Server", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("Both", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Regex.IsMatch(value, @"^\d+(\.\d+)+$") ||
            Regex.IsMatch(value, @"^\d{2}w\d{2}[a-z]$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(value, @"^\d+(\.\d+)+-(pre|rc)-?\d*$", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(value, @"^[ab]\d+(\.\d+)+$", RegexOptions.IgnoreCase))
        {
            return true;
        }

        return value.StartsWith("alpha", StringComparison.OrdinalIgnoreCase) ||
               value.StartsWith("beta", StringComparison.OrdinalIgnoreCase) ||
               value.Contains("snapshot", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatGameVersions(ModFile file)
    {
        var versions = FileGameVersions(file)
            .Where(version => !string.IsNullOrWhiteSpace(version))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(VersionSortKey)
            .ThenByDescending(version => version, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (versions.Count == 0)
            return "版本未知";

        var shown = string.Join(" / ", versions.Take(3));
        return versions.Count > 3 ? $"{shown} 等 {versions.Count} 个" : shown;
    }

    private static Version VersionSortKey(string version) =>
        Version.TryParse(version, out var parsed) ? parsed : new Version(0, 0);

    private static string FormatLoaders(ModFile file)
    {
        var loaders = file.Loaders
            .Where(loader => !string.IsNullOrWhiteSpace(loader))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(LoaderKindInfo.NormalizeToken)
            .ToList();
        return loaders.Count == 0 ? "通用" : string.Join(" / ", loaders);
    }

    private static string FileGroupLabel(string group) => group switch
    {
        "快照" => "快照",
        "旧版本" => "旧版本",
        "其他" => "其他版本",
        _ => "Minecraft " + group,
    };

    private static int FileGroupRank(string group) => group switch
    {
        "快照" => 1,
        "旧版本" => 2,
        "其他" => 3,
        _ => 0,
    };

    private static int CompareFileGroups(string left, string right)
    {
        var rank = FileGroupRank(left).CompareTo(FileGroupRank(right));
        if (rank != 0)
            return rank;

        if (FileGroupRank(left) == 0 &&
            Version.TryParse(left, out var leftVersion) &&
            Version.TryParse(right, out var rightVersion))
        {
            var comparison = rightVersion.CompareTo(leftVersion);
            if (comparison != 0)
                return comparison;
        }

        return string.Compare(right, left, StringComparison.OrdinalIgnoreCase);
    }

    private static string FileGroupKey(string version)
    {
        var value = version.Trim();
        if (value.Length == 0)
            return "其他";

        if (value.Contains("snapshot", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("-pre", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("-rc", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(value, @"^\d{2}w\d{2}[a-z]$", RegexOptions.IgnoreCase))
        {
            return "快照";
        }

        if (value.StartsWith("alpha", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("beta", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(value, @"^[ab]\d", RegexOptions.IgnoreCase))
        {
            return "旧版本";
        }

        var parts = value.Split('.');
        if (parts.Length >= 2 &&
            int.TryParse(parts[0], out _) &&
            int.TryParse(parts[1], out _))
        {
            return parts[0] + "." + parts[1];
        }

        return "其他";
    }

    private void OnFileClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModFile file })
            return;

        SelectFile(file);
    }

    private void SelectFile(ModFile file)
    {
        _selectedFile = file;

        foreach (var row in _fileRows)
        {
            if (row.Tag is ModFile item &&
                string.Equals(item.Id, file.Id, StringComparison.OrdinalIgnoreCase))
            {
                row.Classes.Add("selected");
            }
            else
            {
                row.Classes.Remove("selected");
            }
        }

        UpdateInstallButtonText();
    }

    private bool IsFileCompatible(ModFile file)
    {
        if (_kind is ContentKind.Modpack or ContentKind.ResourcePack or
            ContentKind.Shader or ContentKind.DataPack or ContentKind.World)
        {
            return _kind switch
            {
                ContentKind.Modpack => _selectedFile is not null,
                ContentKind.DataPack => _target is not null &&
                                        !string.IsNullOrWhiteSpace(_worldName),
                _ => _target is not null,
            };
        }

        if (_target is not { } target || string.IsNullOrWhiteSpace(target.BaseVersion))
            return true;

        if (file.GameVersions.Count == 0)
            return true;

        if (!file.GameVersions.Any(version =>
                string.Equals(version, target.BaseVersion, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (target.Loader == LoaderKind.Vanilla)
            return false;
        var loaderName = target.Loader.DisplayName();

        var candidates = file.Loaders.Count > 0
            ? file.Loaders
            : file.GameVersions.Where(version =>
                    version is "Fabric" or "Forge" or "NeoForge" or "Quilt")
                .ToList();

        if (candidates.Count == 0)
            return true;

        if (candidates.Any(loader =>
                string.Equals(loader, loaderName, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // Quilt 可以加载 Fabric 的 Mod。
        return target.Loader == LoaderKind.Quilt &&
               candidates.Any(loader =>
                   string.Equals(loader, "Fabric", StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateInstallButtonText()
    {
        if (_kind == ContentKind.Modpack)
        {
            var folder = _context.SelectedFolder;
            InstallButtonText.Text = folder is not null
                ? $"安装为新实例 · {folder.Name}"
                : "安装为新实例";
            InstallButton.IsEnabled = !_installing &&
                                      !_loadingFiles &&
                                      _selectedFile is not null &&
                                      folder is not null;
            CompatibilityText.IsVisible = false;
            return;
        }

        InstallButtonText.Text = _kind == ContentKind.DataPack && _worldName is not null
            ? $"安装到 {_worldName}"
            : _target is not null
                ? $"安装到 {_target.FolderName}"
                : $"安装到{_kindName}文件夹";

        var compatible = _selectedFile is not null &&
                         _target is not null &&
                         IsFileCompatible(_selectedFile);
        InstallButton.IsEnabled = !_installing && !_loadingFiles && compatible;

        if (_selectedFile is null)
        {
            CompatibilityText.IsVisible = false;
            return;
        }

        if (_target is null)
        {
            CompatibilityText.Text = $"没有可安装{_kindName}的实例，请先在主页创建游戏实例。";
            CompatibilityText.IsVisible = true;
        }
        else if (_kind == ContentKind.DataPack && string.IsNullOrWhiteSpace(_worldName))
        {
            CompatibilityText.Text = "当前实例没有可用的世界，请先在游戏中创建世界。";
            CompatibilityText.IsVisible = true;
        }
        else if (!compatible)
        {
            CompatibilityText.Text = "该文件不兼容当前实例的版本或加载器。";
            CompatibilityText.IsVisible = true;
        }
        else
        {
            CompatibilityText.IsVisible = false;
        }
    }

    private void ClearModSelection()
    {
        _searchCts?.Cancel();
        _filesCts?.Cancel();
        _filesCts?.Dispose();
        _filesCts = null;
        _selectedMod = null;
        _selectedFile = null;
        _loadedFiles.Clear();
        _fileRows.Clear();
        _fileGroupViews.Clear();
        _expandedFileGroups.Clear();
        _fileVersionFilter = null;
        _fileLoaderFilter = null;
        _fileReleaseFilter = null;
        _updatingFileFilters = true;
        try
        {
            FileVersionCombo.ItemsSource = null;
            FileLoaderCombo.ItemsSource = null;
            FileReleaseCombo.ItemsSource = null;
        }
        finally
        {
            _updatingFileFilters = false;
        }

        ModTitle.Text = $"选择一个{_kindName}";
        ModMetaText.Text = string.Empty;
        ModSummaryText.Text = string.Empty;
        ModList.Children.Clear();
        FileList.Children.Clear();
        FileStatusText.IsVisible = false;
        CompatibilityText.IsVisible = false;
        InstallProgressPanel.IsVisible = false;
        InstallResultText.IsVisible = false;
        _pageIndex = 0;
        _totalCount = 0;
        UpdatePager();
        UpdateInstallButtonText();
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (_installing ||
            _selectedFile is not { } file ||
            !IsFileCompatible(file))
        {
            return;
        }

        var target = _target;
        if (_kind != ContentKind.Modpack && target is null)
            return;

        _installing = true;
        _installCts = new CancellationTokenSource();
        SetBusy(true);
        InstallProgressPanel.IsVisible = true;
        InstallResultText.IsVisible = false;
        InstallProgressBar.Value = 0;
        InstallStatusText.Text = "准备安装…";
        CancelInstallButton.IsEnabled = true;
        UpdateInstallButtonText();

        var progress = new Progress<InstallProgress>(OnInstallProgress);

        try
        {
            if (_kind == ContentKind.Modpack)
            {
                var folder = _context.SelectedFolder
                    ?? throw new InstallException("没有可用的游戏文件夹。");
                var instanceName = _context.Installer.GetAvailableInstanceName(
                    folder,
                    PathUtility.SanitizeFileName(_selectedMod?.Name ?? string.Empty, "整合包"));
                var packResult = await _context.Modpacks
                    .InstallAsync(
                        folder,
                        _selectedMod!,
                        file,
                        instanceName,
                        MirrorResolver.Parse(_context.Settings.Get().Mirror),
                        progress,
                        _installCts.Token)
                    .ConfigureAwait(true);

                InstallStatusText.Text = "整合包安装完成。";
                StatusText.ShowResult(InstallResultText, $"已创建实例：{packResult.Instance.InstanceName}", isError: false);
            }
            else
            {
                var result = await _context.Mods
                    .InstallAsync(
                        target!,
                        file,
                        progress,
                        _installCts.Token,
                        _kind,
                        _worldName)
                    .ConfigureAwait(true);

                InstallStatusText.Text = result.AlreadyInstalled
                    ? "文件已存在，无需重复下载。"
                    : "安装完成。";
                StatusText.ShowResult(InstallResultText, result.AlreadyInstalled
                        ? $"已存在：{result.FilePath}"
                        : $"已安装：{result.FilePath}", isError: false);
            }
        }
        catch (OperationCanceledException)
        {
            InstallStatusText.Text = "安装已取消。";
            StatusText.ShowResult(InstallResultText, "安装已取消。", isError: false);
        }
        catch (Exception ex)
        {
            InstallStatusText.Text = "安装失败。";
            StatusText.ShowResult(InstallResultText, $"安装失败：{ex.Message}", isError: true);
        }
        finally
        {
            _installing = false;
            _installCts?.Dispose();
            _installCts = null;
            SetBusy(false);
            InstallProgressPanel.IsVisible = false;
            UpdateInstallButtonText();
        }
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
    }

    private void OnCancelInstallClick(object? sender, RoutedEventArgs e)
    {
        CancelInstallButton.IsEnabled = false;
        _installCts?.Cancel();
    }

    private void SetBusy(bool busy)
    {
        SearchBox.IsEnabled = !busy;
        GameVersionCombo.IsEnabled = !busy;
        LoaderFilterCombo.IsEnabled = !busy;
        CategoryCombo.IsEnabled = !busy;
        SortCombo.IsEnabled = !busy;
        TargetCombo.IsEnabled = !busy && _targets.Count > 0;
        ModList.IsEnabled = !busy;
        FileList.IsEnabled = !busy;
        PrevPageButton.IsEnabled = !busy && _pageIndex > 0;
        NextPageButton.IsEnabled = !busy &&
                                   _totalCount > 0 &&
                                   (_pageIndex + 1) * PageSize < _totalCount;
        CancelInstallButton.IsVisible = busy;
        CancelInstallButton.IsEnabled = busy;
        UpdateInstallButtonText();
    }


    private static string SourceName(ModSource source) =>
        source == ModSource.Modrinth ? "Modrinth" : "CurseForge";

    private static string FormatDate(DateTimeOffset? date) =>
        date is { } value ? value.ToLocalTime().ToString("yyyy-MM-dd") : "未知日期";

}
