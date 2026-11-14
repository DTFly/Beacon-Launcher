using Beacon.Core.Utilities;
using System.Text.Json;

namespace Beacon.Core.Launching;

internal sealed record ResolvedLibrary(
    string Name,
    string Path,
    string RelativePath,
    string? Url,
    string? Sha1,
    long? Size,
    bool IsNative);

internal static class LibraryResolver
{
    private const string DefaultLibrariesUrl = "https://libraries.minecraft.net/";

    public static IReadOnlyList<ResolvedLibrary> Resolve(
        VersionDefinition definition,
        string librariesDirectory,
        RuleContext ruleContext,
        Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return ResolveElements(definition.Libraries, librariesDirectory, ruleContext, warn);
    }

    public static IReadOnlyList<ResolvedLibrary> ResolveElements(
        IEnumerable<JsonElement> libraries,
        string librariesDirectory,
        RuleContext ruleContext,
        Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(libraries);
        ArgumentNullException.ThrowIfNull(librariesDirectory);
        ArgumentNullException.ThrowIfNull(ruleContext);

        var result = new List<ResolvedLibrary>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in libraries)
        {
            if (library.ValueKind != JsonValueKind.Object)
                continue;

            if (library.TryGetProperty("rules", out var rules) &&
                !RuleEvaluator.IsAllowed(rules, ruleContext))
            {
                continue;
            }

            var name = library.GetString("name");
            var explicitNative = NativeClassifier.IsNativeName(name);
            if (explicitNative && !NativeClassifier.MatchesCurrentArchitecture(name))
                continue;

            var hasNativesMap =
                library.TryGetProperty("natives", out var natives) &&
                natives.ValueKind == JsonValueKind.Object;
            var hasArtifact =
                library.TryGetProperty("downloads", out var downloads) &&
                downloads.ValueKind == JsonValueKind.Object &&
                downloads.TryGetProperty("artifact", out var artifact) &&
                artifact.ValueKind == JsonValueKind.Object;

            // 旧版库（例如 jinput/lwjgl 2）只有 downloads.classifiers，
            // 没有基础 artifact；不能按名字拼出一个不存在的 .jar。
            if (hasArtifact || !hasNativesMap)
            {
                AddResolved(
                    library,
                    name,
                    ResolveArtifactPath(library),
                    explicitNative,
                    librariesDirectory,
                    seenPaths,
                    result,
                    warn);
            }

            if (hasNativesMap)
            {
                var native = ResolveNativeClassifier(
                    library,
                    name,
                    librariesDirectory,
                    ruleContext,
                    warn);
                if (native is not null && seenPaths.Add(native.Path))
                    result.Add(native);
            }
        }

        return result;
    }

    private static void AddResolved(
        JsonElement library,
        string? name,
        string? relativePath,
        bool isNative,
        string librariesDirectory,
        ISet<string> seenPaths,
        ICollection<ResolvedLibrary> result,
        Action<string>? warn)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            if (!string.IsNullOrWhiteSpace(name))
                warn?.Invoke($"无法解析库路径：{name}");
            return;
        }

        var fullPath = GameFileLayout.CombineUnder(librariesDirectory, relativePath);
        if (fullPath is null)
        {
            warn?.Invoke($"库路径无效，已跳过：{relativePath}");
            return;
        }

        if (!seenPaths.Add(fullPath))
            return;

        var (url, sha1, size) = GetDownload(library, relativePath);
        result.Add(new ResolvedLibrary(
            Name: string.IsNullOrWhiteSpace(name) ? relativePath : name,
            Path: fullPath,
            RelativePath: relativePath,
            Url: url,
            Sha1: sha1,
            Size: size,
            IsNative: isNative));
    }

    private static ResolvedLibrary? ResolveNativeClassifier(
        JsonElement library,
        string? name,
        string librariesDirectory,
        RuleContext ruleContext,
        Action<string>? warn)
    {
        if (!library.TryGetProperty("natives", out var natives) ||
            natives.ValueKind != JsonValueKind.Object ||
            !natives.TryGetProperty(ruleContext.OsName, out var classifierValue) ||
            classifierValue.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var classifier = classifierValue.GetString();
        if (string.IsNullOrWhiteSpace(classifier))
            return null;

        classifier = classifier
            .Replace("${arch}", Environment.Is64BitProcess ? "64" : "32",
                StringComparison.OrdinalIgnoreCase);

        if (!NativeClassifier.MatchesClassifier(classifier))
            return null;

        if (!library.TryGetProperty("downloads", out var downloads) ||
            downloads.ValueKind != JsonValueKind.Object ||
            !downloads.TryGetProperty("classifiers", out var classifiers) ||
            classifiers.ValueKind != JsonValueKind.Object ||
            !classifiers.TryGetProperty(classifier, out var artifact) ||
            artifact.ValueKind != JsonValueKind.Object)
        {
            warn?.Invoke($"本地库缺少 {classifier} 分类器：{name}");
            return null;
        }

        var relativePath = artifact.GetString("path");
        if (string.IsNullOrWhiteSpace(relativePath))
            relativePath = ResolveArtifactPath(library);
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            warn?.Invoke($"无法解析本地库路径：{name}");
            return null;
        }

        var fullPath = GameFileLayout.CombineUnder(librariesDirectory, relativePath);
        if (fullPath is null)
        {
            warn?.Invoke($"本地库路径无效，已跳过：{relativePath}");
            return null;
        }

        var url = artifact.GetString("url");
        if (string.IsNullOrWhiteSpace(url))
        {
            var baseUrl = library.GetString("url") ?? DefaultLibrariesUrl;
            url = CombineUrl(baseUrl, relativePath);
        }

        return new ResolvedLibrary(
            Name: string.IsNullOrWhiteSpace(name) ? relativePath : name + ":" + classifier,
            Path: fullPath,
            RelativePath: relativePath,
            Url: url,
            Sha1: artifact.GetString("sha1"),
            Size: artifact.GetNullableLong("size"),
            IsNative: true);
    }

    public static string? ResolveArtifactPath(JsonElement library)
    {
        if (library.TryGetProperty("downloads", out var downloads) &&
            downloads.ValueKind == JsonValueKind.Object &&
            downloads.TryGetProperty("artifact", out var artifact) &&
            artifact.ValueKind == JsonValueKind.Object &&
            artifact.GetString("path") is { Length: > 0 } path)
        {
            return path;
        }

        var name = library.GetString("name");
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var at = name.IndexOf('@');
        if (at >= 0)
            name = name[..at];

        var parts = name.Split(':');
        if (parts.Length < 3 ||
            string.IsNullOrWhiteSpace(parts[0]) ||
            string.IsNullOrWhiteSpace(parts[1]) ||
            string.IsNullOrWhiteSpace(parts[2]))
        {
            return null;
        }

        var classifier = parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3])
            ? "-" + parts[3]
            : string.Empty;

        return $"{parts[0].Replace('.', '/')}/{parts[1]}/{parts[2]}/{parts[1]}-{parts[2]}{classifier}.jar";
    }

    private static (string? Url, string? Sha1, long? Size) GetDownload(
        JsonElement library,
        string relativePath)
    {
        string? url = null;
        string? sha1 = null;
        long? size = null;

        if (library.TryGetProperty("downloads", out var downloads) &&
            downloads.ValueKind == JsonValueKind.Object &&
            downloads.TryGetProperty("artifact", out var artifact) &&
            artifact.ValueKind == JsonValueKind.Object)
        {
            url = artifact.GetString("url");
            sha1 = artifact.GetString("sha1");
            size = artifact.GetNullableLong("size");
        }

        sha1 ??= library.GetString("sha1");
        size ??= library.GetNullableLong("size");

        if (string.IsNullOrWhiteSpace(url))
        {
            var baseUrl = library.GetString("url");
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                var group = library.GetString("name")?.Split(':')[0];
                baseUrl = group switch
                {
                    "net.minecraftforge" => "https://maven.minecraftforge.net/",
                    "net.neoforged" => "https://maven.neoforged.net/releases/",
                    _ => DefaultLibrariesUrl,
                };
            }

            url = CombineUrl(baseUrl, relativePath);
        }

        return (url, sha1, size);
    }

    private static string CombineUrl(string baseUrl, string relativePath)
    {
        var trimmed = baseUrl.Trim();
        if (!trimmed.EndsWith('/'))
            trimmed += "/";

        return trimmed + relativePath.Replace('\\', '/');
    }

}
