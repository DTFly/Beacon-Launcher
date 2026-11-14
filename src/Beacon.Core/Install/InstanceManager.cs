using Beacon.Core.Utilities;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Beacon.Core.Configuration;
using Beacon.Core.GameFolders;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

/// <summary>
/// 实例目录操作。所有操作只改 versions/&lt;name&gt;，不碰共享的 libraries/assets。
/// </summary>
public sealed class InstanceManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly VersionScanner _scanner;
    private readonly IsolationStore _isolation;
    private readonly InstanceMetadataStore _metadata;
    private readonly ConfigService _configService;

    public InstanceManager(BlPaths paths, ConfigService configService)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _configService = configService ?? throw new ArgumentNullException(nameof(configService));
        _isolation = new IsolationStore(paths.IsolationFile);
        _metadata = new InstanceMetadataStore(paths.InstanceMetadataDirectory);
        _scanner = new VersionScanner(_isolation);
    }

    public IReadOnlyList<VersionSummary> List(GameFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return _scanner.Scan(folder).Versions;
    }

    public VersionSummary? Find(GameFolder folder, string instanceName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);

        return _scanner
            .Scan(folder)
            .Versions
            .FirstOrDefault(version =>
                string.Equals(version.FolderName, instanceName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(version.VersionId, instanceName, StringComparison.OrdinalIgnoreCase));
    }

    public void Rename(GameFolder folder, string instanceName, string newName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ValidateName(instanceName, nameof(instanceName));
        ValidateName(newName, nameof(newName));

        var summary = Find(folder, instanceName)
            ?? throw new InstallException($"找不到实例：{instanceName}");

        var source = Path.Combine(folder.VersionDirectory, summary.FolderName);
        var target = Path.Combine(folder.VersionDirectory, newName);
        if (Directory.Exists(target))
            throw new InstallException($"目标实例已存在：{newName}");

        var oldFolderName = summary.FolderName;
        var jsonFileName = Path.GetFileName(summary.VersionJsonPath);

        // 先复制后删除，避免 Directory.Move 在受限目录或文件被占用时
        // 留下“源已消失、目标只有一半”的状态。
        CopyDirectory(source, target);

        try
        {
            var jsonPath = Path.Combine(target, jsonFileName);
            if (!File.Exists(jsonPath))
            {
                jsonPath = Directory.EnumerateFiles(target, "*.json")
                    .FirstOrDefault()
                    ?? throw new InstallException($"实例缺少版本 JSON：{oldFolderName}");
            }

            var newJsonPath = Path.Combine(target, newName + ".json");
            if (!string.Equals(jsonPath, newJsonPath, StringComparison.OrdinalIgnoreCase))
                File.Move(jsonPath, newJsonPath, overwrite: false);

            RenameClientJars(target, oldFolderName, newName);

            var json = ReadJson(newJsonPath);
            json["id"] = newName;
            if (json.GetString("jar") is { } jarName &&
                (string.Equals(jarName, oldFolderName, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(jarName, oldFolderName + ".jar", StringComparison.OrdinalIgnoreCase)))
            {
                json["jar"] = newName;
            }

            WriteJson(newJsonPath, json);

            var isolation = _isolation.Get(folder.Id, oldFolderName);
            _isolation.Remove(folder.Id, oldFolderName);
            if (isolation is not null)
                _isolation.Set(folder.Id, newName, isolation);

            UpdateLastVersion(folder.Id, oldFolderName, newName);

            var metadata = _metadata.Read(folder.Id, oldFolderName, target);
            if (metadata is not null)
            {
                metadata.InstanceId = newName;
                _metadata.Write(folder.Id, newName, metadata);
                _metadata.Delete(folder.Id, oldFolderName);
            }

            _metadata.DeleteLegacy(target);

            Directory.Delete(source, recursive: true);
        }
        catch
        {
            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    public void Delete(GameFolder folder, string instanceName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ValidateName(instanceName, nameof(instanceName));

        var summary = Find(folder, instanceName)
            ?? throw new InstallException($"找不到实例：{instanceName}");

        var directory = Path.Combine(folder.VersionDirectory, summary.FolderName);
        EnsureInsideVersions(folder, directory);
        Directory.Delete(directory, recursive: true);

        _isolation.Remove(folder.Id, summary.FolderName);
        _metadata.Delete(folder.Id, summary.FolderName);
        UpdateLastVersion(folder.Id, summary.FolderName, null);
    }

    public void Duplicate(GameFolder folder, string instanceName, string newName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ValidateName(instanceName, nameof(instanceName));
        ValidateName(newName, nameof(newName));

        var summary = Find(folder, instanceName)
            ?? throw new InstallException($"找不到实例：{instanceName}");

        var source = Path.Combine(folder.VersionDirectory, summary.FolderName);
        var target = Path.Combine(folder.VersionDirectory, newName);
        if (Directory.Exists(target))
            throw new InstallException($"目标实例已存在：{newName}");

        EnsureInsideVersions(folder, source);
        EnsureInsideVersions(folder, target);

        try
        {
            CopyDirectory(source, target);
        }
        catch
        {
            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }

        try
        {
            var sourceJsonName = Path.GetFileName(summary.VersionJsonPath);
            var jsonPath = Path.Combine(target, sourceJsonName);
            if (!File.Exists(jsonPath))
            {
                jsonPath = Directory.EnumerateFiles(target, "*.json")
                    .FirstOrDefault()
                    ?? throw new InstallException($"实例缺少版本 JSON：{instanceName}");
            }

            var newJsonPath = Path.Combine(target, newName + ".json");
            if (!string.Equals(jsonPath, newJsonPath, StringComparison.OrdinalIgnoreCase))
                File.Move(jsonPath, newJsonPath, overwrite: false);

            DuplicateClientJar(target, summary.FolderName, newName);

            var json = ReadJson(newJsonPath);
            json["id"] = newName;
            if (json.GetString("jar") is { } jarName &&
                (string.Equals(jarName, summary.FolderName, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(jarName, summary.FolderName + ".jar", StringComparison.OrdinalIgnoreCase)))
            {
                json["jar"] = newName;
            }

            WriteJson(newJsonPath, json);

            var isolation = _isolation.Get(folder.Id, summary.FolderName);
            if (isolation is not null)
                _isolation.Set(folder.Id, newName, isolation);

            var metadata = _metadata.Read(folder.Id, summary.FolderName, target);
            if (metadata is not null)
            {
                metadata.InstanceId = newName;
                _metadata.Write(folder.Id, newName, metadata);
            }

            _metadata.DeleteLegacy(target);
        }
        catch
        {
            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            throw;
        }
    }

    private static void RenameClientJars(string directory, string oldName, string newName)
    {
        var oldJar = Path.Combine(directory, oldName + ".jar");
        var newJar = Path.Combine(directory, newName + ".jar");
        if (!File.Exists(oldJar))
            return;

        if (File.Exists(newJar))
            File.Delete(oldJar);
        else
            File.Move(oldJar, newJar);
    }

    private static void DuplicateClientJar(string directory, string oldName, string newName)
    {
        var oldJar = Path.Combine(directory, oldName + ".jar");
        var newJar = Path.Combine(directory, newName + ".jar");
        if (!File.Exists(oldJar))
            return;

        if (File.Exists(newJar))
        {
            File.Delete(oldJar);
            return;
        }

        File.Move(oldJar, newJar);
    }

    private void UpdateLastVersion(string folderId, string oldName, string? newName)
    {
        var config = _configService.LoadOrCreate();
        if (!config.LastVersionByFolder.TryGetValue(folderId, out var current) ||
            !string.Equals(current, oldName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (newName is null)
            config.LastVersionByFolder.Remove(folderId);
        else
            config.LastVersionByFolder[folderId] = newName;

        _configService.Save(config);
    }

    private static JsonObject ReadJson(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject
                ?? throw new InstallException($"版本 JSON 根节点无效：{path}");
        }
        catch (JsonException ex)
        {
            throw new InstallException($"版本 JSON 解析失败：{path}", ex);
        }
    }

    private static void WriteJson(string path, JsonObject json)
    {
        var temp = path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(temp, json.ToJsonString(JsonOptions), Utf8NoBom);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (var directory in Directory.EnumerateDirectories(
                     source,
                     "*",
                     SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, directory);
            Directory.CreateDirectory(Path.Combine(target, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var destination = Path.Combine(target, relative);
            var destinationDirectory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(destinationDirectory))
                Directory.CreateDirectory(destinationDirectory);

            File.Copy(file, destination, overwrite: false);
        }
    }

    private static void EnsureInsideVersions(GameFolder folder, string path)
    {
        var versions = Path.GetFullPath(folder.VersionDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        if (!fullPath.StartsWith(versions, StringComparison.OrdinalIgnoreCase))
            throw new InstallException($"实例路径不在 versions 目录内：{path}");
    }

    private static void ValidateName(string name, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name, parameterName);
        if (!GameFileLayout.IsSafeFileId(name) || name is "." or "..")
            throw new InstallException($"实例名称无效：{name}");
    }
}
