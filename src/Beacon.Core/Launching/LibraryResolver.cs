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
        ArgumentNullException.ThrowIfNull(librariesDirectory);
        ArgumentNullException.ThrowIfNull(ruleContext);

        var result = new List<ResolvedLibrary>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in definition.Libraries)
        {
            if (library.ValueKind != JsonValueKind.Object)
                continue;

            if (library.TryGetProperty("rules", out var rules) &&
                !RuleEvaluator.IsAllowed(rules, ruleContext))
            {
                continue;
            }

            var name = GetString(library, "name");
            var isNative = NativeClassifier.IsNativeName(name);
            if (isNative && !NativeClassifier.MatchesCurrentArchitecture(name))
                continue;

            var relativePath = ResolveArtifactPath(library);
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                if (!string.IsNullOrWhiteSpace(name))
                    warn?.Invoke($"无法解析库路径：{name}");
                continue;
            }

            var fullPath = GameFileLayout.CombineUnder(librariesDirectory, relativePath);
            if (fullPath is null)
            {
                warn?.Invoke($"库路径无效，已跳过：{relativePath}");
                continue;
            }

            if (!seenPaths.Add(fullPath))
                continue;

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

        return result;
    }

    public static string? ResolveArtifactPath(JsonElement library)
    {
        if (library.TryGetProperty("downloads", out var downloads) &&
            downloads.ValueKind == JsonValueKind.Object &&
            downloads.TryGetProperty("artifact", out var artifact) &&
            artifact.ValueKind == JsonValueKind.Object &&
            GetString(artifact, "path") is { Length: > 0 } path)
        {
            return path;
        }

        var name = GetString(library, "name");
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
            url = GetString(artifact, "url");
            sha1 = GetString(artifact, "sha1");
            size = GetLong(artifact, "size");
        }

        sha1 ??= GetString(library, "sha1");
        size ??= GetLong(library, "size");

        if (string.IsNullOrWhiteSpace(url))
        {
            var baseUrl = GetString(library, "url");
            if (string.IsNullOrWhiteSpace(baseUrl))
                baseUrl = DefaultLibrariesUrl;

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

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? GetLong(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;
}
