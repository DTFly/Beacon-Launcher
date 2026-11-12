using System.IO.Compression;
using System.Text;
using Beacon.Core.Launching;

namespace Beacon.Core.Tests;

public sealed class NativesExtractorTests
{
    [Fact]
    public void Extract_writes_native_files_and_skips_metadata()
    {
        using var temp = new TempDirectory();
        var jarPath = Path.Combine(temp.Path, "natives.jar");
        using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
        {
            AddEntry(archive, "META-INF/MANIFEST.MF", "metadata");
            AddEntry(archive, "lwjgl.dll", "root-native");
            AddEntry(archive, "nested/other.dll", "nested-native");
        }

        var destination = Path.Combine(temp.Path, "natives");
        var count = NativesExtractor.Extract(
            [new ClasspathEntry(jarPath, true, "native")],
            destination);

        Assert.Equal(2, count);
        Assert.Equal("root-native", File.ReadAllText(Path.Combine(destination, "lwjgl.dll")));
        Assert.Equal(
            "nested-native",
            File.ReadAllText(Path.Combine(destination, "nested", "other.dll")));
        Assert.False(File.Exists(Path.Combine(destination, "META-INF", "MANIFEST.MF")));
    }

    [Fact]
    public void Extract_rejects_zip_slip_entries()
    {
        using var temp = new TempDirectory();
        var jarPath = Path.Combine(temp.Path, "natives.jar");
        using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
        {
            AddEntry(archive, "../outside.dll", "escape");
        }

        var destination = Path.Combine(temp.Path, "natives");
        var error = Assert.Throws<GameLaunchException>(() =>
            NativesExtractor.Extract([new ClasspathEntry(jarPath, true, "native")], destination));

        Assert.Contains("越界", error.Message);
        Assert.False(File.Exists(Path.Combine(temp.Path, "outside.dll")));
    }

    [Fact]
    public void Extract_modern_layout_flattens_core_lwjgl_into_java_directory()
    {
        using var temp = new TempDirectory();
        var jarPath = Path.Combine(
            temp.Path,
            "org",
            "lwjgl",
            "lwjgl",
            "3.4.3",
            "lwjgl-3.4.3-natives-windows.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(jarPath)!);
        using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
        {
            AddEntry(archive, "META-INF/MANIFEST.MF", "metadata");
            AddEntry(archive, "windows/x64/org/lwjgl/lwjgl.dll", "core");
        }

        var destination = Path.Combine(temp.Path, "natives");
        var count = NativesExtractor.Extract(
            [new ClasspathEntry(jarPath, true, "native")],
            destination,
            modernLayout: true);

        Assert.Equal("core", File.ReadAllText(Path.Combine(destination, "java", "lwjgl.dll")));
        Assert.True(File.Exists(Path.Combine(
            destination,
            "windows",
            "x64",
            "org",
            "lwjgl",
            "lwjgl.dll")));
        Assert.True(Directory.Exists(Path.Combine(destination, "lwjgl")));
        Assert.True(Directory.Exists(Path.Combine(destination, "jna")));
        Assert.True(Directory.Exists(Path.Combine(destination, "netty")));
        Assert.Equal(2, count);
    }

    [Fact]
    public void Extract_modern_layout_requires_a_core_lwjgl_jar()
    {
        using var temp = new TempDirectory();
        var jarPath = Path.Combine(temp.Path, "other-natives.jar");
        using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            AddEntry(archive, "other.dll", "other");

        var error = Assert.Throws<GameLaunchException>(() =>
            NativesExtractor.Extract(
                [new ClasspathEntry(jarPath, true, "native")],
                Path.Combine(temp.Path, "natives"),
                modernLayout: true));

        Assert.Contains("LWJGL 核心", error.Message);
    }

    [Fact]
    public void Extract_throws_when_a_native_jar_is_missing()
    {
        using var temp = new TempDirectory();
        var error = Assert.Throws<GameLaunchException>(() =>
            NativesExtractor.Extract(
                [new ClasspathEntry(Path.Combine(temp.Path, "missing.jar"), false, "native")],
                Path.Combine(temp.Path, "natives")));

        Assert.Contains("不存在", error.Message);
    }

    private static void AddEntry(ZipArchive archive, string name, string contents)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(contents);
    }
}
