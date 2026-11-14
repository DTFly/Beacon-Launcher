using Beacon.Core.Utilities;
using System.Text.Json.Nodes;

namespace Beacon.Core.Install;

/// <summary>
/// 将原版 JSON 与加载器 JSON 合并成一个独立的版本 JSON。
/// 输出不包含 inheritsFrom / jar / patches，因此不会要求磁盘上存在
/// 另一个“原版版本目录”；其他启动器也能直接读取。
/// </summary>
internal static class VersionJsonMerger
{
    public static JsonObject Merge(
        JsonObject vanilla,
        JsonObject? loader,
        string instanceId,
        string minecraftVersion)
    {
        ArgumentNullException.ThrowIfNull(vanilla);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(minecraftVersion);

        var result = (JsonObject)vanilla.DeepClone();
        result["id"] = instanceId;
        result["clientVersion"] = minecraftVersion;
        result.Remove("inheritsFrom");
        result.Remove("jar");
        result.Remove("patches");
        result.Remove("root");
        result.Remove("_comment_");

        if (loader is null)
            return result;

        if (loader.GetString("mainClass") is { Length: > 0 } mainClass)
            result["mainClass"] = mainClass;

        if (loader["libraries"] is JsonArray loaderLibraries)
        {
            result["libraries"] = MergeLibraries(
                vanilla["libraries"] as JsonArray,
                loaderLibraries);
        }

        MergeArguments(result, vanilla, loader);
        MergeDownloads(result, vanilla, loader);

        foreach (var property in new[]
                 {
                     "assetIndex",
                     "assets",
                     "javaVersion",
                     "logging",
                     "type",
                     "minimumLauncherVersion",
                     "complianceLevel",
                     "releaseTime",
                     "time",
                 })
        {
            if (loader[property] is not null)
                result[property] = loader[property]!.DeepClone();
        }

        result["id"] = instanceId;
        result["clientVersion"] = minecraftVersion;
        return result;
    }

    private static JsonArray MergeLibraries(JsonArray? vanillaLibraries, JsonArray loaderLibraries)
    {
        var loaderByKey = new Dictionary<string, JsonNode>(StringComparer.OrdinalIgnoreCase);
        var loaderKeyOrder = new List<string>();
        var unkeyed = new List<JsonNode>();

        foreach (var library in loaderLibraries)
        {
            if (library is null)
                continue;

            var key = LibraryKey(library);
            if (key is null)
            {
                unkeyed.Add(library.DeepClone());
                continue;
            }

            if (!loaderByKey.ContainsKey(key))
                loaderKeyOrder.Add(key);
            loaderByKey[key] = library.DeepClone();
        }

        var result = new JsonArray();
        var usedLoaderKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (vanillaLibraries is not null)
        {
            foreach (var library in vanillaLibraries)
            {
                if (library is null)
                    continue;

                var key = LibraryKey(library);
                if (key is not null && loaderByKey.TryGetValue(key, out var replacement))
                {
                    if (usedLoaderKeys.Add(key))
                        result.Add(replacement.DeepClone());
                    continue;
                }

                result.Add(library.DeepClone());
            }
        }

        foreach (var key in loaderKeyOrder)
        {
            if (usedLoaderKeys.Add(key))
                result.Add(loaderByKey[key].DeepClone());
        }

        foreach (var library in unkeyed)
            result.Add(library.DeepClone());

        return result;
    }

    private static void MergeArguments(JsonObject result, JsonObject vanilla, JsonObject loader)
    {
        var vanillaArguments = vanilla["arguments"] as JsonObject;
        var loaderArguments = loader["arguments"] as JsonObject;
        var vanillaLegacy = vanilla.GetString("minecraftArguments");
        var loaderLegacy = loader.GetString("minecraftArguments");

        if (vanillaArguments is null && loaderArguments is null)
        {
            var legacy = loaderLegacy ?? vanillaLegacy;
            if (string.IsNullOrWhiteSpace(legacy))
            {
                result.Remove("arguments");
                result.Remove("minecraftArguments");
            }
            else
            {
                result["minecraftArguments"] = legacy;
            }

            return;
        }

        var merged = new JsonObject();
        var game = new JsonArray();

        // 老版本只提供 minecraftArguments；如果加载器改用 arguments，
        // 需要先把原版参数展开，否则会丢掉 --username 等客户端参数。
        var vanillaGame = vanillaArguments?["game"] as JsonArray;
        if (vanillaGame is null && !string.IsNullOrWhiteSpace(vanillaLegacy))
        {
            AppendLegacy(game, vanillaLegacy);
        }
        else
        {
            AppendClones(game, vanillaGame);
        }

        var loaderGame = loaderArguments?["game"] as JsonArray;
        if (loaderGame is null && !string.IsNullOrWhiteSpace(loaderLegacy))
        {
            AppendLegacy(game, loaderLegacy);
        }
        else
        {
            AppendClones(game, loaderGame);
        }

        var jvm = new JsonArray();
        AppendClones(jvm, vanillaArguments?["jvm"] as JsonArray);
        AppendClones(jvm, loaderArguments?["jvm"] as JsonArray);

        var userJvm = new JsonArray();
        AppendClones(userJvm, vanillaArguments?["default-user-jvm"] as JsonArray);
        AppendClones(userJvm, loaderArguments?["default-user-jvm"] as JsonArray);

        if (game.Count > 0)
            merged["game"] = game;
        if (jvm.Count > 0)
            merged["jvm"] = jvm;
        if (userJvm.Count > 0)
            merged["default-user-jvm"] = userJvm;

        if (merged.Count > 0)
            result["arguments"] = merged;
        else
            result.Remove("arguments");

        if (game.Count > 0)
        {
            result.Remove("minecraftArguments");
        }
        else if (!string.IsNullOrWhiteSpace(loaderLegacy))
        {
            result["minecraftArguments"] = loaderLegacy;
        }
        else if (!string.IsNullOrWhiteSpace(vanillaLegacy))
        {
            result["minecraftArguments"] = vanillaLegacy;
        }
    }

    private static void MergeDownloads(JsonObject result, JsonObject vanilla, JsonObject loader)
    {
        if (loader["downloads"] is not JsonObject loaderDownloads)
            return;

        var downloads = result["downloads"] as JsonObject;
        if (downloads is null)
        {
            downloads = new JsonObject();
            result["downloads"] = downloads;
        }

        foreach (var property in loaderDownloads)
        {
            // 客户端 Jar 始终是原版 Jar；加载器自己的 client Jar 由安装器
            // 写入 libraries，不能覆盖这里。
            if (string.Equals(property.Key, "client", StringComparison.OrdinalIgnoreCase))
                continue;

            downloads[property.Key] = property.Value?.DeepClone();
        }

        if (vanilla["downloads"] is JsonObject vanillaDownloads &&
            vanillaDownloads["client"] is { } vanillaClient &&
            downloads["client"] is null)
        {
            downloads["client"] = vanillaClient.DeepClone();
        }
    }

    private static void AppendClones(JsonArray target, JsonArray? source)
    {
        if (source is null)
            return;

        foreach (var item in source)
        {
            if (item is not null)
                target.Add(item.DeepClone());
        }
    }

    private static void AppendLegacy(JsonArray target, string arguments)
    {
        foreach (var argument in arguments.Split(
                     [' ', '\t', '\r', '\n'],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            target.Add(argument);
        }
    }

    private static string? LibraryKey(JsonNode node)
    {
        if (node is not JsonObject library)
            return null;

        var name = library.GetString("name");
        if (!string.IsNullOrWhiteSpace(name))
        {
            var at = name.IndexOf('@');
            if (at >= 0)
                name = name[..at];

            var parts = name.Split(':');
            if (parts.Length >= 2)
            {
                var classifier = parts.Length >= 4 ? parts[3] : string.Empty;
                return parts[0] + ":" + parts[1] + ":" + classifier;
            }

            return name;
        }

        var path = (library["downloads"] as JsonObject)?["artifact"] is JsonObject artifact
            ? artifact.GetString("path")
            : null;
        return string.IsNullOrWhiteSpace(path) ? null : "path:" + path;
    }
}
