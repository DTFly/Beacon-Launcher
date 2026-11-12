using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Beacon.App.Services;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Versions;

namespace Beacon.App.Views.Instance;

public partial class InstanceView : UserControl
{
    private static readonly IBrush NormalBrush = new SolidColorBrush(Color.Parse("#8A919C"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#B42318"));

    private readonly LauncherContext _context;
    private IReadOnlyList<GameFolder> _folders = [];
    private IReadOnlyList<VersionSummary> _versions = [];
    private GameFolder? _folder;
    private VersionSummary? _version;
    private bool _busy;
    private bool _initialized;
    private bool _updatingIsolation;

    public InstanceView() : this(new LauncherContext())
    {
    }

    public InstanceView(LauncherContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public event EventHandler? CloseRequested;

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_initialized)
            return;

        _initialized = true;
        await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            LoadFolders();
            if (_folder is not null)
                await LoadVersionsAsync(_folder, _context.GetSavedVersionName(_folder.Id));
        }
        catch (Exception ex)
        {
            SetStatus($"读取实例失败：{ex.Message}", isError: true);
        }
    }

    private void LoadFolders()
    {
        _folders = _context.FolderService.GetFolders();
        _folder = _context.SelectedFolder is { } selected &&
                  _folders.Any(folder => string.Equals(folder.Id, selected.Id, StringComparison.OrdinalIgnoreCase))
            ? _folders.First(folder => string.Equals(folder.Id, selected.Id, StringComparison.OrdinalIgnoreCase))
            : _folders.FirstOrDefault(folder => folder.Exists) ?? _folders.FirstOrDefault();

        RenderFolders();
        UpdateActions();
    }

    private void RenderFolders()
    {
        FolderList.Children.Clear();

        if (_folders.Count == 0)
        {
            FolderList.Children.Add(CreateHint("没有游戏文件夹。"));
            return;
        }

        foreach (var folder in _folders)
        {
            var name = new TextBlock
            {
                Text = DisplayFolderName(folder),
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.Parse("#1F2937")),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var path = new TextBlock
            {
                Text = folder.Exists ? folder.Path : $"{folder.Path}（不可用）",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.Parse(folder.Exists ? "#8A919C" : "#B42318")),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var content = new StackPanel
            {
                Spacing = 1,
                Children = { name, path },
            };

            var button = new Button
            {
                Content = content,
                Tag = folder,
            };
            button.Classes.Add("dialog-row");
            if (folder.Id == _folder?.Id)
                button.Classes.Add("selected");
            button.Click += OnFolderClick;
            FolderList.Children.Add(button);
        }
    }

    private async void OnFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button { Tag: GameFolder folder })
            return;

        _folder = folder;
        RenderFolders();
        var preferred = string.Equals(folder.Id, _context.SelectedFolder?.Id, StringComparison.OrdinalIgnoreCase)
            ? _context.SelectedVersion?.FolderName
            : null;
        await LoadVersionsAsync(folder, preferred ?? _context.GetSavedVersionName(folder.Id));
    }

    private async Task LoadVersionsAsync(GameFolder folder, string? preferredName)
    {
        if (_busy)
            return;

        SetBusy(true);
        SetStatus("正在扫描版本...");
        try
        {
            var result = await _context.ScanVersionsAsync(folder);
            _versions = result.Versions;
            _version = preferredName is null
                ? _versions.FirstOrDefault()
                : _versions.FirstOrDefault(version =>
                      string.Equals(version.FolderName, preferredName, StringComparison.OrdinalIgnoreCase))
                  ?? _versions.FirstOrDefault();

            RenderVersions();
            UpdateActions();

            if (result.Errors.Count > 0)
                SetStatus($"已找到 {_versions.Count} 个版本，{result.Errors.Count} 个读取错误。", isError: true);
            else
                SetStatus($"已找到 {_versions.Count} 个版本。");
        }
        catch (Exception ex)
        {
            _versions = [];
            _version = null;
            RenderVersions();
            SetStatus($"扫描版本失败：{ex.Message}", isError: true);
        }
        finally
        {
            SetBusy(false);
            UpdateActions();
        }
    }

    private void RenderVersions()
    {
        VersionList.Children.Clear();

        if (_versions.Count == 0)
        {
            VersionList.Children.Add(CreateHint("这个文件夹里没有可用版本。"));
            return;
        }

        foreach (var version in _versions)
        {
            var name = new TextBlock
            {
                Text = version.FolderName,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.Parse("#1F2937")),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var detail = new TextBlock
            {
                Text = BuildVersionDetail(version),
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.Parse("#8A919C")),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var content = new StackPanel
            {
                Spacing = 1,
                Children = { name, detail },
            };

            var button = new Button
            {
                Content = content,
                Tag = version,
            };
            button.Classes.Add("dialog-row");
            if (string.Equals(version.FolderName, _version?.FolderName, StringComparison.OrdinalIgnoreCase))
                button.Classes.Add("selected");
            button.Click += OnVersionClick;
            VersionList.Children.Add(button);
        }
    }

    private void OnVersionClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button { Tag: VersionSummary version })
            return;

        _version = version;
        foreach (var button in VersionList.Children.OfType<Button>())
        {
            if (button.Tag is VersionSummary item &&
                string.Equals(item.FolderName, _version.FolderName, StringComparison.OrdinalIgnoreCase))
            {
                button.Classes.Add("selected");
            }
            else
            {
                button.Classes.Remove("selected");
            }
        }

        UpdateActions();
        SetStatus("已选择版本：点击“使用此版本”保存。");
    }

    private async void OnIsolationCheckClick(object? sender, RoutedEventArgs e)
    {
        if (_updatingIsolation || _busy || _folder is null || _version is null)
            return;

        var isolated = IsolationCheck.IsChecked == true;
        var versionName = _version.FolderName;
        try
        {
            _context.Isolation.SetIsolated(_folder.Id, versionName, isolated);
            await LoadVersionsAsync(_folder, versionName);
            SetStatus(isolated
                ? "已开启版本隔离：游戏数据保存在版本目录。"
                : "已关闭版本隔离：游戏数据保存在游戏文件夹根目录。");
        }
        catch (Exception ex)
        {
            SetStatus($"保存版本隔离失败：{ex.Message}", isError: true);
            UpdateActions();
        }
    }

    private async void OnAddFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
            return;

        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null)
                return;

            var results = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择游戏文件夹（.minecraft 所在目录或任意游戏目录）",
                AllowMultiple = false,
            });

            var path = results.Count > 0 ? results[0].TryGetLocalPath() : null;
            if (string.IsNullOrWhiteSpace(path))
                return;

            var added = _context.FolderService.AddCustom(path);
            LoadFolders();
            var folder = _folders.FirstOrDefault(item =>
                string.Equals(item.Id, added.Id, StringComparison.OrdinalIgnoreCase));
            if (folder is not null)
            {
                _folder = folder;
                RenderFolders();
                await LoadVersionsAsync(folder, _context.GetSavedVersionName(folder.Id));
            }

            SetStatus($"已添加文件夹：{added.Name}");
        }
        catch (Exception ex)
        {
            SetStatus($"添加文件夹失败：{ex.Message}", isError: true);
        }
    }

    private async void OnRemoveFolderClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _folder is not { Kind: GameFolderKind.Custom } folder)
            return;

        try
        {
            var removedSelected = string.Equals(_context.SelectedFolder?.Id, folder.Id, StringComparison.OrdinalIgnoreCase);
            _context.FolderService.RemoveCustom(folder.Id);
            SetStatus($"已移除文件夹：{folder.Name}");

            if (removedSelected)
                await _context.InitializeAsync();

            LoadFolders();
            RenderFolders();
            if (_folder is not null)
                await LoadVersionsAsync(_folder, _context.GetSavedVersionName(_folder.Id));
            else
            {
                _versions = [];
                _version = null;
                RenderVersions();
            }

            UpdateActions();
        }
        catch (Exception ex)
        {
            SetStatus($"移除文件夹失败：{ex.Message}", isError: true);
        }
    }

    private async void OnRepairClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _folder is null || _version is null)
            return;

        SetBusy(true);
        SetStatus("正在检查文件...");
        try
        {
            var plan = await Task.Run(() =>
                _context.RepairPlanner.CreatePlan(_folder.Id, _version.FolderName));

            using var httpClient = Downloader.CreateHttpClient();
            var downloader = new Downloader(httpClient, 8);
            var service = new RepairService(_context.RepairPlanner, downloader);
            var progress = new Progress<RepairProgress>(value =>
            {
                var current = string.IsNullOrWhiteSpace(value.CurrentFile)
                    ? string.Empty
                    : $" · {value.CurrentFile}";
                SetStatus(
                    $"{value.Phase} {value.Completed}/{value.Total} · " +
                    $"{FormatBytes(value.BytesPerSecond)}/s{current}");
            });

            var result = await service.RepairAsync(plan, plan.DefaultMirror, progress);
            var message = result.Succeeded
                ? $"修复完成：下载 {result.Downloaded} 个，已有效 {result.Skipped} 个。"
                : $"修复完成，但有 {result.Failed} 个文件失败。";

            SetBusy(false);
            await LoadVersionsAsync(_folder, _version.FolderName);
            SetStatus(message, isError: !result.Succeeded);
        }
        catch (Exception ex)
        {
            SetStatus($"修复失败：{ex.Message}", isError: true);
        }
        finally
        {
            SetBusy(false);
            UpdateActions();
        }
    }

    private void OnUseVersionClick(object? sender, RoutedEventArgs e)
    {
        if (_folder is null || _version is null)
        {
            SetStatus("请先选择文件夹和版本。", isError: true);
            return;
        }

        try
        {
            _context.ApplySelection(_folder, _version);
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            SetStatus($"保存实例失败：{ex.Message}", isError: true);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        AddFolderButton.IsEnabled = !busy;
        RemoveFolderButton.IsEnabled = !busy && _folder is { Kind: GameFolderKind.Custom };
        RepairButton.IsEnabled = !busy && _folder is not null && _version is not null;
        UseVersionButton.IsEnabled = !busy && _folder is not null && _version is not null;
        IsolationCheck.IsEnabled = !busy && _folder is not null && _version is not null;
    }

    private void UpdateActions()
    {
        RemoveFolderButton.IsEnabled = !_busy && _folder is { Kind: GameFolderKind.Custom };
        RepairButton.IsEnabled = !_busy && _folder is not null && _version is not null;
        UseVersionButton.IsEnabled = !_busy && _folder is not null && _version is not null;

        _updatingIsolation = true;
        IsolationCheck.IsChecked = _version?.Isolated ?? false;
        IsolationCheck.IsEnabled = !_busy && _folder is not null && _version is not null;
        _updatingIsolation = false;
    }

    private void SetStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError ? ErrorBrush : NormalBrush;
    }

    private static TextBlock CreateHint(string text) => new()
    {
        Text = text,
        Classes = { "dialog-hint" },
        Margin = new Avalonia.Thickness(10, 12, 0, 0),
    };

    private static string DisplayFolderName(GameFolder folder) => folder.Kind switch
    {
        GameFolderKind.Current => "当前文件夹",
        GameFolderKind.Official => "标准游戏文件夹",
        _ => folder.Name,
    };

    private static string BuildVersionDetail(VersionSummary version)
    {
        var loader = version.Loader == LoaderKind.Vanilla
            ? "原版"
            : version.Loader.ToString();
        if (!string.IsNullOrWhiteSpace(version.LoaderVersion))
            loader += " " + version.LoaderVersion;

        return $"{version.BaseVersion ?? "未知"} · {loader} · Java {version.JavaMajor?.ToString() ?? "?"} · " +
               $"缺失库 {version.MissingLibraries}/{version.ApplicableLibraries}";
    }

    private static string FormatBytes(long bytes)
    {
        const double unit = 1024;
        if (bytes < unit)
            return $"{bytes} B";

        var value = bytes / unit;
        if (value < unit)
            return $"{value:0.0} KB";

        value /= unit;
        return value < unit ? $"{value:0.0} MB" : $"{value / unit:0.00} GB";
    }
}
