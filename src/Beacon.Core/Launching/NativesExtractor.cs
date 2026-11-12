using System.IO.Compression;

namespace Beacon.Core.Launching;

public static class NativesExtractor
{
    public static int Extract(
        IEnumerable<ClasspathEntry> nativeJars,
        string destination,
        bool modernLayout = false)
    {
        ArgumentNullException.ThrowIfNull(nativeJars);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        var jars = nativeJars as IReadOnlyList<ClasspathEntry> ?? nativeJars.ToList();
        var root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        var extracted = 0;

        // 26.x 起：java.library.path 指向 <natives>/java，核心 lwjgl.dll 必须平铺在这里；
        // 其他 LWJGL 本地库由游戏通过 SharedLibraryExtractPath 从 classpath 解压。
        if (modernLayout)
            extracted += ExtractModernCore(jars, root);

        foreach (var jar in jars)
        {
            if (!jar.Exists)
                throw new GameLaunchException($"本地库不存在，无法解压：{jar.Path}");

            try
            {
                using var archive = ZipFile.OpenRead(jar.Path);
                foreach (var entry in archive.Entries)
                {
                    if (IsDirectoryEntry(entry) || IsMetadataEntry(entry))
                        continue;

                    var relativePath = entry.FullName.Replace('\\', '/');
                    if (Path.IsPathRooted(relativePath))
                    {
                        throw new GameLaunchException(
                            $"本地库包含绝对路径条目，已拒绝解压：{jar.Path} :: {entry.FullName}");
                    }

                    var targetPath = Path.GetFullPath(Path.Combine(
                        root,
                        relativePath.Replace('/', Path.DirectorySeparatorChar)));

                    // Zip Slip guard: the final path must stay under the natives directory.
                    if (!targetPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new GameLaunchException(
                            $"本地库包含越界路径条目，已拒绝解压：{jar.Path} :: {entry.FullName}");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

                    using var input = entry.Open();
                    using var output = new FileStream(
                        targetPath,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.Read);
                    input.CopyTo(output);
                    extracted++;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                throw new GameLaunchException($"无法解压本地库：{jar.Path}", ex);
            }
        }

        return extracted;
    }

    private static int ExtractModernCore(
        IReadOnlyList<ClasspathEntry> nativeJars,
        string root)
    {
        var core = nativeJars.FirstOrDefault(IsCoreLwjglNative)
            ?? throw new GameLaunchException(
                "找不到 LWJGL 核心本地库（org.lwjgl:lwjgl:natives-*），无法启动该版本。");

        if (!core.Exists)
            throw new GameLaunchException($"本地库不存在，无法解压：{core.Path}");

        var javaDirectory = Path.Combine(root, "java");
        Directory.CreateDirectory(javaDirectory);
        Directory.CreateDirectory(Path.Combine(root, "lwjgl"));
        Directory.CreateDirectory(Path.Combine(root, "jna"));
        Directory.CreateDirectory(Path.Combine(root, "netty"));

        var extracted = 0;

        try
        {
            using var archive = ZipFile.OpenRead(core.Path);
            foreach (var entry in archive.Entries)
            {
                if (IsDirectoryEntry(entry) || IsMetadataEntry(entry))
                    continue;

                var name = Path.GetFileName(entry.FullName.Replace('\\', '/'));
                if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
                    continue;

                var targetPath = Path.Combine(javaDirectory, name);
                using var input = entry.Open();
                using var output = new FileStream(
                    targetPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.Read);
                input.CopyTo(output);
                extracted++;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new GameLaunchException($"无法解压 LWJGL 核心本地库：{core.Path}", ex);
        }

        return extracted;
    }

    private static bool IsCoreLwjglNative(ClasspathEntry entry)
    {
        var path = entry.Path.Replace('\\', '/');
        return path.Contains("/org/lwjgl/lwjgl/", StringComparison.OrdinalIgnoreCase) &&
               path.Contains("-natives-", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDirectoryEntry(ZipArchiveEntry entry) =>
        entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');

    private static bool IsMetadataEntry(ZipArchiveEntry entry)
    {
        var name = entry.FullName.Replace('\\', '/');
        return name.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase);
    }
}
