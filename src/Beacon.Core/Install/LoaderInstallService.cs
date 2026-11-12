using System.Text;
using System.Text.Json;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

public sealed record LoaderInstallResult(
    string FolderId,
    string FolderName,
    string FolderPath,
    string VersionId,
    string VersionDirectory,
    LoaderKind Loader,
    string LoaderVersion,
    string BaseVersion,
    RepairResult Repair)
{
    public bool Succeeded => Repair.Succeeded;
}

public sealed class LoaderInstallService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly GameFolderService _folderService;
    private readonly VanillaInstallService _vanillaInstaller;
    private readonly LoaderMetaClient _metaClient;
    private readonly RepairPlanner _repairPlanner;
    private readonly RepairService _repairService;
    private readonly IsolationStore _isolationStore;
    private readonly GlobalSettingsService _settingsService;

    public LoaderInstallService(
        GameFolderService folderService,
        VanillaInstallService vanillaInstaller,
        LoaderMetaClient metaClient,
        RepairPlanner repairPlanner,
        RepairService repairService,
        IsolationStore isolationStore,
        GlobalSettingsService settingsService)
    {
        _folderService = folderService ?? throw new ArgumentNullException(nameof(folderService));
        _vanillaInstaller = vanillaInstaller ?? throw new ArgumentNullException(nameof(vanillaInstaller));
        _metaClient = metaClient ?? throw new ArgumentNullException(nameof(metaClient));
        _repairPlanner = repairPlanner ?? throw new ArgumentNullException(nameof(repairPlanner));
        _repairService = repairService ?? throw new ArgumentNullException(nameof(repairService));
        _isolationStore = isolationStore ?? throw new ArgumentNullException(nameof(isolationStore));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
    }

    public async Task<LoaderInstallResult> InstallAsync(
        string folderIdOrPath,
        string gameVersion,
        LoaderKind loader,
        string loaderVersion,
        MirrorMode mirror,
        IProgress<RepairProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderIdOrPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(loaderVersion);

        if (loader is not (LoaderKind.Fabric or LoaderKind.Quilt))
            throw new InstallException($"不支持的加载器：{loader}");

        var folder = _folderService.FindFolder(folderIdOrPath)
            ?? throw new InstallException($"找不到游戏文件夹：{folderIdOrPath}");

        if (!folder.Exists)
            throw new InstallException($"游戏文件夹不可用：{folder.Path}");

        // 先保证原版实例完整，再写入加载器配置文件。
        var vanilla = await _vanillaInstaller
            .InstallAsync(folder.Id, gameVersion, mirror, progress, cancellationToken)
            .ConfigureAwait(false);

        if (!vanilla.Succeeded)
            throw new InstallException(
                $"原版 {gameVersion} 安装未完成（{vanilla.Repair.Failed} 个文件失败），已停止安装加载器。");

        progress?.Report(new RepairProgress("加载器配置", 0, 1, 0, 0, loaderVersion));

        var profileJson = await _metaClient
            .GetProfileJsonAsync(loader, gameVersion, loaderVersion, cancellationToken)
            .ConfigureAwait(false);

        var profile = ParseProfile(profileJson, gameVersion);
        var versionDirectory = Path.Combine(folder.Path, "versions", profile.Id);
        Directory.CreateDirectory(versionDirectory);

        var jsonPath = Path.Combine(versionDirectory, profile.Id + ".json");
        var tempPath = jsonPath + ".tmp";
        try
        {
            File.WriteAllText(tempPath, profileJson, Utf8NoBom);
            File.Move(tempPath, jsonPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }

        progress?.Report(new RepairProgress("加载器配置", 1, 1, 0, 0, profile.Id));

        var plan = _repairPlanner.CreatePlan(folder.Id, profile.Id);
        var repair = await _repairService
            .RepairAsync(plan, mirror, progress, cancellationToken)
            .ConfigureAwait(false);

        if (repair.Succeeded)
        {
            try
            {
                var shouldIsolate = IsolationPolicy.ShouldIsolate(
                    _settingsService.Get().IsolationMode,
                    modded: true);
                _isolationStore.SetIsolated(folder.Id, profile.Id, shouldIsolate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or JsonException)
            {
                // 隔离设置失败不应把已完成的安装判为失败。
            }
        }

        return new LoaderInstallResult(
            folder.Id,
            folder.Name,
            folder.Path,
            profile.Id,
            versionDirectory,
            loader,
            loaderVersion,
            gameVersion,
            repair);
    }

    private static (string Id, string InheritsFrom) ParseProfile(string json, string expectedBase)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InstallException("加载器配置 JSON 根节点不是对象。");

        var id = GetString(root, "id");
        var inheritsFrom = GetString(root, "inheritsFrom");

        if (string.IsNullOrWhiteSpace(id) || !GameFileLayout.IsSafeFileId(id))
            throw new InstallException("加载器配置 JSON 的版本 ID 无效。");

        if (string.IsNullOrWhiteSpace(inheritsFrom) ||
            !string.Equals(inheritsFrom, expectedBase, StringComparison.OrdinalIgnoreCase))
        {
            throw new InstallException(
                $"加载器配置继承的原版版本不是 {expectedBase}，已停止安装。");
        }

        return (id, inheritsFrom);
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
