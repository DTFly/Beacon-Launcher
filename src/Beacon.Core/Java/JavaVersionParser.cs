using System.Text.RegularExpressions;

namespace Beacon.Core.Java;

public static partial class JavaVersionParser
{
    [GeneratedRegex(@"^(?:1\.)?(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex MajorRegex();

    [GeneratedRegex(@"version\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionLineRegex();

    public static int? ParseMajor(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return null;

        var match = MajorRegex().Match(version.Trim());
        return match.Success && int.TryParse(match.Groups[1].Value, out var major)
            ? major
            : null;
    }

    public static bool? ParseBitness(string? osArch, string? versionOutput = null)
    {
        if (!string.IsNullOrWhiteSpace(osArch))
        {
            var arch = osArch.Trim().ToLowerInvariant();
            return arch switch
            {
                "x86_64" or "amd64" or "x64" or "aarch64" or "arm64" => true,
                "x86" or "i386" or "i686" or "x86_32" => false,
                _ => null,
            };
        }

        if (!string.IsNullOrWhiteSpace(versionOutput))
        {
            if (versionOutput.Contains("64-Bit", StringComparison.OrdinalIgnoreCase) ||
                versionOutput.Contains("x86_64", StringComparison.OrdinalIgnoreCase) ||
                versionOutput.Contains("amd64", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (versionOutput.Contains("32-Bit", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return null;
    }

    public static string? ParseVersionFromOutput(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
            return null;

        var match = VersionLineRegex().Match(output);
        return match.Success ? match.Groups[1].Value : null;
    }
}
