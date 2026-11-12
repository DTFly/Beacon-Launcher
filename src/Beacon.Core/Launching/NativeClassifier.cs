using System.Runtime.InteropServices;

namespace Beacon.Core.Launching;

internal static class NativeClassifier
{
    public static string? GetClassifier(string? mavenName)
    {
        if (string.IsNullOrWhiteSpace(mavenName))
            return null;

        var name = StripExtension(mavenName);
        var parts = name.Split(':');
        return parts.Length >= 4 && !string.IsNullOrWhiteSpace(parts[3]) ? parts[3] : null;
    }

    public static bool IsNativeName(string? mavenName)
    {
        var classifier = GetClassifier(mavenName);
        return classifier is not null &&
               classifier.StartsWith("natives-", StringComparison.OrdinalIgnoreCase);
    }

    public static bool MatchesCurrentArchitecture(string? mavenName)
    {
        var classifier = GetClassifier(mavenName);
        return classifier is null || MatchesClassifier(classifier);
    }

    public static bool MatchesClassifier(string classifier)
    {
        var value = classifier.Trim().ToLowerInvariant();

        if (value.Contains("linux", StringComparison.Ordinal) ||
            value.Contains("macos", StringComparison.Ordinal) ||
            value.Contains("osx", StringComparison.Ordinal))
        {
            return false;
        }

        if (!value.Contains("windows", StringComparison.Ordinal))
            return true;

        var architecture = RuntimeInformation.ProcessArchitecture;
        var isArm64 = value.Contains("arm64", StringComparison.Ordinal) ||
                      value.Contains("aarch64", StringComparison.Ordinal);
        var isX86 = value.EndsWith("-x86", StringComparison.Ordinal) ||
                    value.EndsWith("-32", StringComparison.Ordinal) ||
                    value.EndsWith("-i386", StringComparison.Ordinal) ||
                    value.EndsWith("-i686", StringComparison.Ordinal);
        var isX64 = value.Contains("x86_64", StringComparison.Ordinal) ||
                    value.Contains("amd64", StringComparison.Ordinal) ||
                    value.EndsWith("-x64", StringComparison.Ordinal) ||
                    value.EndsWith("-64", StringComparison.Ordinal);

        return architecture switch
        {
            Architecture.Arm64 => isArm64 && !isX86 && !isX64,
            Architecture.X86 => !isArm64 && !isX64,
            _ => !isArm64 && !isX86,
        };
    }

    private static string StripExtension(string name)
    {
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
