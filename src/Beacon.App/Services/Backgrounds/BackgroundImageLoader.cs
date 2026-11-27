using System;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Beacon.App.Services.Backgrounds;

/// <summary>从内置背景图中随机选择一张默认背景。</summary>
public static class BackgroundImageLoader
{
    // 启动器窗口远小于原图，按显示上限解码可显著降低解码内存和启动耗时。
    private const int DecodeWidth = 2048;

    private static readonly string[] Assets =
    [
        "avares://Beacon.App/Assets/Backgrounds/SuiSe.jpg",
        "avares://Beacon.App/Assets/Backgrounds/FuGuang.jpg",
        "avares://Beacon.App/Assets/Backgrounds/RuGu.jpg",
        "avares://Beacon.App/Assets/Backgrounds/QiuShen.jpg",
    ];

    public static Bitmap? LoadRandom()
    {
        try
        {
            var uri = new Uri(Assets[Random.Shared.Next(Assets.Length)]);
            using var stream = AssetLoader.Open(uri);
            return Bitmap.DecodeToWidth(
                stream,
                DecodeWidth,
                BitmapInterpolationMode.HighQuality);
        }
        catch
        {
            // 背景只是装饰，资源缺失时保留纯色外壳。
            return null;
        }
    }
}
