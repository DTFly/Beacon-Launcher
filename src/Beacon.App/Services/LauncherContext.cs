using Beacon.Core.Auth;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Launching;
using Beacon.Core.Mods;
using Beacon.App.Services.Icons;
using Beacon.App.Services.Navigation;
using Beacon.App.Services.Tasks;
using Beacon.App.Services.Updates;
using Beacon.Core.Utilities;
using Beacon.Core.Versions;

namespace Beacon.App.Services;

public sealed class LauncherContext
{
    private readonly object _initializationLock = new();
    private Task? _initializationTask;

    public LauncherContext()
    {
        Paths = new BlPaths();
        Paths.EnsureCreated();

        Navigation = new NavigationHistory();
        Tasks = new TaskCenter();

        ConfigService = new ConfigService(Paths);
        FolderService = new GameFolderService(Paths, ConfigService);
        Isolation = new IsolationStore(Paths.IsolationFile);
        Scanner = new VersionScanner(Isolation);
        Accounts = new AccountService(Paths);
        MicrosoftTokens = new MicrosoftTokenStore(Paths);
        MicrosoftAuth = new MicrosoftAuthService();
        Microsoft = new MicrosoftAccountService(Accounts, MicrosoftTokens, MicrosoftAuth);
        Settings = new GlobalSettingsService(ConfigService);
        PlanBuilder = new LaunchPlanBuilder(Paths, FolderService, Scanner, Accounts, ConfigService);
        GameLauncher = new GameLauncher(Paths);
        RepairPlanner = new RepairPlanner(FolderService, Scanner, ConfigService);

        Http = HttpClients.CreateDownloadClient();
        FileDownloader = new Downloader(Http, maxConcurrency: 16);
        Repair = new RepairService(RepairPlanner, FileDownloader);
        Installer = new GameInstallService(
            Paths,
            Http,
            FileDownloader,
            FolderService,
            ConfigService);
        Instances = new InstanceManager(Paths, ConfigService);

        // Mod 元数据是小型 JSON 请求，使用独立 API 客户端，避免下载器的大文件连接参数拖慢首屏。
        // 开启自动解压后，CurseForge 搜索页的实际传输通常只有几十 KB。
        ModHttp = HttpClients.CreateApiClient();
        ModCatalog = new ModCatalog(ModHttp, Paths.ModCacheDirectory);
        Translations = new ModTranslationClient(ModHttp);
        Mods = new ModInstallService(ModCatalog, FileDownloader);
        Modpacks = new ModpackInstallService(
            ModCatalog,
            FileDownloader,
            Installer,
            Paths.TempDirectory);
        ContentIcons = new ContentIconLoader(ModHttp, Paths.ContentIconCacheDirectory);

        Updates = new UpdateCoordinator(this);
    }

    public BlPaths Paths { get; }
    public NavigationHistory Navigation { get; }
    public TaskCenter Tasks { get; }
    public ConfigService ConfigService { get; }
    public GameFolderService FolderService { get; }
    public IsolationStore Isolation { get; }
    public VersionScanner Scanner { get; }
    public AccountService Accounts { get; }
    public MicrosoftTokenStore MicrosoftTokens { get; }
    public MicrosoftAuthService MicrosoftAuth { get; }
    public MicrosoftAccountService Microsoft { get; }
    public GlobalSettingsService Settings { get; }
    public LaunchPlanBuilder PlanBuilder { get; }
    public GameLauncher GameLauncher { get; }
    public RepairPlanner RepairPlanner { get; }
    public HttpClient Http { get; }
    public Downloader FileDownloader { get; }
    public RepairService Repair { get; }
    public GameInstallService Installer { get; }
    public InstanceManager Instances { get; }
    public HttpClient ModHttp { get; }
    public ModCatalog ModCatalog { get; }
    public ModTranslationClient Translations { get; }
    public ModInstallService Mods { get; }
    public ModpackInstallService Modpacks { get; }
    public ContentIconLoader ContentIcons { get; }
    public UpdateCoordinator Updates { get; }

    public GameFolder? SelectedFolder { get; private set; }
    public VersionSummary? SelectedVersion { get; private set; }
    public AccountEntry? SelectedAccount { get; private set; }

    public event EventHandler? StateChanged;

    public Task InitializeAsync()
    {
        lock (_initializationLock)
        {
            if (_initializationTask is null ||
                _initializationTask.IsFaulted ||
                _initializationTask.IsCanceled)
            {
                _initializationTask = InitializeCoreAsync();
            }

            return _initializationTask;
        }
    }

    private async Task InitializeCoreAsync()
    {
        var state = await Task.Run(() =>
        {
            var config = ConfigService.LoadOrCreate();
            var folder = FolderService.GetSelectedFolder();
            var account = Accounts.GetSelected();
            var version = folder is null
                ? null
                : SelectVersion(folder, config, preferredName: null);

            return (folder, version, account);
        });

        SelectedFolder = state.folder;
        SelectedVersion = state.version;
        SelectedAccount = state.account;
        RaiseStateChanged();
    }

    public async Task<VersionScanResult> ScanVersionsAsync(GameFolder folder) =>
        await Task.Run(() => Scanner.Scan(folder));

    public async Task SelectFolderAsync(GameFolder folder)
    {
        var result = await Task.Run(() =>
        {
            FolderService.Select(folder.Id);
            var config = ConfigService.LoadOrCreate();
            return (folder, SelectVersion(folder, config, preferredName: null));
        });

        SelectedFolder = result.folder;
        SelectedVersion = result.Item2;
        RaiseStateChanged();
    }

    public void ApplySelection(GameFolder folder, VersionSummary version)
    {
        FolderService.Select(folder.Id);

        var config = ConfigService.LoadOrCreate();
        config.LastVersionByFolder[folder.Id] = version.FolderName;
        ConfigService.Save(config);

        SelectedFolder = folder;
        SelectedVersion = version;
        RaiseStateChanged();
    }

    public void ApplyAccount(AccountEntry account)
    {
        Accounts.Select(account.Id.ToString("N"));
        SelectedAccount = account;
        RaiseStateChanged();
    }

    public void RefreshAccount()
    {
        SelectedAccount = Accounts.GetSelected();
        RaiseStateChanged();
    }

    public string? GetSavedVersionName(string folderId)
    {
        var config = ConfigService.LoadOrCreate();
        return config.LastVersionByFolder.TryGetValue(folderId, out var name) ? name : null;
    }

    private VersionSummary? SelectVersion(
        GameFolder folder,
        LauncherConfig config,
        string? preferredName)
    {
        var versions = Scanner.Scan(folder).Versions;

        var savedName = preferredName;
        if (string.IsNullOrWhiteSpace(savedName) &&
            config.LastVersionByFolder.TryGetValue(folder.Id, out var lastVersion))
        {
            savedName = lastVersion;
        }

        return savedName is null
            ? versions.FirstOrDefault()
            : versions.FirstOrDefault(v =>
                  string.Equals(v.FolderName, savedName, StringComparison.OrdinalIgnoreCase))
              ?? versions.FirstOrDefault();
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
