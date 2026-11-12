using System.Reflection;

namespace Beacon.Core.Build;

public static class BuildInfo
{
    public const string LauncherName = "BeaconLauncher";
    public const string DisplayName = "Beacon Launcher";

    public static string Version { get; } = ResolveVersion();
    public static string UserAgent { get; } = $"{LauncherName}/{Version}";
    public static string GameLauncherName => LauncherName;
    public static string GameLauncherVersion => Version;

    private static string ResolveVersion()
    {
        var informational = typeof(BuildInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (string.IsNullOrWhiteSpace(informational))
            return "0.1.0";

        var plusIndex = informational.IndexOf('+');
        return plusIndex >= 0 ? informational[..plusIndex] : informational;
    }
}
