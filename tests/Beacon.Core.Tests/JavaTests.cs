using Beacon.Core.Configuration;
using Beacon.Core.Java;

namespace Beacon.Core.Tests;

public sealed class JavaTests
{
    [Theory]
    [InlineData("1.8.0_501", 8)]
    [InlineData("17.0.12", 17)]
    [InlineData("21.0.12", 21)]
    [InlineData("25.0.4", 25)]
    [InlineData("garbage", null)]
    public void ParseMajor_handles_legacy_and_modern_versions(string version, int? expected)
    {
        Assert.Equal(expected, JavaVersionParser.ParseMajor(version));
    }

    [Theory]
    [InlineData("x86_64", true)]
    [InlineData("amd64", true)]
    [InlineData("aarch64", true)]
    [InlineData("x86", false)]
    [InlineData("i386", false)]
    public void ParseBitness_reads_os_arch(string arch, bool expected)
    {
        Assert.Equal(expected, JavaVersionParser.ParseBitness(arch));
    }

    [Fact]
    public void ParseBitness_reads_java_version_output()
    {
        const string output = "openjdk version \"17.0.12\" 2024-07-16\nOpenJDK 64-Bit Server VM";
        Assert.True(JavaVersionParser.ParseBitness(null, output));
        Assert.Equal("17.0.12", JavaVersionParser.ParseVersionFromOutput(output));
    }

    [Fact]
    public void Auto_selection_prefers_the_exact_required_major()
    {
        var selection = new JavaSelector().SelectAuto(Javas(8, 17, 21, 25), 17, "1.20.1");

        Assert.Equal(17, selection.Java.MajorVersion);
        Assert.Equal("auto", selection.Mode);
        Assert.Null(selection.Warning);
    }

    [Fact]
    public void Auto_selection_uses_java_25_for_a_java_25_version()
    {
        var selection = new JavaSelector().SelectAuto(Javas(8, 17, 21, 25), 25, "26.1.2");
        Assert.Equal(25, selection.Java.MajorVersion);
    }

    [Fact]
    public void Auto_selection_falls_back_to_the_lowest_higher_major_with_a_warning()
    {
        var selection = new JavaSelector().SelectAuto(Javas(21, 25), 17, "1.20.1");

        Assert.Equal(21, selection.Java.MajorVersion);
        Assert.Contains("高于要求", selection.Warning);
    }

    [Fact]
    public void Auto_selection_prefers_java_8_for_legacy_versions()
    {
        var selection = new JavaSelector().SelectAuto(Javas(8, 17, 21), 8, "1.12.2");
        Assert.Equal(8, selection.Java.MajorVersion);
    }

    [Fact]
    public void Auto_selection_errors_when_no_java_is_compatible()
    {
        var error = Assert.Throws<JavaSelectionException>(() =>
            new JavaSelector().SelectAuto(Javas(17, 21), 25, "26.1.2"));

        Assert.Contains("要求 Java 25", error.Message);
        Assert.Contains("17", error.Message);
        Assert.Contains("21", error.Message);
    }

    [Fact]
    public void Manual_selection_below_the_requirement_errors()
    {
        using var temp = new TempDirectory();
        var java = CreateJavaFile(temp, "jdk21", 21);

        var error = Assert.Throws<JavaSelectionException>(() =>
            new JavaSelector().SelectManual([java], java.Path, 25, "26.1.2"));

        Assert.Equal(
            $"该版本要求 Java 25，当前选择的是 Java 21：{java.Path}",
            error.Message);
    }

    [Fact]
    public void Manual_selection_above_the_requirement_warns_but_succeeds()
    {
        using var temp = new TempDirectory();
        var java = CreateJavaFile(temp, "jdk21", 21);

        var selection = new JavaSelector().SelectManual([java], java.Path, 17, "1.20.1");

        Assert.Equal(21, selection.Java.MajorVersion);
        Assert.Equal("manual", selection.Mode);
        Assert.Contains("Java 17", selection.Warning);
        Assert.Contains("Java 21", selection.Warning);
    }

    [Fact]
    public void Manual_selection_uses_the_configured_java_mode()
    {
        using var temp = new TempDirectory();
        var java = CreateJavaFile(temp, "jdk21", 21);
        var settings = new GlobalSettings
        {
            JavaMode = "manual",
            JavaPath = java.Path,
        };

        var selection = new JavaSelector().Resolve([java], settings, 17, "1.20.1");

        Assert.Equal(21, selection.Java.MajorVersion);
        Assert.Equal("manual", selection.Mode);
    }

    [Fact]
    public void Java_9_and_newer_versions_reject_a_32_bit_java()
    {
        var java = new JavaInfo(@"C:\Java32\bin\java.exe", 17, false, "测试", "17.0.1");

        var error = Assert.Throws<JavaSelectionException>(() =>
            new JavaSelector().SelectAuto([java], 17, "1.20.1"));

        Assert.Contains("64 位", error.Message);
    }

    [Fact]
    public void Legacy_detection_only_covers_1_12_and_older()
    {
        Assert.True(JavaSelector.IsLegacyVersion("1.12.2"));
        Assert.True(JavaSelector.IsLegacyVersion("1.8.9"));
        Assert.False(JavaSelector.IsLegacyVersion("1.13"));
        Assert.False(JavaSelector.IsLegacyVersion("26.1.2"));
        Assert.False(JavaSelector.IsLegacyVersion(null));
    }

    private static IReadOnlyList<JavaInfo> Javas(params int[] majors) =>
        majors.Select(major => new JavaInfo(
                $@"C:\Java\{major}\bin\java.exe",
                major,
                true,
                "测试",
                $"{major}.0.0"))
            .ToList();

    private static JavaInfo CreateJavaFile(TempDirectory temp, string name, int major)
    {
        var home = Path.Combine(temp.Path, name);
        var bin = Path.Combine(home, "bin");
        Directory.CreateDirectory(bin);
        var path = Path.Combine(bin, "java.exe");
        File.WriteAllText(path, string.Empty);
        File.WriteAllText(
            Path.Combine(home, "release"),
            $"JAVA_VERSION=\"{major}.0.0\"{Environment.NewLine}OS_ARCH=\"x86_64\"{Environment.NewLine}");
        return new JavaInfo(path, major, true, "测试", $"{major}.0.0");
    }
}
