using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

internal sealed class InstanceMetadata
{
    public int SchemaVersion { get; set; } = 1;

    public string InstanceId { get; set; } = string.Empty;

    public string MinecraftVersion { get; set; } = string.Empty;

    public LoaderKind Loader { get; set; }

    public string? LoaderVersion { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; }
}

/// <summary>
/// Beacon 自己的实例附加信息，存放在 .bl/cache/instances/&lt;folder&gt;/&lt;instance&gt;.json。
/// 它只是旁路元数据，不写进游戏目录；真正的启动信息始终保存在标准版本 JSON 中。
/// </summary>
internal sealed class InstanceMetadataStore
{
    private const string LegacyRelativePath = ".beacon/instance.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _root;

    public InstanceMetadataStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
    }

    public InstanceMetadata? Read(string folderId, string instanceName, string versionDirectory)
    {
        var metadata = ReadFile(MetadataPath(folderId, instanceName));
        if (metadata is not null)
            return metadata;

        // 兼容旧版写在实例目录里的旁路文件；读到后顺手迁移到 .bl。
        var legacyPath = LegacyPath(versionDirectory);
        metadata = ReadFile(legacyPath);
        if (metadata is null)
            return null;

        try
        {
            WriteFile(MetadataPath(folderId, instanceName), metadata);
            TryDeleteLegacy(legacyPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 迁移失败时仍返回旧数据，下次再试。
        }

        return metadata;
    }

    public void Write(string folderId, string instanceName, InstanceMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        metadata.UpdatedUtc = DateTimeOffset.UtcNow;
        WriteFile(MetadataPath(folderId, instanceName), metadata);
    }

    public void Delete(string folderId, string instanceName) =>
        TryDelete(MetadataPath(folderId, instanceName));

    public void DeleteLegacy(string versionDirectory) =>
        TryDeleteLegacy(LegacyPath(versionDirectory));

    private string MetadataPath(string folderId, string instanceName)
    {
        var folder = Sanitize(folderId, "folder");
        var name = Sanitize(instanceName, "instance");
        return Path.Combine(_root, folder, name + ".json");
    }

    private static string LegacyPath(string versionDirectory) =>
        Path.Combine(versionDirectory, LegacyRelativePath.Replace('/', Path.DirectorySeparatorChar));

    private static string Sanitize(string value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var result = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(result) || result is "." or ".."
            ? fallback
            : result;
    }

    private static InstanceMetadata? ReadFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            return JsonSerializer.Deserialize<InstanceMetadata>(
                File.ReadAllText(path, Encoding.UTF8),
                JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteFile(string path, InstanceMetadata metadata)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(metadata, JsonOptions), Utf8NoBom);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void TryDeleteLegacy(string path)
    {
        TryDelete(path);

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory) &&
                Directory.Exists(directory) &&
                !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
