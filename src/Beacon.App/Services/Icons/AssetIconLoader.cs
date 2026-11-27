using Avalonia.Labs.AnimatedImage;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Beacon.Core.Install;
using Beacon.Core.Versions;

namespace Beacon.App.Services.Icons;

/// <summary>
/// 从应用资源中加载并共享静态/动态图标。
/// </summary>
public static class AssetIconLoader
{
    private static readonly Dictionary<string, IAnimatedBitmap?> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Bitmap?> BitmapCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    public static IAnimatedBitmap? LoadVersion(MinecraftVersionKind kind) => kind switch
    {
        MinecraftVersionKind.Release => Load("VersionRelease.png"),
        MinecraftVersionKind.Snapshot => Load("VersionSnapshot.gif"),
        MinecraftVersionKind.AprilFools => Load("VersionAprilFools.png"),
        MinecraftVersionKind.OldBeta or MinecraftVersionKind.OldAlpha =>
            Load("VersionOld.png"),
        _ => null,
    };

    public static Bitmap? LoadVersionBitmap(MinecraftVersionKind kind) => kind switch
    {
        MinecraftVersionKind.Release => LoadBitmap("VersionRelease.png"),
        MinecraftVersionKind.Snapshot => LoadBitmap("VersionSnapshot.gif"),
        MinecraftVersionKind.AprilFools => LoadBitmap("VersionAprilFools.png"),
        MinecraftVersionKind.OldBeta or MinecraftVersionKind.OldAlpha =>
            LoadBitmap("VersionOld.png"),
        _ => null,
    };

    public static IAnimatedBitmap? LoadLoader(LoaderKind loader) => loader switch
    {
        LoaderKind.Fabric => Load("Fabric.png"),
        LoaderKind.Quilt => Load("Quilt.png"),
        LoaderKind.Forge => Load("Forge.png"),
        LoaderKind.NeoForge => Load("NeoForge.png"),
        _ => null,
    };

    private static IAnimatedBitmap? Load(string fileName)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(fileName, out var cached))
                return cached;

            IAnimatedBitmap? bitmap = null;
            try
            {
                var uri = new Uri($"avares://Beacon.App/Assets/Icons/{fileName}");
                var stream = AssetLoader.Open(uri);
                bitmap = IAnimatedBitmap.Load(stream, disposeStream: true);
            }
            catch
            {
                // Missing or unsupported assets fall back to the existing vector placeholder.
            }

            Cache[fileName] = bitmap;
            return bitmap;
        }
    }

    private static Bitmap? LoadBitmap(string fileName)
    {
        lock (CacheLock)
        {
            if (BitmapCache.TryGetValue(fileName, out var cached))
                return cached;

            Bitmap? bitmap = null;
            try
            {
                var uri = new Uri($"avares://Beacon.App/Assets/Icons/{fileName}");
                using var stream = AssetLoader.Open(uri);
                bitmap = new Bitmap(stream);
            }
            catch
            {
                // Missing or unsupported assets fall back to the existing vector placeholder.
            }

            BitmapCache[fileName] = bitmap;
            return bitmap;
        }
    }
}
