using System.Runtime.InteropServices;
using System.Text.Json;

namespace Beacon.Core.Launching;

internal sealed class RuleContext
{
    public RuleContext(bool hasCustomResolution)
    {
        Features = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["is_demo_user"] = false,
            ["has_custom_resolution"] = hasCustomResolution,
            ["has_quick_plays_support"] = false,
            ["is_quick_play_singleplayer"] = false,
            ["is_quick_play_multiplayer"] = false,
            ["is_quick_play_realms"] = false,
        };
    }

    public string OsName => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

    public string Architecture => RuntimeInformation.ProcessArchitecture switch
    {
        System.Runtime.InteropServices.Architecture.X64 => "x86_64",
        System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
        System.Runtime.InteropServices.Architecture.X86 => "x86",
        _ => "unknown",
    };

    public Version OsVersion => Environment.OSVersion.Version;

    public IReadOnlyDictionary<string, bool> Features { get; }
}

internal static class RuleEvaluator
{
    public static bool IsAllowed(JsonElement rules, RuleContext context)
    {
        if (rules.ValueKind != JsonValueKind.Array || rules.GetArrayLength() == 0)
            return true;

        var allowed = false;

        foreach (var rule in rules.EnumerateArray())
        {
            if (rule.ValueKind != JsonValueKind.Object || !Matches(rule, context))
                continue;

            var action = GetString(rule, "action");
            allowed = string.Equals(action, "allow", StringComparison.OrdinalIgnoreCase);
        }

        return allowed;
    }

    private static bool Matches(JsonElement rule, RuleContext context)
    {
        if (rule.TryGetProperty("os", out var os) && os.ValueKind == JsonValueKind.Object)
        {
            var osName = GetString(os, "name");
            if (!string.IsNullOrWhiteSpace(osName) &&
                !string.Equals(osName, "universal", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(osName, context.OsName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var arch = GetString(os, "arch");
            if (!string.IsNullOrWhiteSpace(arch) && !ArchMatches(arch, context.Architecture))
                return false;

            if (os.TryGetProperty("versionRange", out var versionRange) &&
                versionRange.ValueKind == JsonValueKind.Object)
            {
                if (!VersionRangeMatches(versionRange, context.OsVersion))
                    return false;
            }
        }

        if (rule.TryGetProperty("features", out var features) && features.ValueKind == JsonValueKind.Object)
        {
            foreach (var feature in features.EnumerateObject())
            {
                if (feature.Value.ValueKind != JsonValueKind.True &&
                    feature.Value.ValueKind != JsonValueKind.False)
                {
                    return false;
                }

                var expected = feature.Value.GetBoolean();
                if (!context.Features.TryGetValue(feature.Name, out var actual) || actual != expected)
                    return false;
            }
        }

        return true;
    }

    private static bool ArchMatches(string ruleArch, string currentArch)
    {
        var arch = ruleArch.Trim().ToLowerInvariant();
        return arch switch
        {
            "x86_64" or "amd64" or "x64" => currentArch == "x86_64",
            "arm64" or "aarch64" => currentArch == "arm64",
            "x86" or "i386" or "i686" => currentArch == "x86",
            _ => false,
        };
    }

    private static bool VersionRangeMatches(JsonElement versionRange, Version current)
    {
        if (versionRange.TryGetProperty("min", out var minElement) &&
            minElement.ValueKind == JsonValueKind.String &&
            Version.TryParse(minElement.GetString(), out var min) &&
            current < min)
        {
            return false;
        }

        if (versionRange.TryGetProperty("max", out var maxElement) &&
            maxElement.ValueKind == JsonValueKind.String &&
            Version.TryParse(maxElement.GetString(), out var max) &&
            current > max)
        {
            return false;
        }

        return true;
    }

    public static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
