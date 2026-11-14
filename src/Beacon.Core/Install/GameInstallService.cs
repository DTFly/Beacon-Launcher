using Beacon.Core.Utilities;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Java;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

/// <summary>
/// 创建或修改实例。创建时只写入一个版本目录；加载器版本使用合并后的
/// 独立 JSON，不会额外生成原版版本目录。
/// </summary>
public sealed class GameInstallService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly BlPaths _paths;
    private readonly Downloader _downloader;
    private readonly MetadataClient _metadata;
    private readonly MojangVersionService _mojang;
    private readonly LoaderCatalog _catalog;
    private readonly ForgeInstallerService _forge;
    private readonly InstanceMetadataStore _instanceMetadata;
    private readonly VersionScanner _scanner;
    private readonly RepairPlanner _repairPlanner;

    public GameInstallService(
        BlPaths paths,
        HttpClient http,
        Downloader downloader,
        GameFolderService folderService,
        ConfigService configService)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));

        _metadata = new MetadataClient(http, downloader, paths.MetadataCacheDirectory);
        _mojang = new MojangVersionService(_metadata);
        _catalog = new LoaderCatalog(_metadata);
        _forge = new ForgeInstallerService(downloader, _mojang, paths.TempDirectory);
        _instanceMetadata = new InstanceMetadataStore(paths.InstanceMetadataDirectory);
        _scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        _repairPlanner = new RepairPlanner(
            folderService,
            _scanner,
            configService ?? throw new ArgumentNullException(nameof(configService)));
    }

    public Task<IReadOnlyList<MinecraftVersionInfo>> GetMinecraftVersionsAsync(
        bool includeSnapshots,
        MirrorMode mirror,
        CancellationToken cancellationToken = default) =>
        _mojang.GetVersionsAsync(includeSnapshots, mirror, cancellationToken);

    public Task<IReadOnlyList<LoaderVersionInfo>> GetLoaderVersionsAsync(
        LoaderKind loader,
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken = default) =>
        _catalog.GetVersionsAsync(loader, minecraftVersion, mirror, cancellationToken);

    public Task<string?> GetRecommendedLoaderVersionAsync(
        LoaderKind loader,
        string minecraftVersion,
        MirrorMode mirror,
        CancellationToken cancellationToken = default) =>
        _catalog.GetRecommendedVersionAsync(loader, minecraftVersion, mirror, cancellationToken);

    public static string GetDefaultInstanceName(string minecraftVersion, LoaderKind loader) =>
        loader == LoaderKind.Vanilla
            ? minecraftVersion
            : $"{minecraftVersion}-{loader}";

    public static bool IsValidInstanceName(string? name) =>
        GameFileLayout.IsSafeFileId(name);

    public string GetAvailableInstanceName(GameFolder folder, string desiredName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(desiredName);

        var existing = _scanner
            .Scan(folder)
            .Versions
            .Select(version => version.FolderName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidate = desiredName.Trim();
        var suffix = 2;
        while (existing.Contains(candidate) ||
               Directory.Exists(Path.Combine(folder.VersionDirectory, candidate)))
        {
            candidate = $"{desiredName.Trim()}-{suffix++}";
        }

        return candidate;
    }

    public InstanceDetails? FindInstance(GameFolder folder, string instanceName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);

        var summary = _scanner
            .Scan(folder)
            .Versions
            .FirstOrDefault(version =>
                string.Equals(version.FolderName, instanceName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(version.VersionId, instanceName, StringComparison.OrdinalIgnoreCase));

        if (summary is null)
            return null;

        return new InstanceDetails(
            folder,
            summary,
            Path.Combine(folder.Path, "versions", summary.FolderName),
            summary.VersionJsonPath,
            summary.BaseVersion,
            summary.Loader,
            summary.LoaderVersion);
    }

    public async Task<GameInstallResult> InstallAsync(
        GameInstallRequest request,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request, requireMinecraftVersion: true);

        var folder = request.Folder;
        if (!folder.Exists)
            throw new InstallException($"游戏文件夹不可用：{folder.Path}");

        var minecraftVersion = request.MinecraftVersion.Trim();
        var loaderVersion = await ResolveLoaderVersionAsync(request, cancellationToken)
            .ConfigureAwait(false);

        var desiredName = string.IsNullOrWhiteSpace(request.InstanceName)
            ? GetDefaultInstanceName(minecraftVersion, request.Loader)
            : request.InstanceName.Trim();
        var instanceName = string.IsNullOrWhiteSpace(request.InstanceName)
            ? GetAvailableInstanceName(folder, desiredName)
            : desiredName;

        if (!GameFileLayout.IsSafeFileId(instanceName))
            throw new InstallException($"实例名称不能包含路径分隔符或非法字符：{instanceName}");

        var targetDirectory = Path.Combine(folder.VersionDirectory, instanceName);
        if (Directory.Exists(targetDirectory) &&
            Directory.EnumerateFileSystemEntries(targetDirectory).Any())
        {
            throw new InstallException($"实例已存在：{instanceName}");
        }

        progress?.Report(new InstallProgress("获取版本信息", 0, 1, minecraftVersion));
        var vanillaJson = await _mojang
            .GetVersionJsonAsync(minecraftVersion, request.Mirror, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new InstallProgress("获取版本信息", 1, 1, minecraftVersion));

        var workingDirectory = Path.Combine(
            _paths.TempDirectory,
            "install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workingDirectory);

        var targetCreated = false;
        var keepTarget = false;
        try
        {
            // 先在临时目录准备客户端 Jar 与加载器处理器输出，
            // 最后只把 JSON 和 Jar 放进目标版本目录，避免出现半个实例。
            var workingJar = Path.Combine(workingDirectory, instanceName + ".jar");
            await EnsureClientJarAsync(
                    vanillaJson,
                    workingJar,
                    request.Mirror,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);

            var warnings = new List<string>();
            var loaderJson = await BuildLoaderJsonAsync(
                    request,
                    loaderVersion,
                    vanillaJson,
                    workingJar,
                    warnings,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);

            var merged = VersionJsonMerger.Merge(
                vanillaJson,
                loaderJson,
                instanceName,
                minecraftVersion);

            if (Directory.Exists(targetDirectory))
            {
                if (Directory.EnumerateFileSystemEntries(targetDirectory).Any())
                    throw new InstallException($"实例已存在：{instanceName}");

                Directory.Delete(targetDirectory);
            }

            Directory.CreateDirectory(targetDirectory);
            targetCreated = true;

            WriteJsonAtomically(
                Path.Combine(targetDirectory, instanceName + ".json"),
                merged);
            File.Move(workingJar, Path.Combine(targetDirectory, instanceName + ".jar"));
            keepTarget = true;

            var instanceDetails = FindInstance(folder, instanceName)
                ?? throw new InstallException("实例写入后无法扫描到版本 JSON。");
            var repairResult = await RepairAsync(
                    folder,
                    instanceDetails,
                    request.Mirror,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);
            warnings.AddRange(repairResult.Warnings);

            if (!repairResult.Succeeded)
            {
                throw new InstallException(
                    $"实例已创建，但有 {repairResult.Failed} 个文件下载失败；可在实例管理中继续修复。");
            }

            TryWriteMetadata(
                folder,
                instanceName,
                targetDirectory,
                new InstanceMetadata
                {
                    InstanceId = instanceName,
                    MinecraftVersion = minecraftVersion,
                    Loader = request.Loader,
                    LoaderVersion = loaderVersion,
                },
                warnings);

            return new GameInstallResult(
                folder.Id,
                folder.Name,
                instanceName,
                minecraftVersion,
                request.Loader,
                loaderVersion,
                targetDirectory,
                instanceDetails.VersionJsonPath,
                Path.Combine(targetDirectory, instanceName + ".jar"),
                warnings.Distinct(StringComparer.Ordinal).ToList());
        }
        catch
        {
            if (targetCreated && !keepTarget)
                PathUtility.TryDeleteDirectory(targetDirectory);
            throw;
        }
        finally
        {
            PathUtility.TryDeleteDirectory(workingDirectory);
        }
    }

    public async Task<GameInstallResult> ModifyAsync(
        GameInstallRequest request,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request, requireMinecraftVersion: false);

        var folder = request.Folder;
        if (!folder.Exists)
            throw new InstallException($"游戏文件夹不可用：{folder.Path}");

        var details = FindInstance(folder, request.InstanceName)
            ?? throw new InstallException($"找不到实例：{request.InstanceName}");

        var minecraftVersion = details.MinecraftVersion;
        if (string.IsNullOrWhiteSpace(minecraftVersion))
            throw new InstallException("无法确定实例的原版版本，不能修改加载器。");

        if (!string.IsNullOrWhiteSpace(request.MinecraftVersion) &&
            !string.Equals(
                request.MinecraftVersion.Trim(),
                minecraftVersion,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InstallException(
                $"修改加载器时不能更换 Minecraft 版本（当前为 {minecraftVersion}）。");
        }

        request = request with { MinecraftVersion = minecraftVersion };
        var loaderVersion = await ResolveLoaderVersionAsync(request, cancellationToken)
            .ConfigureAwait(false);
        var instanceName = details.Summary.FolderName;
        var versionDirectory = details.VersionDirectory;
        var jsonPath = details.VersionJsonPath;
        var oldJson = await File.ReadAllBytesAsync(jsonPath, cancellationToken).ConfigureAwait(false);

        progress?.Report(new InstallProgress("获取版本信息", 0, 1, minecraftVersion));
        var vanillaJson = await _mojang
            .GetVersionJsonAsync(minecraftVersion, request.Mirror, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(new InstallProgress("获取版本信息", 1, 1, minecraftVersion));

        var clientJarPath = Path.Combine(versionDirectory, instanceName + ".jar");
        await EnsureClientJarAsync(
                vanillaJson,
                clientJarPath,
                request.Mirror,
                progress,
                cancellationToken)
            .ConfigureAwait(false);

        var warnings = new List<string>();
        var loaderJson = await BuildLoaderJsonAsync(
                request,
                loaderVersion,
                vanillaJson,
                clientJarPath,
                warnings,
                progress,
                cancellationToken)
            .ConfigureAwait(false);

        var merged = VersionJsonMerger.Merge(
            vanillaJson,
            loaderJson,
            instanceName,
            minecraftVersion);

        try
        {
            WriteJsonAtomically(jsonPath, merged);

            var updated = FindInstance(folder, instanceName)
                ?? throw new InstallException("修改后无法扫描到版本 JSON。");
            var repairResult = await RepairAsync(
                    folder,
                    updated,
                    request.Mirror,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);
            warnings.AddRange(repairResult.Warnings);

            if (!repairResult.Succeeded)
            {
                throw new InstallException(
                    $"加载器已修改，但有 {repairResult.Failed} 个文件下载失败；可在实例管理中继续修复。");
            }

            TryWriteMetadata(
                folder,
                instanceName,
                versionDirectory,
                new InstanceMetadata
                {
                    InstanceId = instanceName,
                    MinecraftVersion = minecraftVersion,
                    Loader = request.Loader,
                    LoaderVersion = loaderVersion,
                },
                warnings);

            return new GameInstallResult(
                folder.Id,
                folder.Name,
                instanceName,
                minecraftVersion,
                request.Loader,
                loaderVersion,
                versionDirectory,
                updated.VersionJsonPath,
                clientJarPath,
                warnings.Distinct(StringComparer.Ordinal).ToList());
        }
        catch
        {
            WriteBytesAtomically(jsonPath, oldJson);
            throw;
        }
    }

    private async Task<string?> ResolveLoaderVersionAsync(
        GameInstallRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Loader == LoaderKind.Vanilla)
            return null;

        if (request.Loader is not (LoaderKind.Fabric or LoaderKind.Forge or LoaderKind.NeoForge))
            throw new InstallException($"暂不支持安装 {request.Loader}。");

        var loaderVersion = request.LoaderVersion?.Trim();
        if (!string.IsNullOrWhiteSpace(loaderVersion))
            return loaderVersion;

        loaderVersion = await _catalog
            .GetRecommendedVersionAsync(
                request.Loader,
                request.MinecraftVersion.Trim(),
                request.Mirror,
                cancellationToken)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(loaderVersion)
            ? throw new InstallException(
                $"找不到适用于 Minecraft {request.MinecraftVersion} 的 {request.Loader} 版本。")
            : loaderVersion;
    }

    private async Task<JsonObject?> BuildLoaderJsonAsync(
        GameInstallRequest request,
        string? loaderVersion,
        JsonObject vanillaJson,
        string minecraftJarPath,
        List<string> warnings,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (request.Loader == LoaderKind.Vanilla)
            return null;

        if (string.IsNullOrWhiteSpace(loaderVersion))
            throw new InstallException($"缺少 {request.Loader} 版本。");

        if (request.Loader == LoaderKind.Fabric)
        {
            progress?.Report(new InstallProgress("获取 Fabric 信息", 0, 1, loaderVersion));
            var url = LoaderCatalog.GetFabricProfileUrl(
                request.MinecraftVersion.Trim(),
                loaderVersion);
            var cacheName =
                $"fabric/profiles/{PathUtility.SafeCacheName(request.MinecraftVersion)}/{PathUtility.SafeCacheName(loaderVersion)}.json";
            try
            {
                var profile = await _metadata
                    .GetJsonObjectAsync(
                        url,
                        cacheName,
                        TimeSpan.FromDays(1),
                        request.Mirror,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                var inheritsFrom = profile["inheritsFrom"] is JsonValue value &&
                                   value.TryGetValue<string>(out var inherited)
                    ? inherited
                    : null;
                if (!string.IsNullOrWhiteSpace(inheritsFrom) &&
                    !string.Equals(
                        inheritsFrom,
                        request.MinecraftVersion.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InstallException(
                        $"Fabric {loaderVersion} 面向 Minecraft {inheritsFrom}，与请求的 " +
                        $"{request.MinecraftVersion} 不一致。");
                }

                return profile;
            }
            catch (Exception ex) when (ex is DownloadFailedException or InstallException)
            {
                throw new InstallException(
                    $"Fabric {loaderVersion} 不支持 Minecraft {request.MinecraftVersion}，或下载失败：{ex.Message}",
                    ex);
            }
        }

        var installerUrl = LoaderCatalog.GetInstallerUrl(
            request.Loader,
            request.MinecraftVersion.Trim(),
            loaderVersion);
        var installerCacheName = LoaderCatalog.GetInstallerCacheName(
            request.Loader,
            request.MinecraftVersion.Trim(),
            loaderVersion);
        var displayName = LoaderCatalog.GetInstallerDisplayName(
            request.Loader,
            request.MinecraftVersion.Trim(),
            loaderVersion);

        progress?.Report(new InstallProgress("下载安装器", 0, 1, displayName));
        var installerPath = await _metadata
            .DownloadInstallerAsync(
                installerUrl,
                installerCacheName,
                displayName,
                request.Mirror,
                cancellationToken)
            .ConfigureAwait(false);

        var javas = new JavaScanner(_paths.RuntimeDirectory).Scan().Javas;

        return await _forge
            .InstallAsync(
                request.Loader,
                request.MinecraftVersion.Trim(),
                loaderVersion,
                installerPath,
                request.Folder.Path,
                Path.Combine(request.Folder.Path, "libraries"),
                minecraftJarPath,
                vanillaJson,
                javas,
                request.JavaPath,
                request.Mirror,
                progress,
                warnings,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task EnsureClientJarAsync(
        JsonObject vanillaJson,
        string path,
        MirrorMode mirror,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var client = MojangVersionService.GetClientDownload(vanillaJson)
            ?? throw new InstallException("原版版本 JSON 没有客户端 Jar 下载信息。");

        if (FileIntegrity.Matches(path, client.Size, client.Sha1))
            return;

        // 同一原版客户端 Jar 在多个实例间共享缓存，实例目录里仍保留一份，
        // 这样其他启动器读取 versions/<id>/<id>.jar 时行为一致。
        var cacheKey = client.Sha1;
        if (string.IsNullOrWhiteSpace(cacheKey))
        {
            cacheKey = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(client.Url)));
        }

        var cachePath = Path.Combine(_paths.ClientJarCacheDirectory, cacheKey + ".jar");
        if (!FileIntegrity.Matches(cachePath, client.Size, client.Sha1))
        {
            var total = client.Size is > 0 and <= int.MaxValue
                ? (int)client.Size.Value
                : 0;
            progress?.Report(new InstallProgress(
                "下载客户端 Jar",
                0,
                total > 0 ? total : 1,
                "客户端 Jar",
                IsBytes: total > 0));

            var received = 0L;
            var lastReported = 0L;
            var reportLock = new object();
            Action<long>? onBytes = null;
            if (progress is not null && total > 0)
            {
                onBytes = delta =>
                {
                    var current = Interlocked.Add(ref received, delta);
                    lock (reportLock)
                    {
                        if (current - lastReported < 256 * 1024 && current < total)
                            return;

                        lastReported = current;
                    }

                    progress.Report(new InstallProgress(
                        "下载客户端 Jar",
                        (int)Math.Min(current, int.MaxValue),
                        total,
                        "客户端 Jar",
                        IsBytes: true));
                };
            }

            await _downloader
                .DownloadAsync(
                    new RepairItem(
                        cachePath,
                        RepairItemKind.ClientJar,
                        client.Url,
                        client.Sha1,
                        client.Size,
                        "客户端 Jar"),
                    mirror,
                    onBytes,
                    cancellationToken)
                .ConfigureAwait(false);

            if (total > 0)
            {
                progress?.Report(new InstallProgress(
                    "下载客户端 Jar",
                    total,
                    total,
                    "客户端 Jar",
                    IsBytes: true));
            }
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.Copy(cachePath, temp, overwrite: true);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private async Task<RepairResult> RepairAsync(
        GameFolder folder,
        InstanceDetails details,
        MirrorMode mirror,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var plan = _repairPlanner.CreatePlan(folder, details.Summary);
        var service = new RepairService(_repairPlanner, _downloader);

        IProgress<RepairProgress>? repairProgress = null;
        if (progress is not null)
        {
            repairProgress = new Progress<RepairProgress>(value =>
                progress.Report(new InstallProgress(
                    value.Phase,
                    value.Completed,
                    value.Total,
                    value.CurrentFile)));
        }

        return await service
            .RepairAsync(plan, mirror, repairProgress, cancellationToken)
            .ConfigureAwait(false);
    }

    private static void ValidateRequest(
        GameInstallRequest request,
        bool requireMinecraftVersion)
    {
        if (requireMinecraftVersion)
            ArgumentException.ThrowIfNullOrWhiteSpace(request.MinecraftVersion);

        if (request.Loader == LoaderKind.Quilt)
            throw new InstallException("暂不支持 Quilt。");
        if (request.Loader is not (LoaderKind.Vanilla or LoaderKind.Fabric or
            LoaderKind.Forge or LoaderKind.NeoForge))
        {
            throw new InstallException($"未知加载器：{request.Loader}");
        }
    }

    private static void WriteJsonAtomically(string path, JsonObject json)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(temp, json.ToJsonString(JsonOptions), Utf8NoBom);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static void WriteBytesAtomically(string path, byte[] bytes)
    {
        var temp = path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private void TryWriteMetadata(
        GameFolder folder,
        string instanceName,
        string versionDirectory,
        InstanceMetadata metadata,
        List<string> warnings)
    {
        try
        {
            _instanceMetadata.Write(folder.Id, instanceName, metadata);
            _instanceMetadata.DeleteLegacy(versionDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"写入实例附加信息失败：{ex.Message}");
        }
    }

}
