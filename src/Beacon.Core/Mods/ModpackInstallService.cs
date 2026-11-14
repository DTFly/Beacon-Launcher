using Beacon.Core.Utilities;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Mods;

public sealed record ModpackInstallResult(
    GameInstallResult Instance,
    int FilesInstalled,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 下载整合包并创建一个独立实例。
/// 支持 Modrinth .mrpack 和 CurseForge 整合包 zip 的常见结构。
/// </summary>
public sealed class ModpackInstallService
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly ModCatalog _catalog;
    private readonly Downloader _downloader;
    private readonly GameInstallService _installer;
    private readonly string _tempDirectory;

    public ModpackInstallService(
        ModCatalog catalog,
        Downloader downloader,
        GameInstallService installer,
        string tempDirectory)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);
        _tempDirectory = Path.GetFullPath(tempDirectory);
        Directory.CreateDirectory(_tempDirectory);
    }

    public async Task<ModpackInstallResult> InstallAsync(
        GameFolder folder,
        ModProject project,
        ModFile file,
        string instanceName,
        MirrorMode mirror,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);

        if (!folder.Exists)
            throw new InstallException("游戏文件夹不可用。");

        var workingDirectory = Path.Combine(
            _tempDirectory,
            "modpack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workingDirectory);

        try
        {
            var archiveName = string.IsNullOrWhiteSpace(file.FileName)
                ? "modpack.zip"
                : Path.GetFileName(file.FileName);
            var archivePath = Path.Combine(
                workingDirectory,
                PathUtility.SanitizeFileName(archiveName, "modpack.zip"));

            progress?.Report(new InstallProgress("下载整合包", 0, 1, project.Name));
            await DownloadFileAsync(
                    file,
                    archivePath,
                    "下载整合包",
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);

            using var archive = ZipFile.OpenRead(archivePath);
            var modrinthIndex = FindEntry(archive, "modrinth.index.json");
            var curseForgeManifest = FindEntry(archive, "manifest.json");

            ModpackDefinition definition;
            if (modrinthIndex is not null)
            {
                definition = ParseModrinth(
                    ReadJson(modrinthIndex),
                    archive);
            }
            else if (curseForgeManifest is not null)
            {
                definition = ParseCurseForge(ReadJson(curseForgeManifest));
            }
            else
            {
                throw new InstallException("无法识别整合包格式：缺少 modrinth.index.json 或 manifest.json。");
            }

            if (string.IsNullOrWhiteSpace(definition.MinecraftVersion))
                throw new InstallException("整合包没有声明 Minecraft 版本。");

            progress?.Report(new InstallProgress(
                "创建整合包实例",
                0,
                1,
                instanceName));

            var install = await _installer.InstallAsync(
                    new GameInstallRequest(
                        folder,
                        instanceName,
                        definition.MinecraftVersion,
                        definition.Loader,
                        definition.LoaderVersion,
                        null,
                        mirror),
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);

            var details = _installer.FindInstance(folder, instanceName)
                ?? throw new InstallException("整合包实例创建后无法扫描到。");
            var gameDirectory = details.Summary.GameDirectory;

            var files = definition.Files
                .Where(item => item.Required)
                .ToList();
            var installed = 0;
            for (var index = 0; index < files.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = files[index];
                progress?.Report(new InstallProgress(
                    "下载整合包内容",
                    index,
                    files.Count,
                    item.DisplayName));

                var targetPath = ResolveSafePath(gameDirectory, item.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

                if (item.CurseForgeProjectId is not null &&
                    item.CurseForgeFileId is not null)
                {
                    var dummy = new ModFile(
                        ModSource.CurseForge,
                        item.CurseForgeProjectId,
                        item.CurseForgeFileId,
                        item.DisplayName,
                        item.CurseForgeProjectId + "-" + item.CurseForgeFileId + ".jar",
                        1,
                        null,
                        0,
                        null,
                        [],
                        [],
                        null);
                    var urls = await _catalog
                        .GetDownloadUrlsAsync(dummy, cancellationToken)
                        .ConfigureAwait(false);
                    await DownloadUrlsAsync(
                            urls,
                            targetPath,
                            item.DisplayName,
                            item.Sha1,
                            item.Size,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await DownloadUrlsAsync(
                            item.Urls,
                            targetPath,
                            item.DisplayName,
                            item.Sha1,
                            item.Size,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                installed++;
            }

            progress?.Report(new InstallProgress(
                "复制整合包覆盖文件",
                0,
                1,
                instanceName));
            ExtractOverrides(archive, gameDirectory);

            return new ModpackInstallResult(
                install,
                installed,
                install.Warnings);
        }
        finally
        {
            PathUtility.TryDeleteDirectory(workingDirectory);
        }
    }

    private async Task DownloadFileAsync(
        ModFile file,
        string targetPath,
        string phase,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var urls = await _catalog
            .GetDownloadUrlsAsync(file, cancellationToken)
            .ConfigureAwait(false);
        await DownloadUrlsAsync(
                urls,
                targetPath,
                file.DisplayName,
                file.Sha1,
                file.Length > 0 ? file.Length : null,
                cancellationToken,
                phase,
                progress)
            .ConfigureAwait(false);
    }

    private async Task DownloadUrlsAsync(
        IReadOnlyList<string> urls,
        string targetPath,
        string displayName,
        string? sha1,
        long? size,
        CancellationToken cancellationToken,
        string phase = "下载整合包内容",
        IProgress<InstallProgress>? progress = null)
    {
        if (urls.Count == 0)
            throw new InstallException($"{displayName} 没有可用的下载地址。");

        var errors = new List<string>();
        foreach (var url in urls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var item = new RepairItem(
                    targetPath,
                    RepairItemKind.Library,
                    url,
                    sha1,
                    size,
                    displayName);
                progress?.Report(new InstallProgress(phase, 0, 1, displayName));
                await _downloader
                    .DownloadAsync(item, MirrorMode.Official, onBytes: null, cancellationToken)
                    .ConfigureAwait(false);
                progress?.Report(new InstallProgress(phase, 1, 1, displayName));
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
        }

        throw new InstallException(
            $"{displayName} 下载失败：" + string.Join("；", errors.TakeLast(2)));
    }

    private static ModpackDefinition ParseModrinth(JsonElement root, ZipArchive archive)
    {
        string? minecraft = null;
        LoaderKind loader = LoaderKind.Vanilla;
        string? loaderVersion = null;

        if (root.TryGetProperty("dependencies", out var dependencies) &&
            dependencies.ValueKind == JsonValueKind.Object)
        {
            minecraft = dependencies.GetString("minecraft");
            if (dependencies.GetString("fabric-loader") is { } fabric)
            {
                loader = LoaderKind.Fabric;
                loaderVersion = fabric;
            }
            else if (dependencies.GetString("forge") is { } forge)
            {
                loader = LoaderKind.Forge;
                loaderVersion = forge;
            }
            else if (dependencies.GetString("neoforge") is { } neoForge)
            {
                loader = LoaderKind.NeoForge;
                loaderVersion = neoForge;
            }
            else if (dependencies.GetString("quilt-loader") is { } quilt)
            {
                loader = LoaderKind.Quilt;
                loaderVersion = quilt;
            }
        }

        var files = new List<ModpackFile>();
        if (root.TryGetProperty("files", out var entries) &&
            entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                var path = entry.GetString("path");
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                var urls = entry.GetStringArray("downloads");
                var sha1 = entry.TryGetProperty("hashes", out var hashes)
                    ? hashes.GetString("sha1")
                    : null;
                var size = entry.TryGetProperty("fileSize", out var sizeElement) &&
                           sizeElement.TryGetInt64(out var parsedSize)
                    ? parsedSize
                    : (long?)null;

                files.Add(new ModpackFile(
                    path,
                    urls,
                    sha1,
                    size,
                    true,
                    null,
                    null,
                    Path.GetFileName(path)));
            }
        }

        _ = archive; // overrides are read from the archive later
        return new ModpackDefinition(
            minecraft,
            loader,
            loaderVersion,
            files);
    }

    private static ModpackDefinition ParseCurseForge(JsonElement root)
    {
        string? minecraft = null;
        if (root.TryGetProperty("minecraft", out var minecraftElement) &&
            minecraftElement.ValueKind == JsonValueKind.Object)
        {
            minecraft = minecraftElement.GetString("version");
        }

        LoaderKind loader = LoaderKind.Vanilla;
        string? loaderVersion = null;
        if (root.TryGetProperty("modLoaders", out var loaders) &&
            loaders.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in loaders.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object ||
                    !entry.GetBool("primary"))
                {
                    continue;
                }

                var id = entry.GetString("id") ?? string.Empty;
                var separator = id.IndexOf('-');
                if (separator <= 0 || separator >= id.Length - 1)
                    continue;

                var prefix = id[..separator].ToLowerInvariant();
                var version = id[(separator + 1)..];
                (loader, loaderVersion) = prefix switch
                {
                    "forge" => (LoaderKind.Forge, version),
                    "neoforge" => (LoaderKind.NeoForge, version),
                    "fabric" => (LoaderKind.Fabric, version),
                    "quilt" => (LoaderKind.Quilt, version),
                    _ => (LoaderKind.Vanilla, null),
                };
                break;
            }
        }

        var files = new List<ModpackFile>();
        if (root.TryGetProperty("files", out var entries) &&
            entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                var projectId = entry.GetStringOrNumber("projectID");
                var fileId = entry.GetStringOrNumber("fileID");
                if (string.IsNullOrWhiteSpace(projectId) ||
                    string.IsNullOrWhiteSpace(fileId))
                {
                    continue;
                }

                var required = !entry.TryGetProperty("required", out var requiredElement) ||
                               requiredElement.ValueKind != JsonValueKind.False;
                files.Add(new ModpackFile(
                    "mods/" + projectId + "-" + fileId + ".jar",
                    [],
                    null,
                    null,
                    required,
                    projectId,
                    fileId,
                    $"项目 {projectId} / 文件 {fileId}"));
            }
        }

        return new ModpackDefinition(
            minecraft,
            loader,
            loaderVersion,
            files);
    }

    private static void ExtractOverrides(ZipArchive archive, string gameDirectory)
    {
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/') ||
                entry.FullName.EndsWith('\\'))
            {
                continue;
            }

            string? relative = null;
            foreach (var prefix in new[] { "overrides/", "client-overrides/" })
            {
                if (entry.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    relative = entry.FullName[prefix.Length..];
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(relative))
                continue;

            var target = ResolveSafePath(gameDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static ZipArchiveEntry? FindEntry(ZipArchive archive, string name)
    {
        var exact = archive.Entries.FirstOrDefault(entry =>
            string.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase));
        return exact ?? archive.Entries.FirstOrDefault(entry =>
            entry.FullName.EndsWith("/" + name, StringComparison.OrdinalIgnoreCase));
    }

    private static JsonElement ReadJson(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var document = JsonDocument.Parse(stream, JsonOptions);
        return document.RootElement.Clone();
    }

    private static string ResolveSafePath(string root, string relative)
    {
        var normalized = relative.Replace('\\', '/').TrimStart('/');
        var full = Path.GetFullPath(Path.Combine(root, normalized));
        var rootFull = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InstallException($"整合包文件路径不安全：{relative}");
        return full;
    }

    private sealed record ModpackDefinition(
        string? MinecraftVersion,
        LoaderKind Loader,
        string? LoaderVersion,
        IReadOnlyList<ModpackFile> Files);

    private sealed record ModpackFile(
        string Path,
        IReadOnlyList<string> Urls,
        string? Sha1,
        long? Size,
        bool Required,
        string? CurseForgeProjectId,
        string? CurseForgeFileId,
        string DisplayName);
}
