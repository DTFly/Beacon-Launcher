using System.Text.Json.Serialization;

namespace Beacon.Core.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LauncherConfig))]
internal partial class ConfigJsonContext : JsonSerializerContext
{
}
