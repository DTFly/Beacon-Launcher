using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace Beacon.Core.Java;

public sealed class JavaScanner
{
    private static readonly string[] RegistrySubKeys =
    [
        @"SOFTWARE\JavaSoft\JDK",
        @"SOFTWARE\JavaSoft\JRE",
        @"SOFTWARE\JavaSoft\Java Development Kit",
        @"SOFTWARE\JavaSoft\Java Runtime Environment",
    ];

    private static readonly string[] ProgramFilesJavaFolders =
    [
        "Java",
        "Eclipse Adoptium",
        "Eclipse Foundation",
        "Microsoft",
        "Zulu",
        "BellSoft",
        "Amazon Corretto",
        "Semeru",
        "IBM",
        "AdoptOpenJDK",
        "RedHat",
        "SapMachine",
        "GraalVM",
    ];

    private readonly string? _runtimeDirectory;
    private readonly IReadOnlyList<string> _additionalRoots;

    public JavaScanner(string? runtimeDirectory = null, IEnumerable<string>? additionalRoots = null)
    {
        _runtimeDirectory = runtimeDirectory;
        _additionalRoots = additionalRoots?.Where(r => !string.IsNullOrWhiteSpace(r)).ToList() ?? [];
    }

    public JavaScanResult Scan()
    {
        var candidates = new List<(string Path, string Source)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string? path, string source)
        {
            var normalized = NormalizeJavaExecutable(path);
            if (normalized is null)
                return;

            if (normalized.Contains(@"\Common Files\Oracle\Java\javapath\", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var resolved = ResolveLink(normalized);
            if (seen.Add(resolved))
                candidates.Add((resolved, source));
        }

        AddEnvironmentCandidates(AddCandidate);
        AddRegistryCandidates(AddCandidate);
        AddCommonDirectoryCandidates(AddCandidate);
        AddPathCandidates(AddCandidate);
        AddRuntimeCandidates(AddCandidate);

        foreach (var root in _additionalRoots)
        {
            AddCandidate(Path.Combine(root, "bin", "java.exe"), "测试目录");
            EnumerateChildHomes(root, "测试目录", AddCandidate);
        }

        var javas = new List<JavaInfo>();
        foreach (var (path, source) in candidates)
        {
            var info = Probe(path, source);
            if (info is not null)
                javas.Add(info);
        }

        var result = javas
            .GroupBy(j => j.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(j => j.MajorVersion)
            .ThenByDescending(j => j.Is64Bit)
            .ThenBy(j => j.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var warnings = new List<string>();
        if (result.Count == 0)
            warnings.Add("没有检测到 Java。可以安装 JDK/JRE，或在设置中手动指定 java.exe。");

        return new JavaScanResult(result, warnings);
    }

    public static JavaInfo? Probe(string javaPath, string source)
    {
        var normalized = NormalizeJavaExecutable(javaPath);
        if (normalized is null)
            return null;

        var home = GetJavaHome(normalized);
        var releaseValues = ReadRelease(home);
        var version = GetReleaseValue(releaseValues, "JAVA_VERSION")
            ?? GetReleaseValue(releaseValues, "JAVA_RUNTIME_VERSION");
        var osArch = GetReleaseValue(releaseValues, "OS_ARCH");
        string? processOutput = null;

        var major = JavaVersionParser.ParseMajor(version);
        bool? is64Bit = JavaVersionParser.ParseBitness(osArch);

        if (major is null)
        {
            processOutput = RunVersion(normalized);
            version = JavaVersionParser.ParseVersionFromOutput(processOutput);
            major = JavaVersionParser.ParseMajor(version);
            is64Bit ??= JavaVersionParser.ParseBitness(null, processOutput);
        }

        if (major is null)
            return null;

        return new JavaInfo(
            normalized,
            major.Value,
            is64Bit ?? true,
            string.IsNullOrWhiteSpace(source) ? "未知" : source,
            string.IsNullOrWhiteSpace(version) ? "未知" : version);
    }

    public static string? NormalizeJavaExecutable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            var full = Path.GetFullPath(expanded);

            if (Directory.Exists(full))
                full = Path.Combine(full, "bin", "java.exe");

            if (!File.Exists(full))
                return null;

            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? GetReleaseValue(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string GetJavaHome(string javaExe)
    {
        var bin = Path.GetDirectoryName(javaExe);
        return bin is null ? string.Empty : Path.GetDirectoryName(bin) ?? string.Empty;
    }

    private static IReadOnlyDictionary<string, string> ReadRelease(string javaHome)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(javaHome))
            return result;

        var releasePath = Path.Combine(javaHome, "release");
        try
        {
            if (!File.Exists(releasePath))
                return result;

            foreach (var line in File.ReadLines(releasePath, Encoding.UTF8))
            {
                var equals = line.IndexOf('=');
                if (equals <= 0)
                    continue;

                var key = line[..equals].Trim();
                var value = line[(equals + 1)..].Trim().Trim('"');
                if (key.Length > 0)
                    result[key] = value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return result;
    }

    private static string? RunVersion(string javaExe)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = javaExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("-version");

            using var process = Process.Start(startInfo);
            if (process is null)
                return null;

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }

            return stdoutTask.GetAwaiter().GetResult() + Environment.NewLine + stderrTask.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static string ResolveLink(string path)
    {
        try
        {
            var info = new FileInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target?.FullName ?? info.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return path;
        }
    }

    private static void AddEnvironmentCandidates(Action<string?, string> add)
    {
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
            add(Path.Combine(javaHome, "bin", "java.exe"), "JAVA_HOME");
    }

    private static void AddRegistryCandidates(Action<string?, string> add)
    {
        if (!OperatingSystem.IsWindows())
            return;

        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    foreach (var subKey in RegistrySubKeys)
                    {
                        using var key = baseKey.OpenSubKey(subKey);
                        if (key is null)
                            continue;

                        foreach (var name in key.GetSubKeyNames())
                        {
                            using var entry = key.OpenSubKey(name);
                            if (entry?.GetValue("JavaHome") is string javaHome &&
                                !string.IsNullOrWhiteSpace(javaHome))
                            {
                                add(Path.Combine(javaHome, "bin", "java.exe"), "注册表");
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                {
                }
            }
        }
    }

    private static void AddCommonDirectoryCandidates(Action<string?, string> add)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var root in new[] { programFiles, programFilesX86 }
                     .Where(path => !string.IsNullOrWhiteSpace(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var folder in ProgramFilesJavaFolders)
                EnumerateChildHomes(Path.Combine(root, folder), "常见目录", add);
        }

        EnumerateChildHomes(Path.Combine(userProfile, ".jdks"), "常见目录", add);
        EnumerateChildHomes(Path.Combine(localAppData, "Programs"), "常见目录", add);
    }

    private static void EnumerateChildHomes(string root, string source, Action<string?, string> add)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return;

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(root))
                add(Path.Combine(directory, "bin", "java.exe"), source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void AddPathCandidates(Action<string?, string> add)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
            return;

        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            add(Path.Combine(directory.Trim().Trim('"'), "java.exe"), "PATH");
        }
    }

    private void AddRuntimeCandidates(Action<string?, string> add)
    {
        if (string.IsNullOrWhiteSpace(_runtimeDirectory) || !Directory.Exists(_runtimeDirectory))
            return;

        try
        {
            foreach (var javaExe in Directory.EnumerateFiles(_runtimeDirectory, "java.exe", SearchOption.AllDirectories))
                add(javaExe, "启动器 runtime");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
