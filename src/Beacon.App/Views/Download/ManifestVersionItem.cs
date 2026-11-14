using Avalonia.Labs.AnimatedImage;
using Avalonia.Media.Imaging;
using Beacon.Core.Install;

namespace Beacon.App.Views.Download;

public sealed record ManifestVersionItem(
    string Id,
    string Type,
    string TypeLabel,
    string ReleaseText,
    MinecraftVersionInfo Version,
    Bitmap? Icon,
    IAnimatedBitmap? AnimatedIcon)
{
    public bool HasAnimatedIcon => AnimatedIcon is not null;
}
