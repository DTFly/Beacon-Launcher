using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

public sealed record InstallResult(
    string FolderId,
    string FolderName,
    string FolderPath,
    string VersionId,
    string VersionDirectory,
    VersionManifestEntry Version,
    RepairResult Repair)
{
    public bool Succeeded => Repair.Succeeded;
}

public sealed class VanillaInstallService
{
    private readonly GameFolderService _folderService;
    private readonly VersionManifestClient _manifestClient;
    private readonly RepairPlanner _repairPlanner;
    private readonly RepairService _repairService;
    private readonly Downloader _downloader;
    private readonly IsolationStore _isolationStore;
    private readonly GlobalSettingsService _settingsService;

    public VanillaInstallService(
        GameFolderService folderService,
        VersionManifestClient manifestClient,
        RepairPlanner repairPlanner,
        RepairService repairService,
        Downloader downloader,
        IsolationStore isolationStore,
        GlobalSettingsService settingsService)
    {
        _folderService = folderService ?? throw new ArgumentNullException(nameof(folderService));
        _manifestClient = manifestClient ?? throw new ArgumentNullException(nameof(manifestClient));
        _repairPlanner = repairPlanner ?? throw new ArgumentNullException(nameof(repairPlanner));
        _repairService = repairService ?? throw new ArgumentNullException(nameof(repairService));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _isolationStore = isolationStore ?? throw new ArgumentNullException(nameof(isolationStore));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
    }

    public async Task<InstallResult> InstallAsync(
        string folderIdOrPath,
        string versionId,
        MirrorMode mirror,
        IProgress<RepairProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderIdOrPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionId);

        if (!GameFileLayout.IsSafeFileId(versionId))
            throw new InstallException($"版本 ID 无效：{versionId}");

        var folder = _folderService.FindFolder(folderIdOrPath)
            ?? throw new InstallException($"找不到游戏文件夹：{folderIdOrPath}");

        if (!folder.Exists)
            throw new InstallException($"游戏文件夹不可用：{folder.Path}");

        progress?.Report(new RepairProgress("版本清单", 0, 1, 0, 0, versionId));
        var manifest = await _manifestClient
            .GetAsync(mirror, cancellationToken)
            .ConfigureAwait(false);

        var version = manifest.Find(versionId)
            ?? throw new InstallException($"版本清单中没有 {versionId}。");

        if (!FileIntegrity.IsSha1(version.Sha1))
            throw new InstallException($"版本 {versionId} 的清单缺少有效 SHA1，已停止安装。");

        progress?.Report(new RepairProgress("版本清单", 1, 1, 0, 0, versionId));

        var versionDirectory = Path.Combine(folder.Path, "versions", versionId);
        var versionJsonPath = Path.Combine(versionDirectory, versionId + ".json");

        // 不覆盖名字相同但内容不是官方 JSON 的版本，避免破坏已有实例。
        if (File.Exists(versionJsonPath) &&
            !FileIntegrity.Matches(versionJsonPath, size: null, sha1: version.Sha1))
        {
            throw new InstallException(
                $"版本 {versionId} 已存在，且版本 JSON 与官方内容不一致。" +
                $"为避免覆盖现有实例，安装已停止。");
        }

        Directory.CreateDirectory(versionDirectory);

        var versionJsonItem = new RepairItem(
            versionJsonPath,
            RepairItemKind.VersionJson,
            version.Url,
            version.Sha1,
            Size: null,
            DisplayName: versionId + ".json");

        await _downloader
            .DownloadAsync(versionJsonItem, mirror, null, cancellationToken)
            .ConfigureAwait(false);

        progress?.Report(new RepairProgress("版本 JSON", 1, 1, 0, 0, versionId + ".json"));

        var plan = _repairPlanner.CreatePlan(folder.Id, versionId);
        var repair = await _repairService
            .RepairAsync(plan, mirror, progress, cancellationToken)
            .ConfigureAwait(false);

        if (repair.Succeeded)
        {
            try
            {
                var defaultIsolate = IsolationPolicy.ShouldIsolate(
                    _settingsService.Get().IsolationMode,
                    modded: false);
                _isolationStore.SetIsolated(folder.Id, versionId, defaultIsolate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
            {
                // 隔离设置失败不应把已完成的安装判为失败。
            }
        }

        return new InstallResult(
            folder.Id,
            folder.Name,
            folder.Path,
            versionId,
            versionDirectory,
            version,
            repair);
    }
}
