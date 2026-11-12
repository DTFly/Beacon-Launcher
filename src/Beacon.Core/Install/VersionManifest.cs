using System.Text.Json;

namespace Beacon.Core.Install;

public sealed record VersionManifestEntry(
    string Id,
    string Type,
    string Url,
    string? Sha1,
    DateTimeOffset? ReleaseTime);

public sealed class VersionManifest
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public VersionManifest(
        string? latestRelease,
        string? latestSnapshot,
        IReadOnlyList<VersionManifestEntry> versions)
    {
        LatestRelease = latestRelease;
        LatestSnapshot = latestSnapshot;
        Versions = versions;
    }

    public string? LatestRelease { get; }

    public string? LatestSnapshot { get; }

    public IReadOnlyList<VersionManifestEntry> Versions { get; }

    public VersionManifestEntry? Find(string id) =>
        Versions.FirstOrDefault(version =>
            string.Equals(version.Id, id, StringComparison.OrdinalIgnoreCase));

    public static VersionManifest Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException ex)
        {
            throw new InstallException("版本清单 JSON 解析失败。", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InstallException("版本清单根节点不是对象。");

            var versions = new List<VersionManifestEntry>();
            if (root.TryGetProperty("versions", out var array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;

                    var id = GetString(item, "id");
                    var url = GetString(item, "url");
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(url))
                        continue;

                    versions.Add(new VersionManifestEntry(
                        Id: id,
                        Type: GetString(item, "type") ?? "release",
                        Url: url,
                        Sha1: GetString(item, "sha1"),
                        ReleaseTime: ParseTime(GetString(item, "releaseTime"))));
                }
            }

            var latest = root.TryGetProperty("latest", out var latestElement) &&
                         latestElement.ValueKind == JsonValueKind.Object
                ? latestElement
                : default;

            return new VersionManifest(
                latest.ValueKind == JsonValueKind.Object
                    ? GetString(latest, "release")
                    : null,
                latest.ValueKind == JsonValueKind.Object
                    ? GetString(latest, "snapshot")
                    : null,
                versions);
        }
    }

    private static DateTimeOffset? ParseTime(string? value) =>
        DateTimeOffset.TryParse(value, out var time) ? time : null;

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
