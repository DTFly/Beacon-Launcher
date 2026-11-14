using Beacon.Core.Utilities;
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

        var id = root.GetString("id") ?? folderName;
        var mainClass = root.GetString("mainClass");

        var libraries = new List<JsonElement>();
        var libraryNames = new List<string>();
        if (root.TryGetProperty("libraries", out var libraryArray) && libraryArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var library in libraryArray.EnumerateArray())
            {
                libraries.Add(library);
                var name = library.GetString("name");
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

        var baseVersion = root.GetString("clientVersion")
            ?? root.GetString("inheritsFrom")
            ?? patches.FirstOrDefault(p => string.Equals(p.Id, "game", StringComparison.OrdinalIgnoreCase))?.Version
            ?? patches.Select(p => p.InheritsFrom).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
            ?? GetJarBaseVersion(root, id)
            ?? id;

        var loader = DetectLoader(libraryNames, mainClass, patchIds);
        var loaderVersion = DetectLoaderVersion(
            loader,
            libraryNames,
            patches,
            FindArgumentValue(root, "--fml.neoForgeVersion"),
            FindArgumentValue(root, "--fml.forgeVersion"));

        var javaMajor = ReadJavaMajor(root);
        var assetIndexId = ReadAssetIndexId(root);
        var assetIndexExists = assetIndexId is not null &&
            File.Exists(Path.Combine(folder.Path, "assets", "indexes", assetIndexId + ".json"));

        var jarName = root.GetString("jar") ?? id;
        var jarFileName = jarName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
            ? jarName
            : jarName + ".jar";
        var clientJarExists = FileExistsUnder(versionDirectory, jarFileName) ||
            FileExistsUnder(versionDirectory, folderName + ".jar");

        var librariesRoot = Path.Combine(folder.Path, "libraries");
        var ruleContext = new RuleContext(hasCustomResolution: false);
        var resolvedLibraries = LibraryResolver.ResolveElements(
            libraries,
            librariesRoot,
            ruleContext);
        var applicableLibraries = resolvedLibraries.Count;
        var missingLibraries = resolvedLibraries.Count(library => !File.Exists(library.Path));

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
                patch.GetString("id"),
                patch.GetString("version"),
                patch.GetString("inheritsFrom")));
        }

        return result;
    }

    private static string? GetJarBaseVersion(JsonElement root, string id)
    {
        var jar = root.GetString("jar");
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
        IReadOnlyList<PatchInfo> patches,
        string? neoForgeArgumentVersion,
        string? forgeArgumentVersion)
    {
        return loader switch
        {
            LoaderKind.Fabric => PatchVersion(patches, "fabric") ?? FindLibraryVersion(libraryNames, "net.fabricmc:fabric-loader"),
            LoaderKind.Quilt => PatchVersion(patches, "quilt") ?? FindLibraryVersion(libraryNames, "org.quiltmc:quilt-loader"),
            LoaderKind.NeoForge => PatchVersion(patches, "neoforge") ??
                FindLibraryVersion(libraryNames, "net.neoforged:neoforge") ??
                neoForgeArgumentVersion ??
                forgeArgumentVersion ??
                TrimMinecraftVersion(FindLibraryVersion(libraryNames, "net.neoforged:forge")),
            LoaderKind.Forge => PatchVersion(patches, "forge") ??
                TrimMinecraftVersion(
                    FindLibraryVersion(libraryNames, "net.minecraftforge:forge") ??
                    FindLibraryVersion(libraryNames, "net.minecraftforge:fmlloader")) ??
                forgeArgumentVersion,
            _ => null,
        };
    }

    private static string? FindArgumentValue(JsonElement root, string name)
    {
        if (root.TryGetProperty("arguments", out var arguments) &&
            arguments.ValueKind == JsonValueKind.Object &&
            arguments.TryGetProperty("game", out var game) &&
            game.ValueKind == JsonValueKind.Array)
        {
            string? pending = null;
            foreach (var entry in game.EnumerateArray())
            {
                foreach (var value in EnumerateArgumentStrings(entry))
                {
                    if (pending is not null)
                        return value;

                    if (string.Equals(value, name, StringComparison.OrdinalIgnoreCase))
                        pending = name;
                }
            }
        }

        var legacy = root.GetString("minecraftArguments");
        if (string.IsNullOrWhiteSpace(legacy))
            return null;

        var parts = legacy.Split(
            [' ', '\t', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var index = 0; index < parts.Length - 1; index++)
        {
            if (string.Equals(parts[index], name, StringComparison.OrdinalIgnoreCase))
                return parts[index + 1];
        }

        return null;
    }

    private static IEnumerable<string> EnumerateArgumentStrings(JsonElement entry)
    {
        if (entry.ValueKind == JsonValueKind.String)
        {
            if (entry.GetString() is { } text)
                yield return text;
            yield break;
        }

        if (entry.ValueKind != JsonValueKind.Object ||
            !entry.TryGetProperty("value", out var value))
        {
            yield break;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            if (value.GetString() is { } text)
                yield return text;
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
                    yield return text;
            }
        }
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
                return PathUtility.StripMavenExtension(parts[2]);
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
                return JsonElementReader.GetIdLike(assetIndex, "id");

            return JsonElementReader.GetIdLike(assetIndex);
        }

        return root.GetString("assets");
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

    private sealed record PatchInfo(string? Id, string? Version, string? InheritsFrom);
}
