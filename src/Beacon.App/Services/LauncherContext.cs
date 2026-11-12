using Beacon.Core.Auth;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.App.Services;

public sealed class LauncherContext
{
    public LauncherContext()
    {
        Paths = new BlPaths();
        Paths.EnsureCreated();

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
        RepairPlanner = new RepairPlanner(FolderService, Scanner, ConfigService);

        Http = Downloader.CreateHttpClient();
        FileDownloader = new Downloader(Http, maxConcurrency: 8);
        Manifests = new VersionManifestClient(Http);
        LoaderMeta = new LoaderMetaClient(Http);
        Repair = new RepairService(RepairPlanner, FileDownloader);
        Installer = new VanillaInstallService(
            FolderService,
            Manifests,
            RepairPlanner,
            Repair,
            FileDownloader,
            Isolation,
            Settings);
        LoaderInstaller = new LoaderInstallService(
            FolderService,
            Installer,
            LoaderMeta,
            RepairPlanner,
            Repair,
            Isolation,
            Settings);
    }

    public BlPaths Paths { get; }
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
    public RepairPlanner RepairPlanner { get; }
    public HttpClient Http { get; }
    public Downloader FileDownloader { get; }
    public VersionManifestClient Manifests { get; }
    public LoaderMetaClient LoaderMeta { get; }
    public RepairService Repair { get; }
    public VanillaInstallService Installer { get; }
    public LoaderInstallService LoaderInstaller { get; }

    public GameFolder? SelectedFolder { get; private set; }
    public VersionSummary? SelectedVersion { get; private set; }
    public AccountEntry? SelectedAccount { get; private set; }

    public event EventHandler? StateChanged;

    public async Task InitializeAsync()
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
