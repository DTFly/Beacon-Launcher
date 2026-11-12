using System.Text;
using System.Text.Json;
using Beacon.Core.Versions;

namespace Beacon.Core.Launching;

public static class LaunchPlanFormatter
{
    public static string Format(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var builder = new StringBuilder();
        builder.AppendLine("启动计划");
        builder.AppendLine($"文件夹: {plan.FolderName} [{plan.FolderId}]");
        builder.AppendLine($"文件夹路径: {plan.FolderPath}");
        builder.AppendLine($"版本: {plan.VersionName}（id: {plan.VersionId}）");
        builder.AppendLine(
            $"基础版本: {plan.BaseVersion ?? "未知"} | 加载器: {DescribeLoader(plan.Loader, plan.LoaderVersion)}");
        builder.AppendLine($"隔离: {(plan.Isolated ? "是" : "否")}");
        builder.AppendLine($"游戏目录: {plan.GameDirectory}");
        builder.AppendLine($"版本目录: {plan.VersionDirectory}");
        builder.AppendLine(
            $"客户端 Jar: {plan.ClientJarPath}（{(plan.ClientJarExists ? "存在" : "缺失")}）");
        builder.AppendLine($"资源目录: {plan.AssetsDirectory}");
        builder.AppendLine(
            $"资源索引: {plan.AssetIndexId ?? "无"} -> {plan.AssetIndexPath}（{(plan.AssetIndexExists ? "存在" : "缺失")}）");
        builder.AppendLine($"Natives 目录: {plan.NativesDirectory}");
        builder.AppendLine($"主类: {plan.MainClass}");
        builder.AppendLine($"内存: -Xms{plan.MemoryMinMb}M -Xmx{plan.MemoryMaxMb}M");
        builder.AppendLine(
            $"Java: {plan.Java.DisplayLine}（要求: {plan.RequiredJavaMajor?.ToString() ?? "未声明"}，模式: {plan.JavaMode}）");

        if (!string.IsNullOrWhiteSpace(plan.JavaWarning))
            builder.AppendLine($"Java 警告: {plan.JavaWarning}");

        builder.AppendLine($"账号: {plan.Session.Name}（{plan.Session.UserType}）");
        builder.AppendLine($"UUID: {plan.Session.Uuid}");
        builder.AppendLine("Access Token: ***（仅保存在本次计划内存中）");

        builder.AppendLine();
        builder.AppendLine($"Classpath（{plan.Classpath.Count} 项）:");
        foreach (var entry in plan.Classpath)
        {
            builder.AppendLine(
                $"  [{(entry.Exists ? "存在" : "缺失")}] {entry.Path}");
        }

        builder.AppendLine();
        builder.AppendLine($"Natives（{plan.NativeJars.Count} 项）:");
        if (plan.NativeJars.Count == 0)
        {
            builder.AppendLine("  （无）");
        }
        else
        {
            foreach (var entry in plan.NativeJars)
            {
                builder.AppendLine(
                    $"  [{(entry.Exists ? "存在" : "缺失")}] {entry.Path}");
            }
        }

        builder.AppendLine();
        builder.AppendLine($"缺失文件（{plan.MissingFiles.Count}）:");
        if (plan.MissingFiles.Count == 0)
        {
            builder.AppendLine("  （无）");
        }
        else
        {
            foreach (var file in plan.MissingFiles)
            {
                builder.AppendLine($"  [{file.Kind}] {file.Path}");
                if (!string.IsNullOrWhiteSpace(file.Url))
                    builder.AppendLine($"      URL: {file.Url}");
            }
        }

        builder.AppendLine();
        builder.AppendLine($"警告（{plan.Warnings.Count}）:");
        if (plan.Warnings.Count == 0)
        {
            builder.AppendLine("  （无）");
        }
        else
        {
            foreach (var warning in plan.Warnings)
                builder.AppendLine($"  - {warning}");
        }

        builder.AppendLine();
        builder.AppendLine($"JVM 参数（{plan.JvmArguments.Count}）:");
        foreach (var argument in plan.JvmArguments)
            builder.AppendLine($"  {Redact(argument, plan.Session.AccessToken)}");

        builder.AppendLine();
        builder.AppendLine($"游戏参数（{plan.GameArguments.Count}）:");
        foreach (var argument in plan.GameArguments)
            builder.AppendLine($"  {Redact(argument, plan.Session.AccessToken)}");

        builder.AppendLine();
        builder.AppendLine("未解析占位符: 无");
        builder.AppendLine("命令预览（access token 已脱敏）:");
        builder.AppendLine(plan.CommandPreview);
        return builder.ToString();
    }

    public static string ToJson(LaunchPlan plan, JsonSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var token = plan.Session.AccessToken;
        var payload = new
        {
            plan.FolderId,
            plan.FolderName,
            plan.FolderPath,
            plan.VersionName,
            plan.VersionId,
            plan.BaseVersion,
            loader = plan.Loader.ToString(),
            plan.LoaderVersion,
            plan.Isolated,
            plan.GameDirectory,
            plan.VersionDirectory,
            plan.AssetsDirectory,
            plan.AssetIndexId,
            plan.AssetIndexPath,
            plan.AssetIndexExists,
            plan.ClientJarPath,
            plan.ClientJarExists,
            plan.NativesDirectory,
            plan.MainClass,
            plan.MemoryMinMb,
            plan.MemoryMaxMb,
            java = new
            {
                plan.Java.Path,
                plan.Java.MajorVersion,
                plan.Java.Is64Bit,
                plan.Java.Source,
                plan.Java.VersionString,
            },
            plan.RequiredJavaMajor,
            plan.JavaMode,
            plan.JavaWarning,
            session = new
            {
                plan.Session.Name,
                plan.Session.Uuid,
                accessToken = "***",
                plan.Session.UserType,
            },
            jvmArguments = RedactAll(plan.JvmArguments, token),
            gameArguments = RedactAll(plan.GameArguments, token),
            classpath = plan.Classpath,
            nativeJars = plan.NativeJars,
            missingFiles = plan.MissingFiles,
            plan.Warnings,
            commandPreview = plan.CommandPreview,
            unresolvedPlaceholders = Array.Empty<string>(),
        };

        return JsonSerializer.Serialize(payload, options);
    }

    private static IReadOnlyList<string> RedactAll(
        IReadOnlyList<string> values,
        string accessToken) =>
        values.Select(value => Redact(value, accessToken)).ToList();

    private static string Redact(string value, string accessToken) =>
        string.IsNullOrEmpty(accessToken)
            ? value
            : value.Replace(accessToken, "***", StringComparison.Ordinal);

    private static string DescribeLoader(LoaderKind loader, string? version)
    {
        var name = loader switch
        {
            LoaderKind.Vanilla => "原版",
            LoaderKind.Fabric => "Fabric",
            LoaderKind.Quilt => "Quilt",
            LoaderKind.Forge => "Forge",
            LoaderKind.NeoForge => "NeoForge",
            _ => loader.ToString(),
        };

        return string.IsNullOrWhiteSpace(version) ? name : $"{name} {version}";
    }
}
