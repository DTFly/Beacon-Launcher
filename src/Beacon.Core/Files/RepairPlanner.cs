using Beacon.Core.Utilities;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Beacon.Core.Configuration;
using Beacon.Core.GameFolders;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Files;

public sealed record AssetIndexInfo(
    string Id,
    string Path,
    string? Url,
    string? Sha1,
    long? Size);

public sealed record RepairPlan(
    string FolderId,
    string FolderName,
    string FolderPath,
    string VersionName,
    string AssetsDirectory,
    string LibrariesDirectory,
    MirrorMode DefaultMirror,
    AssetIndexInfo? AssetIndex,
    RepairItem? AssetIndexItem,
    IReadOnlyList<RepairItem> Items,
    IReadOnlyList<RepairIssue> Issues,
    IReadOnlyList<string> Warnings);

public sealed class RepairPlanner
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly GameFolderService _folderService;
    private readonly VersionScanner _scanner;
    private readonly GlobalSettingsService _settingsService;

    public RepairPlanner(
        GameFolderService folderService,
        VersionScanner scanner,
        ConfigService configService)
    {
        _folderService = folderService ?? throw new ArgumentNullException(nameof(folderService));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _settingsService = new GlobalSettingsService(
            configService ?? throw new ArgumentNullException(nameof(configService)));
    }

    public RepairPlan CreatePlan(string folderIdOrPath, string versionNameOrId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderIdOrPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionNameOrId);

        var folder = _folderService.FindFolder(folderIdOrPath)
            ?? throw new RepairException($"找不到游戏文件夹：{folderIdOrPath}");

        if (!folder.Exists)
            throw new RepairException($"游戏文件夹不可用：{folder.Path}");

        var scan = _scanner.Scan(folder);
        var summary = scan.Versions.FirstOrDefault(v =>
                          string.Equals(v.FolderName, versionNameOrId, StringComparison.OrdinalIgnoreCase))
                      ?? scan.Versions.FirstOrDefault(v =>
                          string.Equals(v.VersionId, versionNameOrId, StringComparison.OrdinalIgnoreCase));

        if (summary is null)
        {
            var available = scan.Versions.Count == 0
                ? "无"
                : string.Join("、", scan.Versions.Select(v => v.FolderName));
            throw new RepairException(
                $"在文件夹 {folder.Name} 中找不到版本 {versionNameOrId}。可用版本：{available}");
        }

        return CreatePlan(folder, summary);
    }

    public RepairPlan CreatePlan(GameFolder folder, VersionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(summary);

        var settings = _settingsService.Get();
        GlobalSettingsService.Normalize(settings);
        GlobalSettingsService.Validate(settings);

        var definition = new VersionRepository(folder.Path).Load(summary);
        var assetsDirectory = Path.GetFullPath(Path.Combine(folder.Path, "assets"));
        var librariesDirectory = Path.GetFullPath(Path.Combine(folder.Path, "libraries"));

        var items = new List<RepairItem>();
        var issues = new List<RepairIssue>();
        var warnings = new List<string>();
        var seenItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenIssues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Warn(string message)
        {
            if (warnings.Contains(message, StringComparer.Ordinal))
                return;
            warnings.Add(message);
        }

        void Issue(string path, RepairItemKind kind, string message)
        {
            var key = path + "\n" + message;
            if (seenIssues.Add(key))
                issues.Add(new RepairIssue(path, kind, message));
        }

        void AddItem(RepairItem item)
        {
            if (seenItems.Add(item.Path))
                items.Add(item);
        }

        var ruleContext = new RuleContext(hasCustomResolution: true);

        var clientJarPath = GameFileLayout.ResolveClientJarPath(folder, summary, definition);
        AddItem(new RepairItem(
            clientJarPath,
            RepairItemKind.ClientJar,
            definition.ClientJarUrl,
            definition.ClientJarSha1,
            definition.ClientJarSize,
            "客户端 Jar"));

        if (!File.Exists(clientJarPath) && string.IsNullOrWhiteSpace(definition.ClientJarUrl))
            Issue(clientJarPath, RepairItemKind.ClientJar, "客户端 Jar 缺失，且版本 JSON 没有下载地址。");

        foreach (var library in LibraryResolver.Resolve(
                     definition,
                     librariesDirectory,
                     ruleContext,
                     Warn))
        {
            AddItem(new RepairItem(
                library.Path,
                library.IsNative ? RepairItemKind.Native : RepairItemKind.Library,
                library.Url,
                library.Sha1,
                library.Size,
                library.Name));
        }

        AddImplicitForgeLibraries(summary, librariesDirectory, AddItem);
        AddImplicitNeoForgeLibraries(definition, summary, librariesDirectory, AddItem);
        RestoreLoaderClientJar(definition, summary, librariesDirectory, Warn, Issue);

        if (definition.Logging is { } logging)
        {
            if (!GameFileLayout.IsSafeFileId(logging.FileId))
            {
                Warn("日志配置的文件 ID 无效，已跳过。");
            }
            else
            {
                var loggingPath = Path.Combine(assetsDirectory, "log_configs", logging.FileId!);
                AddItem(new RepairItem(
                    loggingPath,
                    RepairItemKind.LoggingConfig,
                    logging.Url,
                    logging.Sha1,
                    logging.Size,
                    logging.FileId!));

                if (!File.Exists(loggingPath) && string.IsNullOrWhiteSpace(logging.Url))
                    Issue(loggingPath, RepairItemKind.LoggingConfig, "日志配置缺失，且版本 JSON 没有下载地址。");
            }
        }

        AssetIndexInfo? assetIndex = null;
        RepairItem? assetIndexItem = null;
        var assetIndexId = definition.AssetIndexId ?? definition.Assets;

        if (string.IsNullOrWhiteSpace(assetIndexId))
        {
            Warn("版本 JSON 没有声明资源索引（assetIndex/assets）。");
        }
        else if (!GameFileLayout.IsSafeFileId(assetIndexId))
        {
            Warn($"资源索引 ID 无效，已跳过：{assetIndexId}");
        }
        else
        {
            var indexPath = Path.Combine(assetsDirectory, "indexes", assetIndexId + ".json");
            assetIndex = new AssetIndexInfo(
                assetIndexId,
                indexPath,
                definition.AssetIndexUrl,
                definition.AssetIndexSha1,
                definition.AssetIndexSize);

            if (!FileIntegrity.Matches(indexPath, definition.AssetIndexSize, definition.AssetIndexSha1))
            {
                if (!string.IsNullOrWhiteSpace(definition.AssetIndexUrl))
                {
                    assetIndexItem = new RepairItem(
                        indexPath,
                        RepairItemKind.AssetIndex,
                        definition.AssetIndexUrl,
                        definition.AssetIndexSha1,
                        definition.AssetIndexSize,
                        assetIndexId + ".json");
                }
                else
                {
                    Issue(indexPath, RepairItemKind.AssetIndex, "资源索引缺失或损坏，且版本 JSON 没有下载地址。");
                }
            }
        }

        return new RepairPlan(
            FolderId: folder.Id,
            FolderName: folder.Name,
            FolderPath: folder.Path,
            VersionName: summary.FolderName,
            AssetsDirectory: assetsDirectory,
            LibrariesDirectory: librariesDirectory,
            DefaultMirror: MirrorResolver.Parse(settings.Mirror),
            AssetIndex: assetIndex,
            AssetIndexItem: assetIndexItem,
            Items: items,
            Issues: issues,
            Warnings: warnings);
    }

    private static void RestoreLoaderClientJar(
        VersionDefinition definition,
        VersionSummary summary,
        string librariesDirectory,
        Action<string> warn,
        Action<string, RepairItemKind, string> issue)
    {
        if (summary.Loader == LoaderKind.Forge && IsLegacyForgeLoaderVersion(summary.LoaderVersion))
            return;

        // NeoForge 1.20.1 使用 net.neoforged:forge 旧坐标，安装器不会
        // 生成 net/neoforged/neoforge/<version>/neoforge-<version>-client.jar。
        if (summary.Loader == LoaderKind.NeoForge &&
            string.Equals(summary.BaseVersion, "1.20.1", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (summary.Loader == LoaderKind.NeoForge)
        {
            var neoForgeVersion = FindNeoForgeVersion(definition, summary);
            if (neoForgeVersion is not null &&
                int.TryParse(neoForgeVersion.Split('.')[0], out var major) &&
                major >= 26)
            {
                // NeoForge 26 起安装器不再生成独立的 client jar。
                return;
            }
        }

        string expectedPath;
        string loaderRoot;
        string versionPrefix;
        string filePattern;
        string loaderName;

        if (summary.Loader == LoaderKind.Forge &&
            !string.IsNullOrWhiteSpace(summary.BaseVersion) &&
            !string.IsNullOrWhiteSpace(summary.LoaderVersion))
        {
            var version = $"{summary.BaseVersion}-{summary.LoaderVersion}";
            loaderRoot = Path.Combine(librariesDirectory, "net", "minecraftforge", "forge");
            expectedPath = Path.Combine(loaderRoot, version, $"forge-{version}-client.jar");
            versionPrefix = summary.BaseVersion + "-";
            filePattern = "forge-*-client.jar";
            loaderName = "Forge";
        }
        else if (summary.Loader == LoaderKind.NeoForge)
        {
            var version = FindNeoForgeVersion(definition, summary);
            if (string.IsNullOrWhiteSpace(version) || !GameFileLayout.IsSafeFileId(version))
                return;

            var parts = version.Split('.');
            if (parts.Length < 2)
                return;

            loaderRoot = Path.Combine(librariesDirectory, "net", "neoforged", "neoforge");
            expectedPath = Path.Combine(loaderRoot, version, $"neoforge-{version}-client.jar");
            versionPrefix = $"{parts[0]}.{parts[1]}.";
            filePattern = "neoforge-*-client.jar";
            loaderName = "NeoForge";
        }
        else
        {
            return;
        }

        if (File.Exists(expectedPath))
            return;

        var source = FindCompatibleClientJar(
            loaderRoot,
            versionPrefix,
            filePattern,
            isNeoForge: summary.Loader == LoaderKind.NeoForge);

        if (source is null)
        {
            issue(
                expectedPath,
                RepairItemKind.Library,
                $"缺少 {loaderName} 安装器生成的 client jar；Maven 不提供该文件，" +
                $"请用官方安装器重装 {loaderName}。");
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(expectedPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            File.Copy(source, expectedPath, overwrite: false);
            warn(
                $"缺少 {loaderName} 安装器生成的 client jar，已复用 " +
                $"{Path.GetFileName(source)}；如启动异常，请用官方安装器重装。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            issue(
                expectedPath,
                RepairItemKind.Library,
                $"复制 {loaderName} client jar 失败：{ex.Message}");
        }
    }

    private static bool IsLegacyForgeLoaderVersion(string? loaderVersion) =>
        int.TryParse(loaderVersion?.Split('.')[0], out var major) && major < 25;

    private static string? FindCompatibleClientJar(
        string loaderRoot,
        string versionPrefix,
        string filePattern,
        bool isNeoForge)
    {
        if (!Directory.Exists(loaderRoot))
            return null;

        var candidates = new List<(Version Version, string Path)>();
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(loaderRoot))
            {
                var directoryName = Path.GetFileName(directory);
                if (!directoryName.StartsWith(versionPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                var versionText = isNeoForge
                    ? directoryName
                    : directoryName[versionPrefix.Length..];

                if (!Version.TryParse(versionText, out var version))
                    continue;

                foreach (var file in Directory.EnumerateFiles(directory, filePattern))
                {
                    if (!PathUtility.IsZipArchive(file))
                        continue;

                    candidates.Add((version, file));
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return candidates
            .OrderByDescending(candidate => candidate.Version)
            .Select(candidate => candidate.Path)
            .FirstOrDefault();
    }

    private static void AddImplicitForgeLibraries(
        VersionSummary summary,
        string librariesDirectory,
        Action<RepairItem> addItem)
    {
        if (summary.Loader != LoaderKind.Forge ||
            string.IsNullOrWhiteSpace(summary.BaseVersion) ||
            string.IsNullOrWhiteSpace(summary.LoaderVersion))
        {
            return;
        }

        // 这些拆分库从 Forge 37（1.17）开始发布；更早的 Forge 把它们放在
        // universal jar 内，按相同坐标拼 URL 会得到不存在的文件。
        var majorText = summary.LoaderVersion.Split('.')[0];
        if (!int.TryParse(majorText, out var major) || major < 37)
            return;

        var version = $"{summary.BaseVersion}-{summary.LoaderVersion}";
        var artifacts = new (string Name, string? Classifier)[]
        {
            ("fmlcore", null),
            ("javafmllanguage", null),
            ("lowcodelanguage", null),
            ("mclanguage", null),
            ("forge", "universal"),
        };

        foreach (var (name, classifier) in artifacts)
        {
            var suffix = classifier is null ? string.Empty : "-" + classifier;
            var relativePath =
                $"net/minecraftforge/{name}/{version}/{name}-{version}{suffix}.jar";
            var fullPath = GameFileLayout.CombineUnder(librariesDirectory, relativePath);
            if (fullPath is null)
                continue;

            addItem(new RepairItem(
                fullPath,
                RepairItemKind.Library,
                $"https://maven.minecraftforge.net/{relativePath}",
                Sha1: null,
                Size: null,
                DisplayName: $"net.minecraftforge:{name}:{version}{suffix}"));
        }
    }

    private static void AddImplicitNeoForgeLibraries(
        VersionDefinition definition,
        VersionSummary summary,
        string librariesDirectory,
        Action<RepairItem> addItem)
    {
        if (summary.Loader != LoaderKind.NeoForge)
            return;

        // NeoForge 1.20.1 使用 net.neoforged:forge 的旧坐标，不发布
        // net.neoforged:neoforge 的 universal jar。
        if (string.Equals(summary.BaseVersion, "1.20.1", StringComparison.OrdinalIgnoreCase))
            return;

        var version = FindNeoForgeVersion(definition, summary);
        if (string.IsNullOrWhiteSpace(version) || !GameFileLayout.IsSafeFileId(version))
            return;

        var relativePath =
            $"net/neoforged/neoforge/{version}/neoforge-{version}-universal.jar";
        var fullPath = GameFileLayout.CombineUnder(librariesDirectory, relativePath);
        if (fullPath is null)
            return;

        addItem(new RepairItem(
            fullPath,
            RepairItemKind.Library,
            $"https://maven.neoforged.net/releases/{relativePath}",
            Sha1: null,
            Size: null,
            DisplayName: $"net.neoforged:neoforge:{version}:universal"));
    }

    private static string? FindNeoForgeVersion(
        VersionDefinition definition,
        VersionSummary summary)
    {
        if (!string.IsNullOrWhiteSpace(summary.LoaderVersion))
            return summary.LoaderVersion;

        for (var i = 0; i < definition.GameArguments.Count - 1; i++)
        {
            var current = definition.GameArguments[i];
            if (current.ValueKind != JsonValueKind.String ||
                !string.Equals(
                    current.GetString(),
                    "--fml.neoForgeVersion",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var next = definition.GameArguments[i + 1];
            if (next.ValueKind == JsonValueKind.String)
                return next.GetString();
        }

        return null;
    }

    public AssetRepairPlan BuildAssetItems(RepairPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var items = new List<RepairItem>();
        var issues = new List<RepairIssue>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (plan.AssetIndex is null)
            return new AssetRepairPlan(items, issues, warnings);

        if (!File.Exists(plan.AssetIndex.Path))
        {
            issues.Add(new RepairIssue(
                plan.AssetIndex.Path,
                RepairItemKind.AssetIndex,
                "资源索引文件不存在，无法检查资源对象。"));
            return new AssetRepairPlan(items, issues, warnings);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(
                File.ReadAllText(plan.AssetIndex.Path, Encoding.UTF8),
                DocumentOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new RepairException($"资源索引解析失败：{plan.AssetIndex.Path}", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("objects", out var objects) ||
                objects.ValueKind != JsonValueKind.Object)
            {
                throw new RepairException($"资源索引格式无效：{plan.AssetIndex.Path}");
            }

            if (root.TryGetProperty("virtual", out var virtualElement) &&
                virtualElement.ValueKind == JsonValueKind.True)
            {
                warnings.Add("资源索引声明了 virtual；旧版资源目录映射尚未实现（M7 处理）。");
            }

            if (root.TryGetProperty("map_to_resources", out var mapElement) &&
                mapElement.ValueKind == JsonValueKind.True)
            {
                warnings.Add("资源索引声明了 map_to_resources；旧版资源目录映射尚未实现（M7 处理）。");
            }

            foreach (var entry in objects.EnumerateObject())
            {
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

                var destination = Path.Combine(
                    plan.AssetsDirectory,
                    "objects",
                    hash![..2],
                    hash);

                if (!seen.Add(destination))
                    continue;

                items.Add(new RepairItem(
                    destination,
                    RepairItemKind.AssetObject,
                    $"https://resources.download.minecraft.net/{hash[..2]}/{hash}",
                    hash,
                    size,
                    entry.Name));
            }
        }

        return new AssetRepairPlan(items, issues, warnings);
    }

}
