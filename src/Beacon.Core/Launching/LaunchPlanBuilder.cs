using Beacon.Core.Utilities;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Beacon.Core.Auth;
using Beacon.Core.Build;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Java;
using Beacon.Core.Versions;

namespace Beacon.Core.Launching;

public sealed record LaunchOptions(
    string? JavaPath = null,
    string? AccountIdOrName = null,
    LaunchSession? Session = null);

public sealed partial class LaunchPlanBuilder
{
    private static readonly string[] MemoryArgumentPrefixes = ["-Xms", "-Xmx", "-Xmn"];

    private readonly BlPaths _paths;
    private readonly GameFolderService _folderService;
    private readonly VersionScanner _scanner;
    private readonly AccountService _accounts;
    private readonly GlobalSettingsService _settingsService;
    private readonly InstanceSettingsService _instanceSettings;

    public LaunchPlanBuilder(
        BlPaths paths,
        GameFolderService folderService,
        VersionScanner scanner,
        AccountService accounts,
        ConfigService configService)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _folderService = folderService ?? throw new ArgumentNullException(nameof(folderService));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _settingsService = new GlobalSettingsService(
            configService ?? throw new ArgumentNullException(nameof(configService)));
        _instanceSettings = new InstanceSettingsService(configService);
    }

    public LaunchPlan Build(
        string folderIdOrPath,
        string versionNameOrId,
        LaunchOptions? options = null,
        IReadOnlyList<JavaInfo>? javas = null)
    {
        var folder = _folderService.FindFolder(folderIdOrPath)
            ?? throw new LaunchPlanException($"找不到游戏文件夹：{folderIdOrPath}");

        if (!folder.Exists)
            throw new LaunchPlanException($"游戏文件夹不可用：{folder.Path}");

        var settings = LoadSettings();
        var scan = _scanner.Scan(folder);
        var summary = scan.Versions.FirstOrDefault(v =>
                          string.Equals(v.FolderName, versionNameOrId, StringComparison.OrdinalIgnoreCase))
                      ?? scan.Versions.FirstOrDefault(v =>
                          string.Equals(v.VersionId, versionNameOrId, StringComparison.OrdinalIgnoreCase));

        if (summary is null)
        {
            var available = scan.Versions.Count == 0
                ? "无"
                : string.Join("、", scan.Versions.Select(v => v.FolderName));
            throw new LaunchPlanException(
                $"在文件夹 {folder.Name} 中找不到版本 {versionNameOrId}。可用版本：{available}");
        }

        return Build(folder, summary, options, javas, settings);
    }

    public LaunchPlan Build(
        GameFolder folder,
        VersionSummary summary,
        LaunchOptions? options = null,
        IReadOnlyList<JavaInfo>? javas = null,
        GlobalSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(summary);

        settings ??= LoadSettings();
        var effectiveSettings = _instanceSettings.Resolve(settings, folder.Id, summary.FolderName);
        GlobalSettingsService.Normalize(effectiveSettings);
        GlobalSettingsService.Validate(effectiveSettings);
        _paths.EnsureCreated();

        var definition = new VersionRepository(folder.Path).Load(summary);
        var modernNatives = UsesModernNativesLayout(definition);
        var versionDirectory = Path.GetFullPath(Path.Combine(folder.Path, "versions", summary.FolderName));
        var gameDirectory = Path.GetFullPath(summary.Isolated ? versionDirectory : folder.Path);
        var assetsDirectory = Path.GetFullPath(Path.Combine(folder.Path, "assets"));
        var librariesDirectory = Path.GetFullPath(Path.Combine(folder.Path, "libraries"));
        var nativesDirectory = Path.Combine(_paths.NativesDirectory, PathUtility.SanitizeFileName(folder.Id, "unnamed", trimTrailingDots: true), PathUtility.SanitizeFileName(summary.FolderName, "unnamed", trimTrailingDots: true));
        var mainClass = string.IsNullOrWhiteSpace(definition.MainClass)
            ? throw new LaunchPlanException($"版本 {summary.FolderName} 没有 mainClass，无法生成启动计划。")
            : definition.MainClass;

        var warnings = new List<string>();
        var missingFiles = new List<MissingFile>();

        void Warn(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message) && !warnings.Contains(message))
                warnings.Add(message);
        }

        void Missing(string path, string kind, string? url)
        {
            if (missingFiles.All(file =>
                    !string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                missingFiles.Add(new MissingFile(path, kind, url));
            }
        }

        var ruleContext = new RuleContext(hasCustomResolution: true);
        var classpath = new List<ClasspathEntry>();
        var nativeJars = new List<ClasspathEntry>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var assetIndexId = definition.AssetIndexId ?? definition.Assets;
        if (!string.IsNullOrWhiteSpace(assetIndexId) && !GameFileLayout.IsSafeFileId(assetIndexId))
        {
            Warn($"资源索引 ID 无效，已忽略：{assetIndexId}");
            assetIndexId = null;
        }

        var assetIndexPath = string.IsNullOrWhiteSpace(assetIndexId)
            ? string.Empty
            : Path.Combine(assetsDirectory, "indexes", assetIndexId + ".json");
        var assetIndexExists = assetIndexPath.Length > 0 && File.Exists(assetIndexPath);

        if (string.IsNullOrWhiteSpace(assetIndexId))
        {
            Warn("版本 JSON 没有声明资源索引（assetIndex/assets）。");
        }
        else if (!assetIndexExists)
        {
            Missing(assetIndexPath, "资源索引", definition.AssetIndexUrl);
        }

        LegacyAssetLayout? legacyAssets = null;
        var gameAssetsDirectory = assetsDirectory;
        if (assetIndexExists)
        {
            try
            {
                legacyAssets = LegacyAssetMapper.ReadLayout(
                    assetIndexPath,
                    assetsDirectory,
                    gameDirectory,
                    assetIndexId!);
                foreach (var warning in legacyAssets.Warnings)
                    Warn(warning);

                // 1.6.x 的 ${game_assets} 必须指向 virtual 目录；
                // 现代版本不会声明 virtual，保持 assets 根目录不变。
                if (legacyAssets.VirtualDirectory is { } virtualDirectory)
                    gameAssetsDirectory = virtualDirectory;
            }
            catch (Exception ex) when (ex is LegacyAssetException or IOException or
                                           UnauthorizedAccessException)
            {
                Warn($"旧版资源信息读取失败，已按普通资源目录处理：{ex.Message}");
            }
        }

        var loggingPath = ResolveLoggingPath(definition, assetsDirectory, Missing, Warn);

        AddLibraries(
            definition,
            librariesDirectory,
            ruleContext,
            classpath,
            nativeJars,
            seenPaths,
            Missing,
            Warn);

        var clientJarPath = GameFileLayout.ResolveClientJarPath(folder, summary, definition);
        var clientJarExists = File.Exists(clientJarPath);
        if (!clientJarExists)
            Missing(clientJarPath, "客户端 Jar", definition.ClientJarUrl);

        if (seenPaths.Add(clientJarPath))
        {
            classpath.Insert(0, new ClasspathEntry(
                clientJarPath,
                clientJarExists,
                "client"));
        }

        // 现代版本由 LWJGL 从 classpath 解压非核心本地库到 SharedLibraryExtractPath。
        if (modernNatives)
            classpath.AddRange(nativeJars);

        var javaList = javas ?? new JavaScanner(_paths.RuntimeDirectory).Scan().Javas;
        var javaSelection = new JavaSelector().Resolve(
            javaList,
            effectiveSettings,
            definition.JavaMajor,
            summary.BaseVersion,
            options?.JavaPath);

        Warn(javaSelection.Warning);

        var session = options?.Session
            ?? AccountService.CreateSession(ResolveAccount(options?.AccountIdOrName));

        var classpathString = string.Join(Path.PathSeparator, classpath.Select(entry => entry.Path));
        var placeholders = BuildPlaceholders(
            session,
            effectiveSettings,
            assetIndexId,
            assetsDirectory,
            gameAssetsDirectory,
            gameDirectory,
            nativesDirectory,
            librariesDirectory,
            classpathString,
            loggingPath,
            definition.Type,
            definition.Id ?? summary.VersionId);

        var jvmArguments = BuildJvmArguments(
            definition,
            effectiveSettings,
            ruleContext,
            placeholders,
            classpathString,
            nativesDirectory,
            loggingPath);

        var gameArguments = BuildGameArguments(
            definition,
            effectiveSettings,
            ruleContext,
            placeholders,
            session);

        if (missingFiles.Count > 0)
        {
            Warn($"有 {missingFiles.Count} 个文件缺失；请在实例管理中运行修复后再启动。");
        }

        WarnIfClasspathMissing(classpath, Warn);
        WarnIfNativesMissing(nativeJars, Warn);

        var commandPreview = BuildCommandPreview(
            javaSelection.Java.Path,
            jvmArguments,
            mainClass,
            gameArguments,
            session.AccessToken);

        return new LaunchPlan(
            FolderId: folder.Id,
            FolderName: folder.Name,
            FolderPath: folder.Path,
            VersionName: summary.FolderName,
            VersionId: definition.Id ?? summary.VersionId,
            BaseVersion: summary.BaseVersion,
            Loader: summary.Loader,
            LoaderVersion: summary.LoaderVersion,
            Isolated: summary.Isolated,
            GameDirectory: gameDirectory,
            VersionDirectory: versionDirectory,
            AssetsDirectory: assetsDirectory,
            AssetIndexId: assetIndexId,
            AssetIndexPath: assetIndexPath,
            AssetIndexExists: assetIndexExists,
            ClientJarPath: clientJarPath,
            ClientJarExists: clientJarExists,
            NativesDirectory: nativesDirectory,
            ModernNatives: modernNatives,
            MainClass: mainClass,
            MemoryMinMb: effectiveSettings.MinMemoryMb,
            MemoryMaxMb: effectiveSettings.MaxMemoryMb,
            Java: javaSelection.Java,
            RequiredJavaMajor: definition.JavaMajor,
            JavaMode: javaSelection.Mode,
            JavaWarning: javaSelection.Warning,
            Session: session,
            JvmArguments: jvmArguments,
            GameArguments: gameArguments,
            Classpath: classpath,
            NativeJars: nativeJars,
            MissingFiles: missingFiles,
            Warnings: warnings,
            CommandPreview: commandPreview,
            LegacyAssets: legacyAssets);
    }

    private GlobalSettings LoadSettings()
    {
        var settings = _settingsService.Get();
        GlobalSettingsService.Normalize(settings);
        GlobalSettingsService.Validate(settings);
        return settings;
    }

    private static string? ResolveLoggingPath(
        VersionDefinition definition,
        string assetsDirectory,
        Action<string, string, string?> missing,
        Action<string?> warn)
    {
        if (definition.Logging is null)
            return null;

        if (string.IsNullOrWhiteSpace(definition.Logging.FileId))
        {
            warn("版本 JSON 声明了日志配置，但没有文件 ID。");
            return null;
        }

        if (!GameFileLayout.IsSafeFileId(definition.Logging.FileId))
        {
            warn("日志配置的文件 ID 无效，已跳过。");
            return null;
        }

        var path = Path.Combine(assetsDirectory, "log_configs", definition.Logging.FileId);
        if (!File.Exists(path))
            missing(path, "日志配置", definition.Logging.Url);

        return path;
    }

    private static bool UsesModernNativesLayout(VersionDefinition definition)
    {
        foreach (var entry in definition.JvmArguments)
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                if (IsModernNativesArgument(entry.GetString()))
                    return true;
            }
            else if (entry.ValueKind == JsonValueKind.Object &&
                     entry.TryGetProperty("value", out var value))
            {
                if (value.ValueKind == JsonValueKind.String &&
                    IsModernNativesArgument(value.GetString()))
                {
                    return true;
                }

                if (value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String &&
                            IsModernNativesArgument(item.GetString()))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static bool IsModernNativesArgument(string? value) =>
        value is not null &&
        (value.Contains("${natives_directory}/java", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("SharedLibraryExtractPath", StringComparison.OrdinalIgnoreCase));

    private static void AddLibraries(
        VersionDefinition definition,
        string librariesDirectory,
        RuleContext ruleContext,
        List<ClasspathEntry> classpath,
        List<ClasspathEntry> nativeJars,
        HashSet<string> seenPaths,
        Action<string, string, string?> missing,
        Action<string?> warn)
    {
        foreach (var library in LibraryResolver.Resolve(
                     definition,
                     librariesDirectory,
                     ruleContext,
                     message => warn(message)))
        {
            if (!seenPaths.Add(library.Path))
                continue;

            var exists = File.Exists(library.Path);

            if (library.IsNative)
            {
                nativeJars.Add(new ClasspathEntry(library.Path, exists, "native"));
                if (!exists)
                    missing(library.Path, "本地库", library.Url);
            }
            else
            {
                classpath.Add(new ClasspathEntry(library.Path, exists, "library"));
                if (!exists)
                    missing(library.Path, "类路径库", library.Url);
            }
        }
    }

    private AccountEntry ResolveAccount(string? accountIdOrName)
    {
        var account = string.IsNullOrWhiteSpace(accountIdOrName)
            ? _accounts.GetSelected()
            : _accounts.GetAccounts().FirstOrDefault(a =>
                  string.Equals(a.Id.ToString("N"), accountIdOrName, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(a.Id.ToString("D"), accountIdOrName, StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(a.Name, accountIdOrName, StringComparison.OrdinalIgnoreCase));

        if (account is null)
        {
            throw new AccountException(string.IsNullOrWhiteSpace(accountIdOrName)
                ? "没有可用账号。请先运行 beacon login offline <name>。"
                : $"找不到账号：{accountIdOrName}");
        }

        return account;
    }

    private static Dictionary<string, string> BuildPlaceholders(
        LaunchSession session,
        GlobalSettings settings,
        string? assetIndexId,
        string assetsDirectory,
        string gameAssetsDirectory,
        string gameDirectory,
        string nativesDirectory,
        string librariesDirectory,
        string classpath,
        string? loggingPath,
        string? versionType,
        string versionName)
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["auth_player_name"] = session.Name,
            ["auth_uuid"] = session.Uuid.Replace("-", string.Empty, StringComparison.Ordinal),
            ["auth_access_token"] = session.AccessToken,
            ["auth_xuid"] = session.Xuid ?? string.Empty,
            ["clientid"] = session.ClientId ?? string.Empty,
            ["user_type"] = session.UserType,
            ["version_name"] = versionName,
            ["version_type"] = versionType ?? "release",
            ["game_directory"] = gameDirectory,
            ["assets_root"] = assetsDirectory,
            ["game_assets"] = gameAssetsDirectory,
            ["assets_index_name"] = assetIndexId ?? string.Empty,
            ["natives_directory"] = nativesDirectory,
            ["library_directory"] = librariesDirectory,
            ["classpath"] = classpath,
            ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["launcher_name"] = BuildInfo.GameLauncherName,
            ["launcher_version"] = BuildInfo.GameLauncherVersion,
            ["resolution_width"] = settings.WindowWidth.ToString(CultureInfo.InvariantCulture),
            ["resolution_height"] = settings.WindowHeight.ToString(CultureInfo.InvariantCulture),
            ["quickPlayPath"] = string.Empty,
            ["quickPlaySingleplayer"] = string.Empty,
            ["quickPlayMultiplayer"] = string.Empty,
            ["quickPlayRealms"] = string.Empty,
            ["path"] = loggingPath ?? string.Empty,
            ["profile_name"] = session.Name,
            ["user_properties"] = "{}",
        };
    }

    private static List<string> BuildJvmArguments(
        VersionDefinition definition,
        GlobalSettings settings,
        RuleContext ruleContext,
        IReadOnlyDictionary<string, string> placeholders,
        string classpath,
        string nativesDirectory,
        string? loggingPath)
    {
        var jvm = new List<string>
        {
            $"-Xms{settings.MinMemoryMb}M",
            $"-Xmx{settings.MaxMemoryMb}M",
        };

        AddArgumentEntries(
            definition.DefaultUserJvmArguments,
            ruleContext,
            placeholders,
            jvm,
            skipMemoryArguments: true);

        AddArgumentEntries(
            definition.JvmArguments,
            ruleContext,
            placeholders,
            jvm,
            skipMemoryArguments: true);

        foreach (var custom in settings.JvmArgs)
        {
            if (IsMemoryArgument(custom))
                continue;

            jvm.Add(ResolveTemplate(custom, placeholders));
        }

        var hasLibraryPath = jvm.Any(arg =>
            arg.StartsWith("-Djava.library.path=", StringComparison.OrdinalIgnoreCase));
        if (!hasLibraryPath)
            InsertBeforeClasspath(jvm, "-Djava.library.path=" + nativesDirectory);

        if (definition.Logging is not null && loggingPath is not null)
        {
            var loggingArgument = ResolveTemplate(definition.Logging.Argument, placeholders);
            if (!jvm.Any(arg => arg.StartsWith("-Dlog4j.configurationFile=", StringComparison.OrdinalIgnoreCase)))
                InsertBeforeClasspath(jvm, loggingArgument);
        }

        var hasClasspath = jvm.Any(arg => arg is "-cp" or "-classpath");
        if (!hasClasspath)
        {
            jvm.Add("-cp");
            jvm.Add(classpath);
        }
        else if (!jvm.Contains(classpath, StringComparer.Ordinal))
        {
            var index = jvm.FindIndex(arg => arg is "-cp" or "-classpath");
            if (index >= 0 && index + 1 < jvm.Count)
                jvm.Insert(index + 1, classpath);
            else
                jvm.Add(classpath);
        }

        return jvm;
    }

    private static List<string> BuildGameArguments(
        VersionDefinition definition,
        GlobalSettings settings,
        RuleContext ruleContext,
        IReadOnlyDictionary<string, string> placeholders,
        LaunchSession session)
    {
        var game = new List<string>();

        if (definition.GameArguments.Count > 0)
        {
            AddArgumentEntries(
                definition.GameArguments,
                ruleContext,
                placeholders,
                game,
                skipMemoryArguments: false);
        }
        else if (!string.IsNullOrWhiteSpace(definition.MinecraftArguments))
        {
            foreach (var argument in definition.MinecraftArguments.Split(
                         ' ',
                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                game.Add(ResolveTemplate(argument, placeholders));
            }
        }
        else
        {
            game.AddRange(
            [
                "--username", session.Name,
                "--version", placeholders["version_name"],
                "--gameDir", placeholders["game_directory"],
                "--assetsDir", placeholders["game_assets"],
                "--assetIndex", placeholders["assets_index_name"],
                "--uuid", placeholders["auth_uuid"],
                "--accessToken", session.AccessToken,
                "--userType", session.UserType,
                "--versionType", placeholders["version_type"],
            ]);
        }

        if (settings.FullScreen &&
            !game.Contains("--fullscreen", StringComparer.OrdinalIgnoreCase))
        {
            game.Add("--fullscreen");
        }

        return game;
    }

    private static void AddArgumentEntries(
        IReadOnlyList<JsonElement> entries,
        RuleContext ruleContext,
        IReadOnlyDictionary<string, string> placeholders,
        List<string> target,
        bool skipMemoryArguments)
    {
        foreach (var entry in entries)
        {
            if (entry.ValueKind == JsonValueKind.String)
            {
                AddResolved(entry.GetString(), placeholders, target, skipMemoryArguments);
                continue;
            }

            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            if (entry.TryGetProperty("rules", out var rules) &&
                !RuleEvaluator.IsAllowed(rules, ruleContext))
            {
                continue;
            }

            if (!entry.TryGetProperty("value", out var value))
                continue;

            if (value.ValueKind == JsonValueKind.String)
            {
                AddResolved(value.GetString(), placeholders, target, skipMemoryArguments);
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        AddResolved(item.GetString(), placeholders, target, skipMemoryArguments);
                }
            }
        }
    }

    private static void AddResolved(
        string? value,
        IReadOnlyDictionary<string, string> placeholders,
        List<string> target,
        bool skipMemoryArguments)
    {
        if (string.IsNullOrEmpty(value))
            return;

        if (skipMemoryArguments && IsMemoryArgument(value))
            return;

        target.Add(ResolveTemplate(value, placeholders));
    }

    private static bool IsMemoryArgument(string argument) =>
        MemoryArgumentPrefixes.Any(prefix =>
            argument.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static void InsertBeforeClasspath(List<string> jvm, string argument)
    {
        var index = jvm.FindIndex(item => item is "-cp" or "-classpath");
        if (index < 0)
            jvm.Add(argument);
        else
            jvm.Insert(index, argument);
    }

    private static string ResolveTemplate(
        string template,
        IReadOnlyDictionary<string, string> placeholders)
    {
        var result = PlaceholderRegex().Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            if (!placeholders.TryGetValue(name, out var value))
                throw new LaunchPlanException($"无法解析占位符：${{{name}}}");

            return value;
        });

        if (result.Contains("${", StringComparison.Ordinal))
            throw new LaunchPlanException($"启动参数中仍有未解析的占位符：{result}");

        return result;
    }

    private static void WarnIfClasspathMissing(
        IReadOnlyList<ClasspathEntry> classpath,
        Action<string?> warn)
    {
        var missing = classpath.Count(entry => !entry.Exists);
        if (missing > 0)
            warn($"classpath 中有 {missing} 个文件不存在。");
    }

    private static void WarnIfNativesMissing(
        IReadOnlyList<ClasspathEntry> nativeJars,
        Action<string?> warn)
    {
        var missing = nativeJars.Count(entry => !entry.Exists);
        if (missing > 0)
            warn($"natives 中有 {missing} 个文件不存在。");
    }

    private static string BuildCommandPreview(
        string javaPath,
        IReadOnlyList<string> jvmArguments,
        string mainClass,
        IReadOnlyList<string> gameArguments,
        string accessToken)
    {
        var arguments = new List<string>(jvmArguments.Count + gameArguments.Count + 2)
        {
            javaPath,
        };
        arguments.AddRange(jvmArguments);
        arguments.Add(mainClass);
        arguments.AddRange(gameArguments);

        return string.Join(' ', arguments.Select(argument =>
            QuoteArgument(LogRedaction.Redact(argument, accessToken))));
    }

    private static string QuoteArgument(string argument)
    {
        if (argument.Length == 0)
            return "\"\"";

        if (!argument.Any(char.IsWhiteSpace) && !argument.Contains('"'))
            return argument;

        return "\"" + argument.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    [GeneratedRegex(@"\$\{([^}]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();
}
