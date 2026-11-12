using System.Text.Json.Serialization;

namespace Beacon.Core.Auth;

public sealed class AccountsFile
{
    public int SchemaVersion { get; set; } = 1;
    public string? SelectedAccountId { get; set; }
    public List<AccountEntry> Accounts { get; set; } = [];
}

public sealed class AccountEntry
{
    public Guid Id { get; set; }
    public string Type { get; set; } = "offline";
    public string Name { get; set; } = string.Empty;
    public string Uuid { get; set; } = string.Empty;
    public DateTimeOffset LastUsedUtc { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AccountsFile))]
internal partial class AccountsJsonContext : JsonSerializerContext
{
}
