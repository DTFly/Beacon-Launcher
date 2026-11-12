using System.Text;
using System.Text.Json;
using Beacon.Core.Versions;

namespace Beacon.Core.Launching;

internal sealed class VersionRepository
{
    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private readonly string _gameDirectory;
    private readonly string _versionsDirectory;

    public VersionRepository(string gameDirectory)
    {
        _gameDirectory = Path.GetFullPath(gameDirectory);
        _versionsDirectory = Path.Combine(_gameDirectory, "versions");
    }

    public VersionDefinition Load(VersionSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        var definition = ParseFile(summary.VersionJsonPath);
        if (string.IsNullOrWhiteSpace(definition.Id))
            definition.Id = summary.VersionId;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            summary.FolderName,
            summary.VersionId,
        };

        return Resolve(definition, seen);
    }

    private VersionDefinition Resolve(VersionDefinition definition, HashSet<string> seen)
    {
        if (!string.IsNullOrWhiteSpace(definition.InheritsFrom))
        {
            if (!seen.Add(definition.InheritsFrom))
                throw new LaunchPlanException($"版本继承出现循环：{definition.InheritsFrom}");

            var parent = LoadById(definition.InheritsFrom);
            parent = Resolve(parent, seen);
            definition.ApplyParent(parent);
        }

        if (definition.Patches.Count > 0)
        {
            var merged = MergePatches(definition.Patches);
            merged.OverlayTop(definition);
            return merged;
        }

        return definition;
    }

    private VersionDefinition MergePatches(IReadOnlyList<JsonElement> patches)
    {
        var ordered = patches
            .Select((element, index) => new
            {
                Patch = VersionDefinition.Parse(element),
                Priority = GetInt(element, "priority") ?? 0,
                Index = index,
            })
            .OrderBy(item => item.Priority)
            .ThenBy(item => item.Index)
            .ToList();

        VersionDefinition? merged = null;
        foreach (var item in ordered)
        {
            if (merged is null)
            {
                merged = item.Patch;
            }
            else
            {
                item.Patch.ApplyParent(merged);
                merged = item.Patch;
            }
        }

        return merged ?? new VersionDefinition();
    }

    private VersionDefinition LoadById(string id)
    {
        var exactDirectory = Path.Combine(_versionsDirectory, id);
        var exactJson = Path.Combine(exactDirectory, id + ".json");
        if (File.Exists(exactJson))
            return ParseFile(exactJson);

        var fromDirectory = FindJsonInVersionDirectory(id);
        if (fromDirectory is not null)
            return ParseFile(fromDirectory);

        var fromId = FindJsonByVersionId(id);
        if (fromId is not null)
            return ParseFile(fromId);

        throw new LaunchPlanException(
            $"找不到父版本 {id} 的 JSON。已查找：{exactJson} 以及 {_versionsDirectory} 下的版本。");
    }

    private string? FindJsonInVersionDirectory(string id)
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(_versionsDirectory))
            {
                var name = Path.GetFileName(directory);
                if (!string.Equals(name, id, StringComparison.OrdinalIgnoreCase))
                    continue;

                var expected = Path.Combine(directory, name + ".json");
                if (File.Exists(expected))
                    return expected;

                var any = Directory.EnumerateFiles(directory, "*.json").FirstOrDefault();
                if (any is not null)
                    return any;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private string? FindJsonByVersionId(string id)
    {
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(_versionsDirectory))
            {
                foreach (var jsonFile in Directory.EnumerateFiles(directory, "*.json"))
                {
                    try
                    {
                        using var document = JsonDocument.Parse(
                            File.ReadAllText(jsonFile, Encoding.UTF8),
                            DocumentOptions);

                        if (document.RootElement.ValueKind == JsonValueKind.Object &&
                            document.RootElement.TryGetProperty("id", out var idElement) &&
                            idElement.ValueKind == JsonValueKind.String &&
                            string.Equals(idElement.GetString(), id, StringComparison.OrdinalIgnoreCase))
                        {
                            return jsonFile;
                        }
                    }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    private static VersionDefinition ParseFile(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8), DocumentOptions);
            return VersionDefinition.Parse(document.RootElement);
        }
        catch (JsonException ex)
        {
            throw new LaunchPlanException($"版本 JSON 解析失败：{path}", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LaunchPlanException($"无法读取版本 JSON：{path}", ex);
        }
    }

    private static int? GetInt(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.TryGetInt32(out var number)
            ? number
            : null;
}
