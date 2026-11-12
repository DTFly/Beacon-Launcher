using System.Text;
using System.Text.Json;
using Beacon.Core.GameFolders;
using Beacon.Core.Launching;

namespace Beacon.Core.Versions;

public sealed class VersionScanner
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly IsolationStore _isolationStore;

    public VersionScanner(IsolationStore isolationStore)
    {
        _isolationStore = isolationStore ?? throw new ArgumentNullException(nameof(isolationStore));
    }

    public VersionScanResult Scan(GameFolder folder)
    {
        var versions = new List<VersionSummary>();
        var errors = new List<VersionScanError>();

        if (!folder.Exists)
        {
            errors.Add(new VersionScanError(folder.Path, folder.Error ?? "游戏文件夹不存在。"));
            return new VersionScanResult(versions, errors);
        }

        var versionsDirectory = folder.VersionDirectory;
        if (!Directory.Exists(versionsDirectory))
            return new VersionScanResult(versions, errors);

        IReadOnlyDictionary<string, string> isolationModes;
        try
        {
            isolationModes = _isolationStore.Load();
        }
        catch (Exception ex) when (ex is JsonException or FormatException or IOException or UnauthorizedAccessException)
        {
            errors.Add(new VersionScanError(_isolationStore.FilePath, $"隔离设置读取失败：{ex.Message}"));
            isolationModes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        string[] versionDirectories;
        try
        {
            versionDirectories = Directory.GetDirectories(versionsDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add(new VersionScanError(versionsDirectory, $"无法读取版本目录：{ex.Message}"));
            return new VersionScanResult(versions, errors);
        }

        foreach (var versionDirectory in versionDirectories
                     .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            var folderName = Path.GetFileName(versionDirectory);
            var versionJson = FindVersionJson(versionDirectory, folderName);
            if (versionJson is null)
            {
                errors.Add(new VersionScanError(versionDirectory, "找不到版本 JSON。"));
                continue;
            }

            try
            {
                versions.Add(ParseVersion(
                    folder,
                    versionDirectory,
                    folderName,
                    versionJson,
                    isolationModes));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or FormatException or ArgumentException)
            {
                errors.Add(new VersionScanError(versionJson, $"版本 JSON 解析失败：{ex.Message}"));
            }
        }

        return new VersionScanResult(
            versions.OrderBy(v => v.FolderName, StringComparer.OrdinalIgnoreCase).ToList(),
            errors);
    }

    private static VersionSummary ParseVersion(
        GameFolder folder,
        string versionDirectory,
        string folderName,
        string versionJsonPath,
        IReadOnlyDictionary<string, string> isolationModes)
    {
        var json = File.ReadAllText(versionJsonPath, Encoding.UTF8);
        using var document = JsonDocument.Parse(json, DocumentOptions);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("版本 JSON 根节点不是对象。");

        var id = GetString(root, "id") ?? folderName;
        var mainClass = GetString(root, "mainClass");

        var libraries = new List<JsonElement>();
        var libraryNames = new List<string>();
        if (root.TryGetProperty("libraries", out var libraryArray) && libraryArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var library in libraryArray.EnumerateArray())
            {
                libraries.Add(library);
                var name = GetString(library, "name");
                if (!string.IsNullOrWhiteSpace(name))
                    libraryNames.Add(name);
            }
        }

        if (mainClass is null &&
            !root.TryGetProperty("inheritsFrom", out _) &&
            !root.TryGetProperty("patches", out _) &&
            libraries.Count == 0)
        {
            throw new FormatException("不是有效的版本 JSON。");
        }

        var patches = ReadPatches(root);
        var patchIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var patch in patches)
        {
            if (!string.IsNullOrWhiteSpace(patch.Id))
                patchIds.Add(patch.Id);
        }

        var baseVersion = GetString(root, "clientVersion")
            ?? GetString(root, "inheritsFrom")
            ?? patches.FirstOrDefault(p => string.Equals(p.Id, "game", StringComparison.OrdinalIgnoreCase))?.Version
            ?? patches.Select(p => p.InheritsFrom).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
            ?? GetJarBaseVersion(root, id)
            ?? id;

        var loader = DetectLoader(libraryNames, mainClass, patchIds);
        var loaderVersion = DetectLoaderVersion(loader, libraryNames, patches);

        var javaMajor = ReadJavaMajor(root);
        var assetIndexId = ReadAssetIndexId(root);
        var assetIndexExists = assetIndexId is not null &&
            File.Exists(Path.Combine(folder.Path, "assets", "indexes", assetIndexId + ".json"));

        var jarName = GetString(root, "jar") ?? id;
        var jarFileName = jarName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
            ? jarName
            : jarName + ".jar";
        var clientJarExists = FileExistsUnder(versionDirectory, jarFileName) ||
            FileExistsUnder(versionDirectory, folderName + ".jar");

        var librariesRoot = Path.Combine(folder.Path, "libraries");
        var applicableLibraries = 0;
        var missingLibraries = 0;
        var ruleContext = new RuleContext(hasCustomResolution: false);
        foreach (var library in libraries)
        {
            if (library.TryGetProperty("rules", out var rules) &&
                !RuleEvaluator.IsAllowed(rules, ruleContext))
            {
                continue;
            }

            var name = GetString(library, "name");
            if (NativeClassifier.IsNativeName(name) &&
                !NativeClassifier.MatchesCurrentArchitecture(name))
            {
                continue;
            }

            var relativePath = ResolveArtifactPath(library);
            if (relativePath is null)
                continue;

            applicableLibraries++;
            if (!LibraryFileExists(librariesRoot, relativePath))
                missingLibraries++;
        }

        var isolationKey = $"{folder.Id}/{folderName}";
        var configuredIsolationMode = isolationModes.TryGetValue(isolationKey, out var configuredMode)
            ? configuredMode
            : null;
        var isolated = ResolveIsolation(configuredIsolationMode, loader, versionDirectory);

        return new VersionSummary(
            FolderName: folderName,
            VersionId: id,
            BaseVersion: baseVersion,
            Loader: loader,
            LoaderVersion: loaderVersion,
            JavaMajor: javaMajor,
            Isolated: isolated,
            GameDirectory: isolated ? versionDirectory : folder.Path,
            ClientJarExists: clientJarExists,
            AssetIndexExists: assetIndexExists,
            ApplicableLibraries: applicableLibraries,
            MissingLibraries: missingLibraries,
            VersionJsonPath: versionJsonPath);
    }

    private static string? FindVersionJson(string versionDirectory, string folderName)
    {
        var expected = Path.Combine(versionDirectory, folderName + ".json");
        if (File.Exists(expected))
            return expected;

        try
        {
            foreach (var candidate in Directory.EnumerateFiles(versionDirectory, "*.json").Take(50))
            {
                if (LooksLikeVersionJson(candidate))
                    return candidate;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static bool LooksLikeVersionJson(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8), DocumentOptions);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object &&
                   root.TryGetProperty("id", out _) &&
                   (root.TryGetProperty("mainClass", out _) ||
                    root.TryGetProperty("inheritsFrom", out _) ||
                    root.TryGetProperty("patches", out _) ||
                    root.TryGetProperty("libraries", out _));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static List<PatchInfo> ReadPatches(JsonElement root)
    {
        var result = new List<PatchInfo>();
        if (!root.TryGetProperty("patches", out var patches) || patches.ValueKind != JsonValueKind.Array)
            return result;

        foreach (var patch in patches.EnumerateArray())
        {
            result.Add(new PatchInfo(
                GetString(patch, "id"),
                GetString(patch, "version"),
                GetString(patch, "inheritsFrom")));
        }

        return result;
    }

    private static string? GetJarBaseVersion(JsonElement root, string id)
    {
        var jar = GetString(root, "jar");
        return jar is not null && !string.Equals(jar, id, StringComparison.OrdinalIgnoreCase)
            ? jar
            : null;
    }

    private static LoaderKind DetectLoader(
        IReadOnlyList<string> libraryNames,
        string? mainClass,
        IReadOnlySet<string> patchIds)
    {
        bool HasLibraryPrefix(string prefix) =>
            libraryNames.Any(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

        if (HasLibraryPrefix("net.fabricmc:fabric-loader:") ||
            patchIds.Contains("fabric") ||
            mainClass?.Contains("net.fabricmc.loader", StringComparison.OrdinalIgnoreCase) == true)
        {
            return LoaderKind.Fabric;
        }

        if (HasLibraryPrefix("org.quiltmc:quilt-loader:") ||
            patchIds.Contains("quilt") ||
            mainClass?.Contains("org.quiltmc", StringComparison.OrdinalIgnoreCase) == true)
        {
            return LoaderKind.Quilt;
        }

        if (HasLibraryPrefix("net.neoforged") || patchIds.Contains("neoforge"))
            return LoaderKind.NeoForge;

        if (HasLibraryPrefix("net.minecraftforge") || patchIds.Contains("forge"))
            return LoaderKind.Forge;

        return LoaderKind.Vanilla;
    }

    private static string? DetectLoaderVersion(
        LoaderKind loader,
        IReadOnlyList<string> libraryNames,
        IReadOnlyList<PatchInfo> patches)
    {
        return loader switch
        {
            LoaderKind.Fabric => PatchVersion(patches, "fabric") ?? FindLibraryVersion(libraryNames, "net.fabricmc:fabric-loader"),
            LoaderKind.Quilt => PatchVersion(patches, "quilt") ?? FindLibraryVersion(libraryNames, "org.quiltmc:quilt-loader"),
            LoaderKind.NeoForge => PatchVersion(patches, "neoforge") ?? FindLibraryVersion(libraryNames, "net.neoforged:neoforge"),
            LoaderKind.Forge => PatchVersion(patches, "forge") ??
                TrimMinecraftVersion(
                    FindLibraryVersion(libraryNames, "net.minecraftforge:forge") ??
                    FindLibraryVersion(libraryNames, "net.minecraftforge:fmlloader")),
            _ => null,
        };
    }

    private static string? PatchVersion(IReadOnlyList<PatchInfo> patches, string id) =>
        patches.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))?.Version;

    private static string? FindLibraryVersion(IReadOnlyList<string> libraryNames, string prefix)
    {
        foreach (var name in libraryNames)
        {
            if (!name.StartsWith(prefix + ":", StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = name.Split(':');
            if (parts.Length >= 3)
                return StripExtension(parts[2]);
        }

        return null;
    }

    private static string? TrimMinecraftVersion(string? forgeVersion)
    {
        if (string.IsNullOrWhiteSpace(forgeVersion))
            return null;

        var dash = forgeVersion.IndexOf('-');
        return dash >= 0 ? forgeVersion[(dash + 1)..] : forgeVersion;
    }

    private static string? StripExtension(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return null;

        var at = version.IndexOf('@');
        return at >= 0 ? version[..at] : version;
    }

    private static int? ReadJavaMajor(JsonElement root)
    {
        if (!root.TryGetProperty("javaVersion", out var javaVersion) ||
            javaVersion.ValueKind != JsonValueKind.Object ||
            !javaVersion.TryGetProperty("majorVersion", out var majorVersion) ||
            !majorVersion.TryGetInt32(out var major))
        {
            return null;
        }

        return major;
    }

    private static string? ReadAssetIndexId(JsonElement root)
    {
        if (root.TryGetProperty("assetIndex", out var assetIndex))
        {
            if (assetIndex.ValueKind == JsonValueKind.Object)
                return GetIdLike(assetIndex, "id");

            return GetIdLike(assetIndex);
        }

        return GetString(root, "assets");
    }

    private static string? ResolveArtifactPath(JsonElement library)
    {
        if (library.TryGetProperty("downloads", out var downloads) &&
            downloads.ValueKind == JsonValueKind.Object &&
            downloads.TryGetProperty("artifact", out var artifact) &&
            artifact.ValueKind == JsonValueKind.Object &&
            artifact.TryGetProperty("path", out var artifactPath) &&
            artifactPath.ValueKind == JsonValueKind.String)
        {
            return artifactPath.GetString();
        }

        var name = GetString(library, "name");
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var at = name.IndexOf('@');
        if (at >= 0)
            name = name[..at];

        var parts = name.Split(':');
        if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[0]) ||
            string.IsNullOrWhiteSpace(parts[1]) || string.IsNullOrWhiteSpace(parts[2]))
        {
            return null;
        }

        var classifier = parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3])
            ? "-" + parts[3]
            : string.Empty;

        return $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{parts[1]}-{parts[2]}{classifier}.jar";
    }

    private static bool LibraryFileExists(string librariesRoot, string relativePath)
    {
        try
        {
            var root = Path.GetFullPath(librariesRoot);
            var fullPath = Path.GetFullPath(
                Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

            if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;

            return File.Exists(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return false;
        }
    }

    private static bool FileExistsUnder(string directory, string fileName)
    {
        try
        {
            var root = Path.GetFullPath(directory);
            var fullPath = Path.GetFullPath(Path.Combine(root, fileName));
            if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;

            return File.Exists(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return false;
        }
    }

    private static bool ResolveIsolation(
        string? configuredMode,
        LoaderKind loader,
        string versionDirectory)
    {
        if (string.Equals(configuredMode, IsolationStore.On, StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(configuredMode, IsolationStore.Off, StringComparison.OrdinalIgnoreCase))
            return false;

        // 没有显式设置的旧实例沿用原来的内容判断，避免升级后突然共用。
        return loader != LoaderKind.Vanilla ||
               HasEntries(Path.Combine(versionDirectory, "mods")) ||
               HasEntries(Path.Combine(versionDirectory, "saves"));
    }

    private static bool HasEntries(string directory)
    {
        try
        {
            return Directory.Exists(directory) &&
                   Directory.EnumerateFileSystemEntries(directory).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetIdLike(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) ? GetIdLike(value) : null;

    private static string? GetIdLike(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };

    private sealed record PatchInfo(string? Id, string? Version, string? InheritsFrom);
}
