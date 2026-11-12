using Beacon.Core.GameFolders;
using Beacon.Core.Versions;

namespace Beacon.Core.Launching;

internal static class GameFileLayout
{
    public static string? CombineUnder(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return null;

        try
        {
            var fullRoot = Path.GetFullPath(root);
            var combined = Path.GetFullPath(
                Path.Combine(fullRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

            return combined.StartsWith(
                fullRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)
                ? combined
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    public static string? NormalizeJarName(string? jar)
    {
        if (string.IsNullOrWhiteSpace(jar))
            return null;

        var trimmed = jar.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\'))
            return null;

        if (!string.Equals(Path.GetFileName(trimmed), trimmed, StringComparison.Ordinal))
            return null;

        var name = trimmed.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(trimmed)
            : trimmed;

        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    public static string ResolveClientJarPath(
        GameFolder folder,
        VersionSummary summary,
        VersionDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(definition);

        var versionDirectory = Path.Combine(folder.Path, "versions", summary.FolderName);
        var candidates = new List<string>();

        void AddCandidate(string directory, string fileName)
        {
            var path = CombineUnder(directory, fileName);
            if (path is not null)
                candidates.Add(path);
        }

        AddCandidate(versionDirectory, summary.FolderName + ".jar");

        var jarName = NormalizeJarName(definition.Jar);
        if (!string.IsNullOrWhiteSpace(jarName))
        {
            var jarFile = jarName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                ? jarName
                : jarName + ".jar";

            AddCandidate(versionDirectory, jarFile);
            AddCandidate(Path.Combine(folder.Path, "versions", jarName), jarFile);
        }

        if (!string.Equals(summary.VersionId, summary.FolderName, StringComparison.OrdinalIgnoreCase) &&
            IsSafeFileId(summary.VersionId))
        {
            AddCandidate(
                Path.Combine(folder.Path, "versions", summary.VersionId),
                summary.VersionId + ".jar");
        }

        if (candidates.Count == 0)
            return Path.Combine(versionDirectory, summary.FolderName + ".jar");

        return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
    }

    public static bool IsSafeFileId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (value is "." or "..")
            return false;

        if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;

        if (value.Contains('/') || value.Contains('\\'))
            return false;

        return string.Equals(Path.GetFileName(value), value, StringComparison.Ordinal);
    }
}
