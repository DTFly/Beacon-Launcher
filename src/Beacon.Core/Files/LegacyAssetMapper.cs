using System.Text;
using System.Text.Json;
using Beacon.Core.Utilities;

namespace Beacon.Core.Files;

/// <summary>旧版资源索引中的一个资源对象。</summary>
public sealed record LegacyAssetEntry(string Name, string Hash, long Size);

/// <summary>
/// 旧版资源索引声明的布局。1.6.x 使用 virtual 目录，1.5.2 及更早版本
/// 使用游戏目录下的 resources 目录。
/// </summary>
public sealed record LegacyAssetLayout(
    string IndexId,
    string ObjectsDirectory,
    string? VirtualDirectory,
    string? ResourcesDirectory,
    IReadOnlyList<LegacyAssetEntry> Entries,
    IReadOnlyList<string> Warnings)
{
    public bool RequiresMapping =>
        VirtualDirectory is not null || ResourcesDirectory is not null;
}

public sealed record LegacyAssetMappingResult(
    int Copied,
    int Existing,
    int MissingSources,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<RepairFailure> Failures)
{
    public bool Succeeded => MissingSources == 0 && Failures.Count == 0;
}

public sealed class LegacyAssetException : Exception
{
    public LegacyAssetException(string message) : base(message)
    {
    }

    public LegacyAssetException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// 把 assets/objects 中的资源复制到旧版游戏需要的目录结构。
/// 已经存在且大小一致的文件会跳过，因此可以安全地在每次启动前调用。
/// </summary>
public static class LegacyAssetMapper
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static LegacyAssetLayout ReadLayout(
        string indexPath,
        string assetsDirectory,
        string gameDirectory,
        string indexId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(indexPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);

        if (!File.Exists(indexPath))
            throw new LegacyAssetException($"资源索引文件不存在：{indexPath}");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                File.ReadAllText(indexPath, Encoding.UTF8),
                DocumentOptions);
        }
        catch (JsonException ex)
        {
            throw new LegacyAssetException($"资源索引解析失败：{indexPath}", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LegacyAssetException($"资源索引读取失败：{indexPath}", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new LegacyAssetException($"资源索引格式无效：{indexPath}");

            var fullAssets = Path.GetFullPath(assetsDirectory);
            var objectsDirectory = Path.Combine(fullAssets, "objects");
            var warnings = new List<string>();

            var isVirtual = root.GetBool("virtual");
            var mapToResources = root.GetBool("map_to_resources");
            if (!isVirtual && !mapToResources)
            {
                return new LegacyAssetLayout(
                    indexId,
                    objectsDirectory,
                    null,
                    null,
                    [],
                    warnings);
            }

            if (!root.TryGetProperty("objects", out var objects) ||
                objects.ValueKind != JsonValueKind.Object)
            {
                throw new LegacyAssetException($"资源索引格式无效：{indexPath}");
            }

            var entries = new List<LegacyAssetEntry>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in objects.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(entry.Name))
                {
                    warnings.Add("资源名称无效，已跳过。");
                    continue;
                }

                if (!seenNames.Add(entry.Name))
                {
                    warnings.Add($"资源名称重复，已跳过：{entry.Name}");
                    continue;
                }

                if (entry.Value.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add($"资源条目格式无效，已跳过：{entry.Name}");
                    continue;
                }

                var hash = entry.Value.GetString("hash");
                var size = entry.Value.GetNullableLong("size");

                if (!FileIntegrity.IsSha1(hash))
                {
                    warnings.Add($"资源条目的 SHA1 无效，已跳过：{entry.Name}");
                    continue;
                }

                if (size is null or < 0)
                {
                    warnings.Add($"资源条目的大小无效，已跳过：{entry.Name}");
                    continue;
                }

                entries.Add(new LegacyAssetEntry(entry.Name, hash!, size.Value));
            }

            string? virtualDirectory = null;
            if (isVirtual)
            {
                var safeId = PathUtility.SanitizeFileName(
                    indexId,
                    "legacy",
                    trimTrailingDots: true);
                if (!string.Equals(safeId, indexId, StringComparison.Ordinal))
                {
                    warnings.Add(
                        $"资源索引 ID 含有无效字符，已改用安全的目录名：{safeId}");
                }

                virtualDirectory = Path.Combine(fullAssets, "virtual", safeId);
            }

            var resourcesDirectory = mapToResources
                ? Path.Combine(Path.GetFullPath(gameDirectory), "resources")
                : null;

            return new LegacyAssetLayout(
                indexId,
                objectsDirectory,
                virtualDirectory,
                resourcesDirectory,
                entries,
                warnings);
        }
    }

    public static LegacyAssetMappingResult Materialize(
        LegacyAssetLayout layout,
        CancellationToken cancellationToken = default,
        bool verifyExistingContent = false)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var warnings = new List<string>(layout.Warnings);
        var failures = new List<RepairFailure>();
        var copied = 0;
        var existing = 0;
        var missingSources = 0;
        var missingSamples = new List<string>();

        if (!layout.RequiresMapping)
            return new LegacyAssetMappingResult(0, 0, 0, warnings, failures);

        var targets = new List<string>(2);
        if (layout.VirtualDirectory is not null)
            targets.Add(layout.VirtualDirectory);
        if (layout.ResourcesDirectory is not null)
            targets.Add(layout.ResourcesDirectory);

        if (layout.Entries.Count == 0)
            warnings.Add("资源索引没有可映射的资源对象。");

        foreach (var entry in layout.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var source = Path.Combine(
                layout.ObjectsDirectory,
                entry.Hash[..2],
                entry.Hash);

            foreach (var target in targets)
            {
                var destination = PathUtility.CombineUnder(target, entry.Name);
                if (destination is null)
                {
                    warnings.Add($"资源名称无效，已跳过：{entry.Name}");
                    continue;
                }

                try
                {
                    var destinationInfo = new FileInfo(destination);
                    if (destinationInfo.Exists && destinationInfo.Length == entry.Size)
                    {
                        if (!verifyExistingContent ||
                            FileIntegrity.Matches(destination, entry.Size, entry.Hash))
                        {
                            existing++;
                            continue;
                        }
                    }

                    var sourceInfo = new FileInfo(source);
                    if (!sourceInfo.Exists)
                    {
                        missingSources++;
                        if (missingSamples.Count < 5)
                            missingSamples.Add(entry.Name);
                        continue;
                    }

                    if (sourceInfo.Length != entry.Size)
                    {
                        failures.Add(new RepairFailure(
                            source,
                            "旧版资源",
                            $"资源对象大小与索引不符（{sourceInfo.Length} != {entry.Size}），可能已损坏。"));
                        continue;
                    }

                    var directory = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrWhiteSpace(directory))
                        Directory.CreateDirectory(directory);

                    File.Copy(source, destination, overwrite: true);
                    copied++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                               NotSupportedException or ArgumentException or
                                               PathTooLongException)
                {
                    failures.Add(new RepairFailure(
                        destination,
                        "旧版资源",
                        ex.Message));
                }
            }
        }

        if (missingSources > 0)
        {
            var sample = missingSamples.Count == 0
                ? string.Empty
                : $"（例如：{string.Join("、", missingSamples)}）";
            warnings.Add(
                $"有 {missingSources} 个资源对象不存在，无法复制到旧版资源目录{sample}。");
        }

        return new LegacyAssetMappingResult(
            copied,
            existing,
            missingSources,
            warnings.Distinct(StringComparer.Ordinal).ToList(),
            failures);
    }
}
