using Beacon.Core.Utilities;
using System.IO.Compression;
using Beacon.Core.Files;
using Beacon.Core.Install;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Mods;

public sealed record ModInstallResult(string FilePath, bool AlreadyInstalled);

public sealed class ModInstallService
{
    private const int ProgressReportStep = 256 * 1024;

    private readonly ModCatalog _catalog;
    private readonly Downloader _downloader;

    public ModInstallService(ModCatalog catalog, Downloader downloader)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
    }

    public async Task<ModInstallResult> InstallAsync(
        VersionSummary instance,
        ModFile file,
        IProgress<InstallProgress>? progress = null,
        CancellationToken cancellationToken = default,
        ContentKind kind = ContentKind.Mod,
        string? worldName = null)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(file);

        if (kind == ContentKind.Mod && instance.Loader == LoaderKind.Vanilla)
            throw new InstallException("原版实例不能安装 Mod。");

        if (string.IsNullOrWhiteSpace(instance.GameDirectory))
            throw new InstallException("无法确定实例的游戏目录。");

        var fileName = (file.FileName ?? string.Empty).Trim();
        if (fileName.Length == 0 ||
            !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) ||
            !GameFileLayout.IsSafeFileId(fileName))
        {
            throw new InstallException("文件名无效。");
        }

        var kindName = kind.DisplayName();
        if (kind == ContentKind.DataPack && string.IsNullOrWhiteSpace(worldName))
            throw new InstallException("请选择数据包要安装到的世界。");

        var worldFolder = PathUtility.SanitizeFileName(
            string.IsNullOrWhiteSpace(worldName)
                ? Path.GetFileNameWithoutExtension(file.FileName ?? string.Empty)
                : worldName,
            "下载的地图");
        var targetDirectory = kind switch
        {
            ContentKind.World => Path.Combine(instance.GameDirectory, "saves", worldFolder),
            ContentKind.DataPack => Path.Combine(instance.GameDirectory, "saves", worldFolder, "datapacks"),
            _ => Path.Combine(instance.GameDirectory, kind.InstallFolder()),
        };
        Directory.CreateDirectory(targetDirectory);

        var targetPath = Path.Combine(targetDirectory, fileName);

        if (kind == ContentKind.World)
        {
            if (Directory.Exists(targetDirectory) &&
                Directory.EnumerateFileSystemEntries(targetDirectory).Any())
            {
                return new ModInstallResult(targetDirectory, true);
            }
        }
        else if (FileIntegrity.Matches(
                     targetPath,
                     file.Length > 0 ? file.Length : null,
                     file.Sha1))
        {
            return new ModInstallResult(targetPath, true);
        }

        progress?.Report(new InstallProgress($"获取 {kindName} 下载地址", 0, 1, file.DisplayName));
        var downloadUrls = await _catalog
            .GetDownloadUrlsAsync(file, cancellationToken)
            .ConfigureAwait(false);

        if (downloadUrls.Count == 0)
            throw new InstallException($"这个 {kindName} 文件没有可用的下载地址。");

        var total = file.Length is > 0 and <= int.MaxValue
            ? (int)file.Length
            : 0;

        var errors = new List<string>();
        foreach (var downloadUrl in downloadUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new InstallProgress(
                $"下载 {kindName}",
                0,
                total > 0 ? total : 1,
                file.DisplayName,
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
                        if (current - lastReported < ProgressReportStep && current < total)
                            return;

                        lastReported = current;
                    }

                    progress.Report(new InstallProgress(
                        $"下载 {kindName}",
                        (int)Math.Min(current, int.MaxValue),
                        total,
                        file.DisplayName,
                        IsBytes: true));
                };
            }

            try
            {
                var item = new RepairItem(
                    targetPath,
                    RepairItemKind.Library,
                    downloadUrl,
                    file.Sha1,
                    file.Length > 0 ? file.Length : null,
                    fileName);

                await _downloader
                    .DownloadAsync(item, MirrorMode.Official, onBytes, cancellationToken)
                    .ConfigureAwait(false);

                if (kind == ContentKind.World)
                {
                    try
                    {
                        await Task.Run(
                                () => ZipFile.ExtractToDirectory(
                                    targetPath,
                                    targetDirectory,
                                    overwriteFiles: true),
                                cancellationToken)
                            .ConfigureAwait(false);

                        var worldRoot = FindWorldRoot(targetDirectory);
                        if (worldRoot is not null &&
                            !string.Equals(
                                worldRoot,
                                targetDirectory,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            var flattened = targetDirectory + ".flattened";
                            if (Directory.Exists(flattened))
                                Directory.Delete(flattened, recursive: true);
                            Directory.Move(worldRoot, flattened);
                            Directory.Delete(targetDirectory, recursive: true);
                            Directory.Move(flattened, targetDirectory);
                        }
                    }
                    finally
                    {
                        try
                        {
                            File.Delete(targetPath);
                        }
                        catch
                        {
                        }
                    }
                }

                if (total > 0)
                {
                    progress?.Report(new InstallProgress(
                        $"下载 {kindName}",
                        total,
                        total,
                        file.DisplayName,
                        IsBytes: true));
                }

                if (kind == ContentKind.World)
                    return new ModInstallResult(targetDirectory, false);

                return new ModInstallResult(targetPath, false);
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
            "所有下载地址都失败了：" + Environment.NewLine +
            string.Join(Environment.NewLine, errors.TakeLast(3)));
    }

    private static string? FindWorldRoot(string directory)
    {
        if (File.Exists(Path.Combine(directory, "level.dat")))
            return directory;

        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((directory, 0));
        while (queue.Count > 0)
        {
            var (current, depth) = queue.Dequeue();
            if (depth >= 3)
                continue;

            foreach (var child in Directory.EnumerateDirectories(current))
            {
                if (File.Exists(Path.Combine(child, "level.dat")))
                    return child;
                queue.Enqueue((child, depth + 1));
            }
        }

        return null;
    }

}
