using Beacon.Core.Configuration;

namespace Beacon.Core.Java;

public sealed class JavaSelectionException : Exception
{
    public JavaSelectionException(string message) : base(message)
    {
    }
}

public sealed record JavaSelection(
    JavaInfo Java,
    int? RequiredMajor,
    string Mode,
    string? Warning);

public sealed record JavaCompatibility(bool IsUsable, string Message);

public sealed class JavaSelector
{
    public JavaSelection Resolve(
        IReadOnlyList<JavaInfo> javas,
        GlobalSettings settings,
        int? requiredMajor,
        string? baseVersion,
        string? javaOverridePath = null)
    {
        ArgumentNullException.ThrowIfNull(javas);
        ArgumentNullException.ThrowIfNull(settings);

        if (!string.IsNullOrWhiteSpace(javaOverridePath))
            return SelectManual(javas, javaOverridePath, requiredMajor, baseVersion, "命令行指定");

        var mode = GlobalSettingsService.NormalizeJavaMode(settings.JavaMode);
        if (mode == "manual" && !string.IsNullOrWhiteSpace(settings.JavaPath))
            return SelectManual(javas, settings.JavaPath, requiredMajor, baseVersion, "设置指定");

        return SelectAuto(javas, requiredMajor, baseVersion);
    }

    public JavaSelection SelectAuto(
        IReadOnlyList<JavaInfo> javas,
        int? requiredMajor,
        string? baseVersion)
    {
        if (javas.Count == 0)
            throw new JavaSelectionException("没有检测到可用的 Java。请安装 Java 或在设置中手动指定 java.exe。");

        var legacy = IsLegacyVersion(baseVersion);
        JavaInfo selected;
        string? warning = null;

        if (requiredMajor is null)
        {
            selected = javas
                .OrderByDescending(j => j.Is64Bit)
                .ThenByDescending(j => j.MajorVersion)
                .First();
            warning = "版本 JSON 没有声明 Java 要求，已自动选择可用的最高版本。";
        }
        else if (legacy && requiredMajor <= 8)
        {
            var java8 = javas
                .Where(j => j.MajorVersion == 8)
                .OrderByDescending(j => j.Is64Bit)
                .FirstOrDefault();

            if (java8 is not null)
            {
                selected = java8;
            }
            else
            {
                var candidate = javas
                    .Where(j => j.MajorVersion > 8)
                    .OrderBy(j => j.MajorVersion)
                    .ThenByDescending(j => j.Is64Bit)
                    .FirstOrDefault()
                    ?? throw new JavaSelectionException(
                        $"该旧版本推荐 Java 8，但没有检测到 Java 8 或更高版本。已检测：{Describe(javas)}");

                selected = candidate;
                warning = $"该旧版本推荐 Java 8，当前自动选择 Java {selected.MajorVersion}，可能不兼容。";
            }
        }
        else
        {
            var compatible = javas
                .Where(j => j.MajorVersion >= requiredMajor.Value)
                .ToList();

            if (compatible.Count == 0)
            {
                throw new JavaSelectionException(
                    $"该版本要求 Java {requiredMajor.Value}，但没有检测到满足要求的 Java。已检测：{Describe(javas)}");
            }

            selected = compatible
                .Where(j => j.MajorVersion == requiredMajor.Value)
                .OrderByDescending(j => j.Is64Bit)
                .FirstOrDefault()
                ?? compatible
                    .OrderBy(j => j.MajorVersion)
                    .ThenByDescending(j => j.Is64Bit)
                    .First();

            if (selected.MajorVersion > requiredMajor.Value)
            {
                warning = $"该版本要求 Java {requiredMajor.Value}，自动选择的是 Java {selected.MajorVersion}（高于要求）。";
            }
        }

        if (!selected.Is64Bit)
        {
            if (requiredMajor is >= 9)
            {
                throw new JavaSelectionException(
                    $"该版本需要 64 位 Java，但选中的 Java {selected.MajorVersion} 是 32 位：{selected.Path}");
            }

            warning = Combine(warning, $"选中的 Java {selected.MajorVersion} 是 32 位，可能无法启动该版本。");
        }

        return new JavaSelection(selected, requiredMajor, "auto", warning);
    }

    public JavaSelection SelectManual(
        IReadOnlyList<JavaInfo> javas,
        string javaPath,
        int? requiredMajor,
        string? baseVersion,
        string source = "手动指定")
    {
        var normalized = JavaScanner.NormalizeJavaExecutable(javaPath)
            ?? throw new JavaSelectionException($"找不到可用的 java.exe：{javaPath}");

        var java = javas.FirstOrDefault(j =>
                       string.Equals(j.Path, normalized, StringComparison.OrdinalIgnoreCase))
                   ?? JavaScanner.Probe(normalized, source)
                   ?? throw new JavaSelectionException($"无法读取这个 Java 的版本信息：{normalized}");

        var warning = string.Empty;

        if (requiredMajor is not null && java.MajorVersion < requiredMajor.Value)
        {
            throw new JavaSelectionException(
                $"该版本要求 Java {requiredMajor.Value}，当前选择的是 Java {java.MajorVersion}：{java.Path}");
        }

        if (requiredMajor is not null && java.MajorVersion > requiredMajor.Value)
        {
            warning = $"该版本推荐 Java {requiredMajor.Value}，当前手动选择 Java {java.MajorVersion}，可能不兼容。";
        }

        if (!java.Is64Bit)
        {
            if (requiredMajor is >= 9)
            {
                throw new JavaSelectionException(
                    $"该版本需要 64 位 Java，当前选择的是 32 位 Java {java.MajorVersion}：{java.Path}");
            }

            warning = Combine(warning, "当前选择的是 32 位 Java，可能无法启动该版本。");
        }

        return new JavaSelection(java, requiredMajor, "manual", warning.Length == 0 ? null : warning);
    }

    public static JavaCompatibility CheckCompatibility(JavaInfo java, int requiredMajor, string? baseVersion)
    {
        if (java.MajorVersion < requiredMajor)
        {
            return new JavaCompatibility(
                false,
                $"要求 Java {requiredMajor}，当前 Java {java.MajorVersion} 过低");
        }

        if (!java.Is64Bit && requiredMajor >= 9)
            return new JavaCompatibility(false, "该版本需要 64 位 Java");

        if (java.MajorVersion > requiredMajor)
        {
            return new JavaCompatibility(
                true,
                IsLegacyVersion(baseVersion)
                    ? $"推荐 Java 8，Java {java.MajorVersion} 可能不兼容"
                    : $"可用，但高于推荐版本 Java {requiredMajor}");
        }

        return new JavaCompatibility(true, "匹配");
    }

    public static bool IsLegacyVersion(string? baseVersion)
    {
        if (string.IsNullOrWhiteSpace(baseVersion))
            return false;

        var parts = baseVersion.Split('.');
        return parts.Length >= 2 &&
               int.TryParse(parts[0], out var major) &&
               major == 1 &&
               int.TryParse(parts[1], out var minor) &&
               minor <= 12;
    }

    private static string Describe(IReadOnlyList<JavaInfo> javas) =>
        javas.Count == 0
            ? "无"
            : string.Join(
                "；",
                javas.Select(j => $"Java {j.MajorVersion}（{j.BitnessText}，{j.Path}）"));

    private static string Combine(string? first, string second) =>
        string.IsNullOrWhiteSpace(first) ? second : $"{first} {second}";
}
