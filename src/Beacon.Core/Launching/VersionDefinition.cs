using System.Text.Json;

namespace Beacon.Core.Launching;

internal sealed record LoggingDefinition(
    string Argument,
    string? FileId,
    string? Url,
    string? Sha1,
    long? Size);

internal sealed class VersionDefinition
{
    public string? Id { get; set; }
    public string? MainClass { get; set; }
    public string? Jar { get; set; }
    public string? Assets { get; set; }
    public string? AssetIndexId { get; set; }
    public string? AssetIndexUrl { get; set; }
    public string? AssetIndexSha1 { get; set; }
    public long? AssetIndexSize { get; set; }
    public string? ClientJarUrl { get; set; }
    public string? ClientJarSha1 { get; set; }
    public long? ClientJarSize { get; set; }
    public int? JavaMajor { get; set; }
    public string? Type { get; set; }
    public string? InheritsFrom { get; set; }
    public string? MinecraftArguments { get; set; }
    public LoggingDefinition? Logging { get; set; }
    public bool Root { get; set; }

    public List<JsonElement> Libraries { get; } = [];
    public List<JsonElement> JvmArguments { get; } = [];
    public List<JsonElement> GameArguments { get; } = [];
    public List<JsonElement> DefaultUserJvmArguments { get; } = [];
    public List<JsonElement> Patches { get; } = [];

    public static VersionDefinition Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new LaunchPlanException("版本 JSON 根节点不是对象。");

        var definition = new VersionDefinition
        {
            Id = GetString(root, "id"),
            MainClass = GetString(root, "mainClass"),
            Jar = GetString(root, "jar"),
            Assets = GetString(root, "assets"),
            Type = GetString(root, "type"),
            InheritsFrom = GetString(root, "inheritsFrom"),
            MinecraftArguments = GetString(root, "minecraftArguments"),
            Root = root.TryGetProperty("root", out var rootElement) &&
                   rootElement.ValueKind == JsonValueKind.True,
        };

        if (root.TryGetProperty("javaVersion", out var javaVersion) &&
            javaVersion.ValueKind == JsonValueKind.Object &&
            javaVersion.TryGetProperty("majorVersion", out var majorVersion) &&
            majorVersion.TryGetInt32(out var javaMajor))
        {
            definition.JavaMajor = javaMajor;
        }

        if (root.TryGetProperty("assetIndex", out var assetIndex))
        {
            if (assetIndex.ValueKind == JsonValueKind.Object)
            {
                definition.AssetIndexId = GetIdLike(assetIndex, "id");
                definition.AssetIndexUrl = GetString(assetIndex, "url");
                definition.AssetIndexSha1 = GetString(assetIndex, "sha1");
                definition.AssetIndexSize = GetLong(assetIndex, "size");
            }
            else
            {
                definition.AssetIndexId = GetIdLike(assetIndex);
            }
        }

        if (root.TryGetProperty("downloads", out var downloads) &&
            downloads.ValueKind == JsonValueKind.Object &&
            downloads.TryGetProperty("client", out var client) &&
            client.ValueKind == JsonValueKind.Object)
        {
            definition.ClientJarUrl = GetString(client, "url");
            definition.ClientJarSha1 = GetString(client, "sha1");
            definition.ClientJarSize = GetLong(client, "size");
        }

        if (root.TryGetProperty("logging", out var logging) &&
            logging.ValueKind == JsonValueKind.Object &&
            logging.TryGetProperty("client", out var loggingClient) &&
            loggingClient.ValueKind == JsonValueKind.Object)
        {
            var argument = GetString(loggingClient, "argument") ?? string.Empty;
            string? fileId = null;
            string? url = null;
            string? sha1 = null;
            long? size = null;

            if (loggingClient.TryGetProperty("file", out var file) && file.ValueKind == JsonValueKind.Object)
            {
                fileId = GetIdLike(file, "id");
                url = GetString(file, "url");
                sha1 = GetString(file, "sha1");
                size = GetLong(file, "size");
            }

            if (!string.IsNullOrWhiteSpace(argument))
                definition.Logging = new LoggingDefinition(argument, fileId, url, sha1, size);
        }

        CopyArray(root, "libraries", definition.Libraries);

        if (root.TryGetProperty("arguments", out var arguments) && arguments.ValueKind == JsonValueKind.Object)
        {
            CopyArray(arguments, "jvm", definition.JvmArguments);
            CopyArray(arguments, "game", definition.GameArguments);
            CopyArray(arguments, "default-user-jvm", definition.DefaultUserJvmArguments);
        }

        CopyArray(root, "patches", definition.Patches);
        return definition;
    }

    public void ApplyParent(VersionDefinition parent)
    {
        ArgumentNullException.ThrowIfNull(parent);

        Id ??= parent.Id;
        MainClass ??= parent.MainClass;
        Jar ??= parent.Jar;
        Assets ??= parent.Assets;
        AssetIndexId ??= parent.AssetIndexId;
        AssetIndexUrl ??= parent.AssetIndexUrl;
        AssetIndexSha1 ??= parent.AssetIndexSha1;
        AssetIndexSize ??= parent.AssetIndexSize;
        ClientJarUrl ??= parent.ClientJarUrl;
        ClientJarSha1 ??= parent.ClientJarSha1;
        ClientJarSize ??= parent.ClientJarSize;
        JavaMajor ??= parent.JavaMajor;
        Type ??= parent.Type;
        MinecraftArguments ??= parent.MinecraftArguments;
        Logging ??= parent.Logging;

        Prepend(parent.Libraries, Libraries);
        Prepend(parent.JvmArguments, JvmArguments);
        Prepend(parent.GameArguments, GameArguments);
        Prepend(parent.DefaultUserJvmArguments, DefaultUserJvmArguments);
    }

    public void OverlayTop(VersionDefinition top)
    {
        ArgumentNullException.ThrowIfNull(top);

        Id = top.Id ?? Id;
        MainClass = top.MainClass ?? MainClass;
        Jar = top.Jar ?? Jar;
        Assets = top.Assets ?? Assets;
        AssetIndexId = top.AssetIndexId ?? AssetIndexId;
        AssetIndexUrl = top.AssetIndexUrl ?? AssetIndexUrl;
        AssetIndexSha1 = top.AssetIndexSha1 ?? AssetIndexSha1;
        AssetIndexSize = top.AssetIndexSize ?? AssetIndexSize;
        ClientJarUrl = top.ClientJarUrl ?? ClientJarUrl;
        ClientJarSha1 = top.ClientJarSha1 ?? ClientJarSha1;
        ClientJarSize = top.ClientJarSize ?? ClientJarSize;
        JavaMajor = top.JavaMajor ?? JavaMajor;
        Type = top.Type ?? Type;
        MinecraftArguments = top.MinecraftArguments ?? MinecraftArguments;
        Logging = top.Logging ?? Logging;
        Root = top.Root;

        ReplaceIfNotEmpty(top.Libraries, Libraries);
        ReplaceIfNotEmpty(top.JvmArguments, JvmArguments);
        ReplaceIfNotEmpty(top.GameArguments, GameArguments);
        ReplaceIfNotEmpty(top.DefaultUserJvmArguments, DefaultUserJvmArguments);
    }

    private static void CopyArray(JsonElement parent, string propertyName, List<JsonElement> target)
    {
        if (!parent.TryGetProperty(propertyName, out var array) || array.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in array.EnumerateArray())
            target.Add(item.Clone());
    }

    private static void Prepend(List<JsonElement> source, List<JsonElement> target)
    {
        if (source.Count == 0)
            return;

        var combined = new List<JsonElement>(source.Count + target.Count);
        combined.AddRange(source);
        combined.AddRange(target);
        target.Clear();
        target.AddRange(combined);
    }

    private static void ReplaceIfNotEmpty(List<JsonElement> source, List<JsonElement> target)
    {
        if (source.Count == 0)
            return;

        target.Clear();
        target.AddRange(source);
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? GetIdLike(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) ? GetIdLike(value) : null;

    private static string? GetIdLike(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };

    private static long? GetLong(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt64(out var number)
            ? number
            : null;
}
