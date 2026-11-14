using Beacon.Core.Utilities;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Beacon.Core.Files;
using Beacon.Core.Java;
using Beacon.Core.Launching;
using Beacon.Core.Versions;

namespace Beacon.Core.Install;

internal sealed class ForgeInstallerService
{
    private readonly Downloader _downloader;
    private readonly MojangVersionService _mojang;
    private readonly string _tempRoot;

    public ForgeInstallerService(
        Downloader downloader,
        MojangVersionService mojang,
        string tempRoot)
    {
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _mojang = mojang ?? throw new ArgumentNullException(nameof(mojang));
        ArgumentException.ThrowIfNullOrWhiteSpace(tempRoot);
        _tempRoot = Path.GetFullPath(tempRoot);
    }

    public async Task<JsonObject> InstallAsync(
        LoaderKind loader,
        string minecraftVersion,
        string loaderVersion,
        string installerPath,
        string gameDirectory,
        string librariesDirectory,
        string minecraftJarPath,
        JsonObject vanillaJson,
        IReadOnlyList<JavaInfo> javas,
        string? javaPath,
        MirrorMode mirror,
        IProgress<InstallProgress>? progress,
        IReadOnlyList<string> warnings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(vanillaJson);

        using var archive = ZipFile.OpenRead(installerPath);
        var profileEntry = archive.GetEntry("install_profile.json")
            ?? throw new InstallException("安装器中缺少 install_profile.json。");
        var profile = ReadObject(profileEntry);

        var profileMinecraft = profile.GetString("minecraft")
            ?? profile.GetString("minecraftVersion");
        if (!string.IsNullOrWhiteSpace(profileMinecraft) &&
            !string.Equals(profileMinecraft, minecraftVersion, StringComparison.OrdinalIgnoreCase))
        {
            throw new InstallException(
                $"安装器面向 Minecraft {profileMinecraft}，与请求的 {minecraftVersion} 不一致。");
        }

        if (profile["install"] is JsonObject install &&
            profile["versionInfo"] is JsonObject versionInfo)
        {
            await InstallLegacyProfileAsync(
                    archive,
                    install,
                    librariesDirectory,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);
            return versionInfo;
        }

        var jsonName = profile.GetString("json")
            ?? throw new InstallException("安装器 install_profile.json 缺少 json 字段。");
        var versionEntry = archive.GetEntry(TrimEntryName(jsonName))
            ?? throw new InstallException($"安装器中缺少 {jsonName}。");
        var loaderJson = ReadObject(versionEntry);

        ExtractBundledMaven(archive, librariesDirectory);

        if (profile["libraries"] is JsonArray libraries)
        {
            await DownloadLibrariesAsync(
                    libraries,
                    librariesDirectory,
                    mirror,
                    warnings,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (profile["path"] is JsonNode pathNode)
        {
            ExtractProfilePath(archive, pathNode, librariesDirectory);
        }

        var processors = profile["processors"] as JsonArray;
        if (processors is { Count: > 0 })
        {
            var requiredJava = MojangVersionService.GetJavaMajorVersion(vanillaJson) ?? 8;
            var java = SelectJava(javas, javaPath, requiredJava, loader, loaderVersion);

            // 使用启动器自己的 .bl 临时目录，安装结束后清理，
            // 不把中间文件写进游戏目录。
            var tempDirectory = Path.Combine(
                _tempRoot,
                "forge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDirectory);

            try
            {
                var isolatedMinecraftJar = Path.Combine(tempDirectory, "minecraft.jar");
                File.Copy(minecraftJarPath, isolatedMinecraftJar, overwrite: true);

                var vars = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["SIDE"] = "client",
                    ["MINECRAFT_JAR"] = Path.GetFullPath(isolatedMinecraftJar),
                    ["MINECRAFT_VERSION"] = minecraftVersion,
                    ["ROOT"] = Path.GetFullPath(gameDirectory),
                    ["INSTALLER"] = Path.GetFullPath(installerPath),
                    ["LIBRARY_DIR"] = Path.GetFullPath(librariesDirectory),
                };

                await PrepareDataAsync(
                        archive,
                        profile["data"],
                        vars,
                        tempDirectory,
                        librariesDirectory)
                    .ConfigureAwait(false);

                for (var index = 0; index < processors.Count; index++)
                {
                    if (processors[index] is not JsonObject processor)
                        continue;

                    if (!IsClientProcessor(processor))
                        continue;

                    progress?.Report(new InstallProgress(
                        "运行安装处理器",
                        index,
                        processors.Count,
                        $"{loader} {loaderVersion}"));

                    await RunProcessorAsync(
                            processor,
                            vars,
                            librariesDirectory,
                            minecraftVersion,
                            vanillaJson,
                            java,
                            archive,
                            tempDirectory,
                            mirror,
                            warnings,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            finally
            {
                PathUtility.TryDeleteDirectory(tempDirectory);
            }
        }

        return loaderJson;
    }

    private async Task InstallLegacyProfileAsync(
        ZipArchive archive,
        JsonObject install,
        string librariesDirectory,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        var descriptor = install.GetString("path")
            ?? throw new InstallException("旧版 Forge 安装器缺少 install.path。");
        var filePath = install.GetString("filePath");
        if (string.IsNullOrWhiteSpace(filePath))
            throw new InstallException("旧版 Forge 安装器缺少 install.filePath。");

        var relativePath = ArtifactPath(descriptor);
        var destination = Path.Combine(
            librariesDirectory,
            relativePath.Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(destination))
        {
            var entry = archive.GetEntry(TrimEntryName(filePath))
                ?? archive.GetEntry("maven/" + TrimEntryName(relativePath));
            if (entry is null)
                throw new InstallException($"安装器中找不到 {filePath}。");

            progress?.Report(new InstallProgress("提取加载器文件", 0, 1, relativePath));
            ExtractEntry(entry, destination);
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private async Task PrepareDataAsync(
        ZipArchive archive,
        JsonNode? dataNode,
        IDictionary<string, string> vars,
        string tempDirectory,
        string librariesDirectory)
    {
        if (dataNode is not JsonObject data)
            return;

        var extracted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in data)
        {
            string? raw;
            if (property.Value is JsonObject datum)
                raw = datum.GetString("client");
            else if (property.Value is JsonValue value && value.TryGetValue<string>(out var text))
                raw = text;
            else
                raw = null;

            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var parsed = ParseLiteral(
                raw,
                vars,
                literal => ResolveEmbeddedFile(
                    archive,
                    literal,
                    tempDirectory,
                    extracted),
                librariesDirectory);
            if (!string.IsNullOrWhiteSpace(parsed))
                vars[property.Key] = parsed;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private async Task RunProcessorAsync(
        JsonObject processor,
        IDictionary<string, string> vars,
        string librariesDirectory,
        string minecraftVersion,
        JsonObject vanillaJson,
        JavaInfo java,
        ZipArchive archive,
        string tempDirectory,
        MirrorMode mirror,
        IReadOnlyList<string> warnings,
        CancellationToken cancellationToken)
    {
        var outputSpecs = new List<(string Path, string Sha1)>();
        if (processor["outputs"] is JsonObject outputs)
        {
            foreach (var property in outputs)
            {
                var outputPath = ParseLiteral(
                    property.Key,
                    vars,
                    literal => literal,
                    librariesDirectory);
                var outputSha = ParseLiteral(
                    property.Value is JsonValue value && value.TryGetValue<string>(out var text)
                        ? text
                        : null,
                    vars,
                    literal => literal,
                    librariesDirectory);

                if (string.IsNullOrWhiteSpace(outputPath) ||
                    string.IsNullOrWhiteSpace(outputSha))
                {
                    throw new InstallException("安装器处理器输出配置无效。");
                }

                outputSpecs.Add((outputPath, outputSha));
            }
        }

        var allOutputsValid = outputSpecs.Count > 0;
        foreach (var (path, sha1) in outputSpecs)
        {
            if (!File.Exists(path) || !FileIntegrity.Matches(path, null, sha1))
            {
                allOutputsValid = false;
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        if (allOutputsValid)
            return;

        var args = ParseArguments(processor["args"], vars, librariesDirectory);
        if (TryGetOption(args, "--task") is "DOWNLOAD_MOJMAPS" &&
            string.Equals(TryGetOption(args, "--side"), "client", StringComparison.OrdinalIgnoreCase) &&
            !args.Contains("--sanitize", StringComparer.OrdinalIgnoreCase))
        {
            await DownloadMojangMappingsAsync(
                    args,
                    minecraftVersion,
                    vanillaJson,
                    mirror,
                    cancellationToken)
                .ConfigureAwait(false);
            ValidateOutputs(outputSpecs, warnings);
            return;
        }

        var jar = ParseArtifact(processor["jar"]);
        var jarPath = Path.Combine(
            librariesDirectory,
            jar.Path.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(jarPath))
        {
            await EnsureArtifactAsync(jar, librariesDirectory, mirror, cancellationToken)
                .ConfigureAwait(false);
        }

        var classpath = new List<string>();
        if (processor["classpath"] is JsonArray classpathNodes)
        {
            foreach (var item in classpathNodes)
            {
                var artifact = ParseArtifact(item);
                var path = Path.Combine(
                    librariesDirectory,
                    artifact.Path.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path))
                {
                    await EnsureArtifactAsync(artifact, librariesDirectory, mirror, cancellationToken)
                        .ConfigureAwait(false);
                }

                classpath.Add(path);
            }
        }

        classpath.Add(jarPath);

        var mainClass = ReadMainClass(jarPath);
        if (string.IsNullOrWhiteSpace(mainClass))
            throw new InstallException($"处理器 JAR 没有 Main-Class：{jarPath}");

        var command = new List<string>(classpath.Count + args.Count + 4)
        {
            "-cp",
            string.Join(Path.PathSeparator, classpath),
            mainClass,
        };
        command.AddRange(args);

        var psi = new ProcessStartInfo
        {
            FileName = java.Path,
            WorkingDirectory = Path.GetFullPath(Path.GetDirectoryName(librariesDirectory)
                ?? librariesDirectory),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in command)
            psi.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InstallException("无法启动安装器处理器。");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            var detail = string.Join(
                Environment.NewLine,
                new[] { stdout, stderr }
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .Select(Tail));
            throw new InstallException(
                $"安装器处理器 {jar.Descriptor} 退出码 {process.ExitCode}。{Environment.NewLine}{detail}");
        }

        ValidateOutputs(outputSpecs, warnings);
    }

    private async Task DownloadMojangMappingsAsync(
        IReadOnlyList<string> args,
        string minecraftVersion,
        JsonObject vanillaJson,
        MirrorMode mirror,
        CancellationToken cancellationToken)
    {
        var version = TryGetOption(args, "--version") ?? minecraftVersion;
        var output = TryGetOption(args, "--output")
            ?? throw new InstallException("DOWNLOAD_MOJMAPS 处理器缺少输出路径。");

        var javaJson = string.Equals(version, minecraftVersion, StringComparison.OrdinalIgnoreCase)
            ? vanillaJson
            : await _mojang.GetVersionJsonAsync(version, mirror, cancellationToken)
                .ConfigureAwait(false);

        var mappings = MojangVersionService.GetClientMappings(javaJson)
            ?? throw new InstallException($"Minecraft {version} 没有 client_mappings。");

        var directory = Path.GetDirectoryName(Path.GetFullPath(output));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        await _downloader
            .DownloadAsync(
                new RepairItem(
                    output,
                    RepairItemKind.Library,
                    mappings.Url,
                    mappings.Sha1,
                    mappings.Size,
                    $"client_mappings {version}"),
                mirror,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static void ValidateOutputs(
        IReadOnlyList<(string Path, string Sha1)> outputs,
        IReadOnlyList<string> warnings)
    {
        foreach (var (path, sha1) in outputs)
        {
            if (!File.Exists(path))
                throw new InstallException($"安装器处理器没有生成 {path}。");

            if (FileIntegrity.Matches(path, null, sha1))
                continue;

            if (path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) && PathUtility.IsZipArchive(path))
            {
                if (warnings is List<string> list)
                    list.Add($"处理器输出 {Path.GetFileName(path)} 的 SHA1 不一致，但 JAR 结构有效。");
                continue;
            }

            File.Delete(path);
            throw new InstallException(
                $"安装器处理器输出校验失败：{Path.GetFileName(path)}");
        }
    }

    private async Task DownloadLibrariesAsync(
        JsonArray libraries,
        string librariesDirectory,
        MirrorMode mirror,
        IReadOnlyList<string> warnings,
        CancellationToken cancellationToken)
    {
        var elements = ToElements(libraries);
        var resolved = LibraryResolver.ResolveElements(
            elements,
            librariesDirectory,
            new RuleContext(hasCustomResolution: true),
            message =>
            {
                if (warnings is List<string> list)
                    list.Add(message);
            });

        var failures = new List<string>();
        await Parallel.ForEachAsync(
                resolved,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Min(8, _downloader.MaxConcurrency),
                    CancellationToken = cancellationToken,
                },
                async (library, token) =>
                {
                    try
                    {
                        await _downloader
                            .DownloadAsync(
                                new RepairItem(
                                    library.Path,
                                    library.IsNative
                                        ? RepairItemKind.Native
                                        : RepairItemKind.Library,
                                    library.Url,
                                    library.Sha1,
                                    library.Size,
                                    library.Name),
                                mirror,
                                null,
                                token)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is DownloadFailedException or IOException or
                                                   UnauthorizedAccessException)
                    {
                        lock (failures)
                            failures.Add($"{library.Name}: {ex.Message}");
                    }
                })
            .ConfigureAwait(false);

        if (failures.Count > 0)
        {
            throw new InstallException(
                "安装器依赖下载失败：" + Environment.NewLine +
                string.Join(Environment.NewLine, failures.Take(8)));
        }
    }

    private async Task EnsureArtifactAsync(
        ArtifactSpec artifact,
        string librariesDirectory,
        MirrorMode mirror,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(
            librariesDirectory,
            artifact.Path.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(path))
            return;

        var url = artifact.Url;
        if (string.IsNullOrWhiteSpace(url))
            url = GuessMavenUrl(artifact.Descriptor);

        if (string.IsNullOrWhiteSpace(url))
            throw new InstallException($"找不到处理器依赖：{artifact.Descriptor}");

        await _downloader
            .DownloadAsync(
                new RepairItem(
                    path,
                    RepairItemKind.Library,
                    url,
                    null,
                    null,
                    artifact.Descriptor),
                mirror,
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static string? GuessMavenUrl(string descriptor)
    {
        var group = descriptor.Split(':')[0];
        var path = ArtifactPath(descriptor);
        var baseUrl = group switch
        {
            "net.minecraftforge" => "https://maven.minecraftforge.net/",
            "net.neoforged" => "https://maven.neoforged.net/releases/",
            "cpw.mods" => "https://maven.minecraftforge.net/",
            "de.oceanlabs.mcp" => "https://maven.minecraftforge.net/",
            _ => null,
        };

        return baseUrl is null ? null : baseUrl + path;
    }

    private void ExtractBundledMaven(ZipArchive archive, string librariesDirectory)
    {
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.Length == 0 ||
                !entry.FullName.StartsWith("maven/", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var relativePath = entry.FullName["maven/".Length..];
            if (string.IsNullOrWhiteSpace(relativePath))
                continue;

            var destination = Path.Combine(
                librariesDirectory,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(destination) && new FileInfo(destination).Length == entry.Length)
                continue;

            ExtractEntry(entry, destination);
        }
    }

    private static void ExtractProfilePath(
        ZipArchive archive,
        JsonNode pathNode,
        string librariesDirectory)
    {
        var descriptor = pathNode is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;
        if (string.IsNullOrWhiteSpace(descriptor))
            return;

        var relativePath = ArtifactPath(descriptor);
        var entry = archive.GetEntry("maven/" + relativePath);
        if (entry is null)
            return;

        var destination = Path.Combine(
            librariesDirectory,
            relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(destination))
            ExtractEntry(entry, destination);
    }

    private static string ResolveEmbeddedFile(
        ZipArchive archive,
        string literal,
        string tempDirectory,
        IDictionary<string, string> extracted)
    {
        var entryName = literal.TrimStart('/').Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(entryName))
            return literal;

        if (extracted.TryGetValue(entryName, out var cached))
            return cached;

        var entry = archive.GetEntry(entryName)
            ?? archive.GetEntry("maven/" + entryName);
        if (entry is null)
            return literal;

        var extension = Path.GetExtension(entryName);
        var fileName = Guid.NewGuid().ToString("N") + extension;
        var destination = Path.Combine(tempDirectory, fileName);
        ExtractEntry(entry, destination);
        extracted[entryName] = destination;
        return destination;
    }

    private static List<string> ParseArguments(
        JsonNode? node,
        IDictionary<string, string> vars,
        string librariesDirectory)
    {
        var result = new List<string>();
        if (node is not JsonArray arguments)
            return result;

        foreach (var argument in arguments)
        {
            if (argument is not JsonValue value || !value.TryGetValue<string>(out var text))
                continue;

            var parsed = ParseLiteral(text, vars, literal => literal, librariesDirectory);
            if (!string.IsNullOrWhiteSpace(parsed))
                result.Add(parsed);
        }

        return result;
    }

    private static string? TryGetOption(IReadOnlyList<string> args, string option)
    {
        for (var index = 0; index < args.Count - 1; index++)
        {
            if (string.Equals(args[index], option, StringComparison.OrdinalIgnoreCase))
                return args[index + 1];
        }

        return null;
    }

    private static bool IsClientProcessor(JsonObject processor)
    {
        if (processor["sides"] is not JsonArray sides)
            return true;

        return sides.Any(side =>
            side is JsonValue value &&
            value.TryGetValue<string>(out var text) &&
            string.Equals(text, "client", StringComparison.OrdinalIgnoreCase));
    }

    private static string? ParseLiteral(
        string? literal,
        IDictionary<string, string> vars,
        Func<string, string> plainConverter,
        string librariesDirectory)
    {
        if (string.IsNullOrWhiteSpace(literal))
            return null;

        if (IsSurrounded(literal, '{', '}'))
        {
            var key = literal[1..^1];
            return vars.TryGetValue(key, out var value) ? value : null;
        }

        if (IsSurrounded(literal, '\'', '\''))
            return literal[1..^1];

        if (IsSurrounded(literal, '[', ']'))
        {
            var relativePath = ArtifactPath(literal[1..^1]);
            return Path.Combine(
                librariesDirectory,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        return plainConverter(ReplaceTokens(literal, vars));
    }

    private static string ReplaceTokens(string value, IDictionary<string, string> vars)
    {
        var result = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];
            if (current == '\\')
            {
                if (index + 1 < value.Length)
                    result.Append(value[++index]);
                continue;
            }

            if (current is not ('{' or '\''))
            {
                result.Append(current);
                continue;
            }

            var closing = current == '{' ? '}' : '\'';
            var keyBuilder = new StringBuilder();
            var closed = false;
            for (var cursor = index + 1; cursor < value.Length; cursor++)
            {
                var inner = value[cursor];
                if (inner == '\\' && cursor + 1 < value.Length)
                {
                    keyBuilder.Append(value[++cursor]);
                    continue;
                }

                if (inner == closing)
                {
                    index = cursor;
                    closed = true;
                    break;
                }

                keyBuilder.Append(inner);
            }

            if (!closed)
                throw new InstallException($"安装器参数中的占位符未闭合：{value}");

            var key = keyBuilder.ToString();
            if (current == '\'')
            {
                result.Append(key);
            }
            else
            {
                if (!vars.TryGetValue(key, out var replacement))
                    throw new InstallException($"安装器参数引用了未知变量：{key}");
                result.Append(replacement);
            }
        }

        return result.ToString();
    }

    private static ArtifactSpec ParseArtifact(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var descriptor))
            return new ArtifactSpec(descriptor, ArtifactPath(descriptor), null);

        if (node is not JsonObject artifact)
            throw new InstallException("安装器中的依赖描述无效。");

        var name = artifact.GetString("name") ?? artifact.GetString("path")
            ?? throw new InstallException("安装器中的依赖缺少名称。");
        var path = artifact.GetString("path");
        var url = artifact.GetString("url");

        if (artifact["downloads"] is JsonObject downloads &&
            downloads["artifact"] is JsonObject downloadArtifact)
        {
            path ??= downloadArtifact.GetString("path");
            url ??= downloadArtifact.GetString("url");
        }

        return new ArtifactSpec(name, path ?? ArtifactPath(name), url);
    }

    private static string ArtifactPath(string descriptor)
    {
        var extension = "jar";
        var at = descriptor.IndexOf('@');
        if (at >= 0)
        {
            extension = descriptor[(at + 1)..];
            descriptor = descriptor[..at];
        }

        var parts = descriptor.Split(':');
        if (parts.Length < 3)
        {
            if (descriptor.Contains('/'))
                return descriptor;
            throw new InstallException($"无法解析安装器依赖：{descriptor}");
        }

        var group = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        var classifier = parts.Length >= 4 && parts[3].Length > 0
            ? "-" + parts[3]
            : string.Empty;
        var fileName = $"{artifact}-{version}{classifier}.{extension}";
        return $"{group}/{artifact}/{version}/{fileName}";
    }

    private static JavaInfo SelectJava(
        IReadOnlyList<JavaInfo> javas,
        string? javaPath,
        int requiredMajor,
        LoaderKind loader,
        string loaderVersion)
    {
        if (!string.IsNullOrWhiteSpace(javaPath))
        {
            var fullPath = Path.GetFullPath(javaPath);
            var configured = javas.FirstOrDefault(java =>
                string.Equals(Path.GetFullPath(java.Path), fullPath, StringComparison.OrdinalIgnoreCase));
            if (configured is not null)
                return configured;

            if (File.Exists(fullPath))
            {
                return new JavaInfo(
                    fullPath,
                    requiredMajor,
                    Is64Bit: true,
                    Source: "手动",
                    VersionString: "unknown");
            }

            throw new InstallException($"找不到指定的 Java：{javaPath}");
        }

        var candidates = javas
            .Where(java => java.MajorVersion >= requiredMajor)
            .OrderBy(java => java.MajorVersion)
            .ToList();
        if (candidates.Count > 0)
            return candidates[0];

        var fallback = javas.OrderByDescending(java => java.MajorVersion).FirstOrDefault();
        if (fallback is null)
        {
            throw new InstallException(
                $"安装 {loader} {loaderVersion} 需要 Java {requiredMajor} 或更高版本，" +
                "但没有检测到 Java。");
        }

        throw new InstallException(
            $"安装 {loader} {loaderVersion} 需要 Java {requiredMajor} 或更高版本，" +
            $"当前最高为 Java {fallback.MajorVersion}（{fallback.Path}）。");
    }

    private static string ReadMainClass(string jarPath)
    {
        using var archive = ZipFile.OpenRead(jarPath);
        var entry = archive.GetEntry("META-INF/MANIFEST.MF");
        if (entry is null)
            return string.Empty;

        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            lines.Add(line);

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? currentKey = null;
        var currentValue = new StringBuilder();

        void Commit()
        {
            if (currentKey is not null)
                attributes[currentKey] = currentValue.ToString().Trim();
            currentKey = null;
            currentValue.Clear();
        }

        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                Commit();
                continue;
            }

            if (line[0] == ' ' && currentKey is not null)
            {
                currentValue.Append(line[1..]);
                continue;
            }

            Commit();
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;

            currentKey = line[..colon].Trim();
            currentValue.Append(line[(colon + 1)..].Trim());
        }

        Commit();
        return attributes.GetValueOrDefault("Main-Class") ?? string.Empty;
    }

    private static JsonObject ReadObject(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        try
        {
            return JsonNode.Parse(stream) as JsonObject
                ?? throw new InstallException($"安装器 JSON 根节点无效：{entry.FullName}");
        }
        catch (JsonException ex)
        {
            throw new InstallException($"安装器 JSON 解析失败：{entry.FullName}", ex);
        }
    }

    private static IReadOnlyList<JsonElement> ToElements(JsonArray array)
    {
        var element = JsonSerializer.SerializeToElement(array);
        return element.ValueKind != JsonValueKind.Array
            ? []
            : element.EnumerateArray().Select(item => item.Clone()).ToList();
    }

    private static void ExtractEntry(ZipArchiveEntry entry, string destination)
    {
        var directory = Path.GetDirectoryName(destination);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var temp = destination + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            entry.ExtractToFile(temp, overwrite: true);
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static string TrimEntryName(string value) => value.TrimStart('/');

    private static bool IsSurrounded(string value, char start, char end) =>
        value.Length >= 2 && value[0] == start && value[^1] == end;

    private static string Tail(string value)
    {
        const int max = 3000;
        return value.Length <= max ? value : value[^max..];
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }


    private sealed record ArtifactSpec(string Descriptor, string Path, string? Url);
}
