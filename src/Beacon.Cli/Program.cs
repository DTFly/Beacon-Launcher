using Beacon.Core.Utilities;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Beacon.Core.Auth;
using Beacon.Core.Build;
using Beacon.Core.Configuration;
using Beacon.Core.Files;
using Beacon.Core.GameFolders;
using Beacon.Core.Install;
using Beacon.Core.Java;
using Beacon.Core.Launching;
using Beacon.Core.Versions;
using Serilog;
using Serilog.Events;

namespace Beacon.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOutputOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private static int Main(string[] args)
    {
        TrySetUtf8Console();

        if (args.Length == 0 || IsHelp(args[0]))
        {
            PrintHelp();
            return 0;
        }

        if (IsVersion(args[0]))
        {
            Console.WriteLine($"{BuildInfo.DisplayName} {BuildInfo.Version}");
            return 0;
        }

        if (!TryParseOptions(args, out var options))
            return 1;

        if (options.Help)
        {
            PrintHelp();
            return 0;
        }

        var paths = new BlPaths();
        try
        {
            paths.EnsureCreated();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"无法创建配置目录 {paths.Root}：{ex.Message}");
            return 1;
        }

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console(standardErrorFromLevel: LogEventLevel.Verbose)
            .WriteTo.File(
                Path.Combine(paths.LogsDirectory, "launcher-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();

        try
        {
            Log.Information("执行命令: {Command}", string.Join(' ', args));
            return Run(options, paths);
        }
        catch (GameFolderException ex)
        {
            Log.Error(ex, "游戏文件夹错误");
            Console.Error.WriteLine($"游戏文件夹错误：{ex.Message}");
            return 1;
        }
        catch (ConfigException ex)
        {
            Log.Error(ex, "配置错误");
            Console.Error.WriteLine($"配置错误：{ex.Message}");
            return 1;
        }
        catch (SettingsException ex)
        {
            Log.Error(ex, "设置错误");
            Console.Error.WriteLine($"设置错误：{ex.Message}");
            return 1;
        }
        catch (AccountException ex)
        {
            Log.Error(ex, "账号错误");
            Console.Error.WriteLine($"账号错误：{ex.Message}");
            return 1;
        }
        catch (JavaSelectionException ex)
        {
            Log.Error(ex, "Java 选择失败");
            Console.Error.WriteLine($"Java 错误：{ex.Message}");
            return 1;
        }
        catch (LaunchPlanException ex)
        {
            Log.Error(ex, "启动计划生成失败");
            Console.Error.WriteLine($"启动计划错误：{ex.Message}");
            return 1;
        }
        catch (RepairException ex)
        {
            Log.Error(ex, "修复计划生成失败");
            Console.Error.WriteLine($"修复错误：{ex.Message}");
            return 1;
        }
        catch (InstallException ex)
        {
            Log.Error(ex, "安装失败");
            Console.Error.WriteLine($"安装错误：{ex.Message}");
            return 1;
        }
        catch (DownloadFailedException ex)
        {
            Log.Error(ex, "下载失败");
            Console.Error.WriteLine($"下载失败：{ex.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "未处理的异常");
            Console.Error.WriteLine($"发生错误：{ex.Message}");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static int Run(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count == 0)
        {
            PrintHelp();
            return 1;
        }

        var command = options.Positionals[0].ToLowerInvariant();
        return command switch
        {
            "info" => RunInfo(options, paths),
            "config" => RunConfig(options, paths),
            "folders" => RunFolders(options, paths),
            "scan" => RunScan(options, paths),
            "settings" => RunSettings(options, paths),
            "java" => RunJava(options, paths),
            "login" => RunLogin(options, paths),
            "accounts" => RunAccounts(options, paths),
            "plan" => RunPlan(options, paths),
            "launch" => RunLaunch(options, paths),
            "repair" => RunRepair(options, paths),
            "versions" => RunVersions(options, paths),
            "loader-versions" => RunLoaderVersions(options, paths),
            "install" => RunInstall(options, paths),
            "modify" => RunModify(options, paths),
            "instances" => RunInstances(options, paths),
            _ => UnknownCommand(command),
        };
    }

    private static int RunInfo(CliOptions options, BlPaths paths)
    {
        var folderService = CreateFolderService(options, paths);
        var folders = folderService.GetFolders();
        var selected = folderService.GetSelectedFolder();

        Console.WriteLine($"{BuildInfo.DisplayName} {BuildInfo.Version}");
        Console.WriteLine($"UA: {BuildInfo.UserAgent}");
        Console.WriteLine($"配置目录: {paths.Root}");
        Console.WriteLine($"配置文件: {paths.ConfigFile}");
        Console.WriteLine($"日志目录: {paths.LogsDirectory}");
        Console.WriteLine($"游戏文件夹: {folders.Count}（选中: {selected?.Name ?? "无"}）");
        foreach (var folder in folders)
        {
            var marker = selected?.Id == folder.Id ? "*" : " ";
            var state = folder.Exists ? "存在" : "不可用";
            Console.WriteLine($"  {marker} [{folder.Id}] {folder.Name}（{state}）");
            Console.WriteLine($"      {folder.Path}");
        }

        return 0;
    }

    private static int RunConfig(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 2)
        {
            Console.Error.WriteLine("用法: beacon config <path|init|show>");
            return 1;
        }

        var subCommand = options.Positionals[1].ToLowerInvariant();
        var configService = new ConfigService(paths);

        switch (subCommand)
        {
            case "path":
                Console.WriteLine(paths.ConfigFile);
                return 0;

            case "init":
            {
                var config = configService.LoadOrCreate();
                Console.WriteLine($"已初始化: {paths.ConfigFile} (schema {config.SchemaVersion})");
                return 0;
            }

            case "show":
            {
                var config = configService.LoadOrCreate();
                Console.WriteLine(configService.Serialize(config));
                return 0;
            }

            default:
                Console.Error.WriteLine($"未知 config 子命令: {subCommand}");
                return 1;
        }
    }

    private static int RunFolders(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 2)
        {
            Console.Error.WriteLine("用法: beacon folders <list|add|remove|select> ...");
            return 1;
        }

        var subCommand = options.Positionals[1].ToLowerInvariant();
        var service = CreateFolderService(options, paths);

        switch (subCommand)
        {
            case "list":
            {
                var folders = service.GetFolders();
                var selected = service.GetSelectedFolder();

                if (options.Json)
                {
                    var payload = new
                    {
                        selectedFolderId = selected?.Id,
                        folders = folders.Select(f => new
                        {
                            f.Id,
                            f.Name,
                            f.Path,
                            kind = f.Kind.ToString(),
                            f.Exists,
                            f.Error,
                        }),
                    };
                    Console.WriteLine(JsonSerializer.Serialize(payload, JsonOutputOptions));
                    return 0;
                }

                Console.WriteLine($"游戏文件夹（选中: {selected?.Name ?? "无"}）:");
                foreach (var folder in folders)
                {
                    var marker = selected?.Id == folder.Id ? "*" : " ";
                    var state = folder.Exists ? "存在" : "不可用";
                    Console.WriteLine($"{marker} [{folder.Id}] {folder.Name}（{state}）");
                    Console.WriteLine($"    {folder.Path}");
                    if (!string.IsNullOrWhiteSpace(folder.Error))
                        Console.WriteLine($"    错误: {folder.Error}");
                }

                return 0;
            }

            case "add":
            {
                if (options.Positionals.Count < 3)
                {
                    Console.Error.WriteLine("用法: beacon folders add <path> [--name <name>]");
                    return 1;
                }

                var folder = service.AddCustom(options.Positionals[2], options.Name);
                Console.WriteLine($"已添加: [{folder.Id}] {folder.Name}");
                Console.WriteLine($"路径: {folder.Path}");
                return 0;
            }

            case "remove":
            {
                if (options.Positionals.Count < 3)
                {
                    Console.Error.WriteLine("用法: beacon folders remove <id|path>");
                    return 1;
                }

                if (!service.RemoveCustom(options.Positionals[2]))
                {
                    Console.Error.WriteLine($"找不到自定义文件夹: {options.Positionals[2]}");
                    return 1;
                }

                Console.WriteLine($"已移除: {options.Positionals[2]}");
                return 0;
            }

            case "select":
            {
                if (options.Positionals.Count < 3)
                {
                    Console.Error.WriteLine("用法: beacon folders select <id|path>");
                    return 1;
                }

                var folder = service.Select(options.Positionals[2]);
                Console.WriteLine($"已选中: [{folder.Id}] {folder.Name}");
                Console.WriteLine($"路径: {folder.Path}");
                return 0;
            }

            default:
                Console.Error.WriteLine($"未知 folders 子命令: {subCommand}");
                return 1;
        }
    }

    private static int RunScan(CliOptions options, BlPaths paths)
    {
        var service = CreateFolderService(options, paths);
        var folder = options.Positionals.Count >= 2
            ? service.FindFolder(options.Positionals[1])
            : service.GetSelectedFolder();

        if (folder is null)
        {
            Console.Error.WriteLine(options.Positionals.Count >= 2
                ? $"找不到游戏文件夹: {options.Positionals[1]}"
                : "没有可用的游戏文件夹。请先添加或选择一个文件夹。");
            return 1;
        }

        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        var result = scanner.Scan(folder);

        if (options.Json)
        {
            var payload = new
            {
                folder = new
                {
                    folder.Id,
                    folder.Name,
                    folder.Path,
                    folder.Exists,
                    kind = folder.Kind.ToString(),
                },
                versions = result.Versions,
                errors = result.Errors,
            };
            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOutputOptions));
            return 0;
        }

        Console.WriteLine($"文件夹: {folder.Name} [{folder.Id}]");
        Console.WriteLine($"路径: {folder.Path}");
        Console.WriteLine($"版本: {result.Versions.Count}");

        foreach (var version in result.Versions)
        {
            var loader = version.Loader == LoaderKind.Vanilla
                ? "原版"
                : version.Loader.ToString();
            if (!string.IsNullOrWhiteSpace(version.LoaderVersion))
                loader += " " + version.LoaderVersion;

            var idSuffix = string.Equals(version.VersionId, version.FolderName, StringComparison.Ordinal)
                ? string.Empty
                : $" (id: {version.VersionId})";

            Console.WriteLine($"- {version.FolderName}{idSuffix}");
            Console.WriteLine(
                $"    基础版本: {version.BaseVersion ?? "未知"} | 加载器: {loader} | Java: {version.JavaMajor?.ToString() ?? "未知"} | 隔离: {(version.Isolated ? "是" : "否")}");
            Console.WriteLine($"    gameDir: {version.GameDirectory}");
            Console.WriteLine(
                $"    客户端Jar: {(version.ClientJarExists ? "有" : "缺")} | 资源索引: {(version.AssetIndexExists ? "有" : "缺")} | 缺失库: {version.MissingLibraries}/{version.ApplicableLibraries}");
        }

        if (result.Errors.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("错误:");
            foreach (var error in result.Errors)
                Console.WriteLine($"- {error.Path}: {error.Message}");
        }

        return 0;
    }

    private static int RunSettings(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3 ||
            !options.Positionals[1].Equals("global", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("用法: beacon settings global <show|set> ...");
            return 1;
        }

        var action = options.Positionals[2].ToLowerInvariant();
        var configService = new ConfigService(paths);
        var settingsService = new GlobalSettingsService(configService);

        switch (action)
        {
            case "show":
            {
                var settings = settingsService.Get();
                GlobalSettingsService.Normalize(settings);

                if (options.Json)
                {
                    Console.WriteLine(JsonSerializer.Serialize(settings, JsonOutputOptions));
                    return 0;
                }

                Console.WriteLine("全局设置:");
                Console.WriteLine($"  内存: {settings.MinMemoryMb} - {settings.MaxMemoryMb} MB");
                Console.WriteLine($"  Java 模式: {settings.JavaMode}");
                Console.WriteLine($"  Java 路径: {settings.JavaPath ?? "（自动）"}");
                Console.WriteLine($"  JVM 参数: {(settings.JvmArgs.Count == 0 ? "（无）" : string.Join(" ", settings.JvmArgs))}");
                Console.WriteLine($"  默认隔离策略: {settings.IsolationMode}");
                Console.WriteLine($"  窗口: {settings.WindowWidth} × {settings.WindowHeight}");
                Console.WriteLine($"  全屏: {(settings.FullScreen ? "是" : "否")}");
                Console.WriteLine($"  下载镜像: {settings.Mirror}");
                return 0;
            }

            case "set":
            {
                if (!options.HasSettingsChanges)
                {
                    Console.Error.WriteLine(
                        "没有要修改的设置。可用选项: --min-memory --max-memory --java --java-path --jvm-arg --jvm-args --clear-jvm-args --isolation --mirror --window --fullscreen --no-fullscreen");
                    return 1;
                }

                var config = configService.LoadOrCreate();
                var settings = config.Global;

                if (options.MinMemoryMb is not null)
                    settings.MinMemoryMb = options.MinMemoryMb.Value;

                if (options.MaxMemoryMb is not null)
                    settings.MaxMemoryMb = options.MaxMemoryMb.Value;

                if (!string.IsNullOrWhiteSpace(options.JavaMode))
                {
                    var mode = options.JavaMode.Trim().ToLowerInvariant();
                    if (mode is not ("auto" or "manual"))
                    {
                        Console.Error.WriteLine("--java 只能是 auto 或 manual。");
                        return 1;
                    }

                    settings.JavaMode = mode;
                }

                if (!string.IsNullOrWhiteSpace(options.JavaPath))
                {
                    settings.JavaPath = options.JavaPath;
                    if (string.IsNullOrWhiteSpace(options.JavaMode))
                        settings.JavaMode = "manual";
                }

                if (options.ClearJvmArgs || options.JvmArgs.Count > 0)
                    settings.JvmArgs = options.JvmArgs.ToList();

                if (!string.IsNullOrWhiteSpace(options.IsolationMode))
                {
                    var isolation = options.IsolationMode.Trim().ToLowerInvariant();
                    if (isolation is not ("always" or "modded" or "never" or
                        "auto" or "on" or "off"))
                    {
                        Console.Error.WriteLine("--isolation 只能是 always、modded 或 never。");
                        return 1;
                    }

                    settings.IsolationMode = GlobalSettingsService.NormalizeIsolationMode(isolation);
                }

                if (!string.IsNullOrWhiteSpace(options.Mirror))
                {
                    var mirror = options.Mirror.Trim().ToLowerInvariant();
                    if (mirror is not ("auto" or "official" or "bmclapi"))
                    {
                        Console.Error.WriteLine("--mirror 只能是 auto、official 或 bmclapi。");
                        return 1;
                    }

                    settings.Mirror = mirror;
                }

                if (options.WindowWidth is not null)
                    settings.WindowWidth = options.WindowWidth.Value;

                if (options.WindowHeight is not null)
                    settings.WindowHeight = options.WindowHeight.Value;

                if (options.FullScreen is not null)
                    settings.FullScreen = options.FullScreen.Value;

                settingsService.Save(settings);
                Console.WriteLine($"已保存到: {paths.ConfigFile}");
                Console.WriteLine($"  内存: {settings.MinMemoryMb} - {settings.MaxMemoryMb} MB");
                Console.WriteLine($"  Java: {settings.JavaMode} {settings.JavaPath}");
                Console.WriteLine($"  默认隔离策略: {settings.IsolationMode} | 镜像: {settings.Mirror}");
                Console.WriteLine($"  窗口: {settings.WindowWidth} × {settings.WindowHeight} | 全屏: {(settings.FullScreen ? "是" : "否")}");
                return 0;
            }

            default:
                Console.Error.WriteLine($"未知 settings 操作: {action}");
                return 1;
        }
    }

    private static int RunJava(CliOptions options, BlPaths paths)
    {
        var scan = new JavaScanner(paths.RuntimeDirectory).Scan();
        var required = options.RequireJavaMajor;

        if (required is < 1)
        {
            Console.Error.WriteLine("--require 需要一个正整数 Java 主版本。");
            return 1;
        }

        if (options.Json)
        {
            var payload = new
            {
                javas = scan.Javas.Select(java => new
                {
                    java.Path,
                    java.MajorVersion,
                    java.Is64Bit,
                    java.Source,
                    java.VersionString,
                    compatibility = required is null
                        ? null
                        : JavaSelector.CheckCompatibility(java, required.Value, null),
                }),
                scan.Warnings,
            };
            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOutputOptions));
            return 0;
        }

        Console.WriteLine($"检测到 {scan.Javas.Count} 个 Java:");
        foreach (var java in scan.Javas)
        {
            Console.WriteLine($"- {java.DisplayName}");
            Console.WriteLine($"    版本: {java.VersionString}");
            Console.WriteLine($"    路径: {java.Path}");
            if (required is not null)
            {
                var compatibility = JavaSelector.CheckCompatibility(java, required.Value, null);
                Console.WriteLine($"    兼容性: {(compatibility.IsUsable ? "可用" : "不可用")} - {compatibility.Message}");
            }
        }

        foreach (var warning in scan.Warnings)
            Console.WriteLine($"警告: {warning}");

        return 0;
    }

    private static int RunLogin(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 2)
        {
            Console.Error.WriteLine("用法: beacon login offline <name>");
            Console.Error.WriteLine("      beacon login microsoft");
            return 1;
        }

        var mode = options.Positionals[1].ToLowerInvariant();
        if (mode == "microsoft")
            return RunMicrosoftLogin(paths);

        if (mode != "offline" || options.Positionals.Count < 3)
        {
            Console.Error.WriteLine("用法: beacon login offline <name>");
            Console.Error.WriteLine("      beacon login microsoft");
            return 1;
        }

        var service = new AccountService(paths);
        var account = service.LoginOffline(options.Positionals[2]);
        Console.WriteLine($"离线登录成功: {account.Name}");
        Console.WriteLine($"UUID: {account.Uuid}");
        Console.WriteLine($"账号 ID: {account.Id:N}");
        Console.WriteLine($"账号文件: {paths.AccountsFile}");
        return 0;
    }

    private static int RunMicrosoftLogin(BlPaths paths)
    {
        var accounts = new AccountService(paths);
        var microsoft = CreateMicrosoftAccountService(paths, accounts);

        if (!microsoft.IsConfigured)
        {
            Console.Error.WriteLine("微软登录不可用。");
            return 1;
        }

        Console.WriteLine("正在申请微软设备码...");
        var code = microsoft.StartDeviceCodeAsync(CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        Console.WriteLine();
        Console.WriteLine("请在浏览器中打开下面的网址，并输入代码：");
        Console.WriteLine($"  网址: {code.VerificationUri}");
        Console.WriteLine($"  代码: {code.UserCode}");
        Console.WriteLine();
        Console.WriteLine("等待授权...（Ctrl+C 取消）");

        var progress = new Progress<string>(message => Console.WriteLine(message));
        var account = microsoft.LoginAsync(code, progress, CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        Console.WriteLine($"微软登录成功: {account.Name}");
        Console.WriteLine($"UUID: {account.Uuid}");
        Console.WriteLine($"账号 ID: {account.Id:N}");
        Console.WriteLine($"账号文件: {paths.AccountsFile}");
        Console.WriteLine($"令牌缓存: {paths.TokensFile}（DPAPI 加密）");
        return 0;
    }

    private static MicrosoftAccountService CreateMicrosoftAccountService(
        BlPaths paths,
        AccountService accounts)
        => new(accounts, new MicrosoftTokenStore(paths), new MicrosoftAuthService());

    private static int RunAccounts(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 2)
        {
            Console.Error.WriteLine("用法: beacon accounts <list|select|remove> ...");
            return 1;
        }

        var action = options.Positionals[1].ToLowerInvariant();
        var service = new AccountService(paths);

        switch (action)
        {
            case "list":
            {
                var accounts = service.GetAccounts();
                var selected = service.GetSelected();

                if (options.Json)
                {
                    var payload = new
                    {
                        selectedAccountId = selected?.Id.ToString("N"),
                        accounts = accounts.Select(account => new
                        {
                            id = account.Id.ToString("N"),
                            account.Type,
                            account.Name,
                            account.Uuid,
                            account.LastUsedUtc,
                        }),
                    };
                    Console.WriteLine(JsonSerializer.Serialize(payload, JsonOutputOptions));
                    return 0;
                }

                if (accounts.Count == 0)
                {
                    Console.WriteLine("没有账号。请运行 beacon login offline <name>。");
                    return 0;
                }

                Console.WriteLine($"账号（选中: {selected?.Name ?? "无"}）:");
                foreach (var account in accounts)
                {
                    var marker = selected?.Id == account.Id ? "*" : " ";
                    var type = AccountService.IsMicrosoft(account) ? "微软" : "离线";
                    Console.WriteLine($"{marker} {account.Name}（{type}）");
                    Console.WriteLine($"    UUID: {account.Uuid}");
                    Console.WriteLine($"    ID: {account.Id:N}");
                }

                return 0;
            }

            case "select":
            {
                if (options.Positionals.Count < 3)
                {
                    Console.Error.WriteLine("用法: beacon accounts select <id|name>");
                    return 1;
                }

                if (!service.Select(options.Positionals[2]))
                {
                    Console.Error.WriteLine($"找不到账号: {options.Positionals[2]}");
                    return 1;
                }

                Console.WriteLine($"已选择账号: {options.Positionals[2]}");
                return 0;
            }

            case "remove":
            {
                if (options.Positionals.Count < 3)
                {
                    Console.Error.WriteLine("用法: beacon accounts remove <id|name>");
                    return 1;
                }

                var target = service.FindAccount(options.Positionals[2]);
                if (!service.Remove(options.Positionals[2]))
                {
                    Console.Error.WriteLine($"找不到账号: {options.Positionals[2]}");
                    return 1;
                }

                if (target is not null)
                    new MicrosoftTokenStore(paths).Remove(target.Id);

                Console.WriteLine($"已移除账号: {options.Positionals[2]}");
                return 0;
            }

            default:
                Console.Error.WriteLine($"未知 accounts 操作: {action}");
                return 1;
        }
    }

    private static int RunPlan(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3)
        {
            Console.Error.WriteLine(
                "用法: beacon plan <folderId|path> <version> [--java <java.exe>] [--account <id|name>] [--json]");
            return 1;
        }

        var configService = new ConfigService(paths);
        var folderService = CreateFolderService(options, paths);
        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        var accounts = new AccountService(paths);
        var builder = new LaunchPlanBuilder(
            paths,
            folderService,
            scanner,
            accounts,
            configService);

        var account = string.IsNullOrWhiteSpace(options.Account)
            ? accounts.GetSelected()
            : accounts.FindAccount(options.Account);
        LaunchSession? session = null;
        if (account is not null && AccountService.IsMicrosoft(account))
        {
            Console.WriteLine($"正在刷新微软登录: {account.Name}");
            session = CreateMicrosoftAccountService(paths, accounts)
                .RefreshSessionAsync(
                    account,
                    new Progress<string>(message => Console.WriteLine(message)))
                .GetAwaiter()
                .GetResult();
        }

        var plan = builder.Build(
            options.Positionals[1],
            options.Positionals[2],
            new LaunchOptions(
                options.PlanJavaPath ?? options.JavaPath,
                options.Account,
                session));

        Console.WriteLine(options.Json
            ? LaunchPlanFormatter.ToJson(plan, JsonOutputOptions)
            : LaunchPlanFormatter.Format(plan));
        return 0;
    }

    private static int RunLaunch(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3)
        {
            Console.Error.WriteLine(
                "用法: beacon launch <folderId|path> <version> --offline <name> " +
                "[--java <java.exe>] [--account <id|name>]");
            Console.Error.WriteLine(
                "微软账号: 先运行 beacon login microsoft，再省略 --offline 启动。");
            return 1;
        }

        if (!string.IsNullOrWhiteSpace(options.OfflineName) &&
            !string.IsNullOrWhiteSpace(options.Account))
        {
            Console.Error.WriteLine("--offline 和 --account 只能二选一。");
            return 1;
        }

        var configService = new ConfigService(paths);
        var folderService = CreateFolderService(options, paths);
        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        var accounts = new AccountService(paths);
        var builder = new LaunchPlanBuilder(
            paths,
            folderService,
            scanner,
            accounts,
            configService);

        string? accountIdOrName = options.Account;
        if (!string.IsNullOrWhiteSpace(options.OfflineName))
        {
            var account = accounts.LoginOffline(options.OfflineName);
            accountIdOrName = account.Id.ToString("N");
            Console.WriteLine($"离线登录: {account.Name} ({account.Uuid})");
        }
        else if (string.IsNullOrWhiteSpace(accountIdOrName))
        {
            var selected = accounts.GetSelected();
            if (selected is null)
            {
                Console.Error.WriteLine(
                    "没有账号。请使用 --offline <name> 登录，或先运行 beacon login offline <name>。");
                return 1;
            }

            accountIdOrName = selected.Id.ToString("N");
            Console.WriteLine($"使用已选账号: {selected.Name}");
        }

        var accountEntry = accounts.FindAccount(accountIdOrName);
        LaunchSession? session = null;
        if (accountEntry is not null && AccountService.IsMicrosoft(accountEntry))
        {
            Console.WriteLine($"正在刷新微软登录: {accountEntry.Name}");
            session = CreateMicrosoftAccountService(paths, accounts)
                .RefreshSessionAsync(
                    accountEntry,
                    new Progress<string>(message => Console.WriteLine(message)))
                .GetAwaiter()
                .GetResult();
        }

        var plan = builder.Build(
            options.Positionals[1],
            options.Positionals[2],
            new LaunchOptions(
                options.PlanJavaPath ?? options.JavaPath,
                accountIdOrName,
                session));

        if (!string.IsNullOrWhiteSpace(plan.JavaWarning))
            Console.WriteLine($"Java 警告: {plan.JavaWarning}");

        if (plan.MissingFiles.Count > 0)
        {
            Console.Error.WriteLine($"启动前检查失败：缺少 {plan.MissingFiles.Count} 个文件。");
            foreach (var file in plan.MissingFiles.Take(12))
                Console.Error.WriteLine($"  [{file.Kind}] {file.Path}");
            if (plan.MissingFiles.Count > 12)
                Console.Error.WriteLine($"  ... 还有 {plan.MissingFiles.Count - 12} 个");
            Console.Error.WriteLine("请先运行 beacon repair 补齐文件后再启动。");
            return 1;
        }

        var launcher = new GameLauncher(paths);
        var logPath = launcher.CreateLogPath(plan);

        Console.WriteLine($"版本: {plan.VersionName}（{plan.Loader}）");
        Console.WriteLine($"Java: {plan.Java.Path}");
        Console.WriteLine($"工作目录: {plan.GameDirectory}");
        Console.WriteLine($"日志: {logPath}");
        Console.WriteLine("正在启动游戏；关闭游戏后会输出退出码。按 Ctrl+C 可终止。");
        Console.WriteLine();

        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            var result = launcher
                .LaunchAsync(plan, logPath, Console.WriteLine, cts.Token)
                .GetAwaiter()
                .GetResult();

            Console.WriteLine();
            Console.WriteLine(
                $"游戏已退出，退出码 {result.ExitCode}，用时 {result.Duration:hh\\:mm\\:ss}。");
            Console.WriteLine($"日志: {result.LogPath}");

            if (result.CrashReportPath is not null)
            {
                Console.Error.WriteLine($"检测到崩溃报告: {result.CrashReportPath}");
                return 1;
            }

            if (result.ExitCode != 0)
            {
                Console.Error.WriteLine(
                    $"游戏异常退出（退出码 {result.ExitCode}）。最后 200 行输出已写入日志。");
                return 1;
            }

            Console.WriteLine("游戏正常退出。");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("启动已取消，游戏进程已终止。");
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static int RunRepair(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3)
        {
            Console.Error.WriteLine(
                "用法: beacon repair <folderId|path> <version> " +
                "[--mirror auto|official|bmclapi] [--concurrency 1-64] [--json]");
            return 1;
        }

        var concurrency = options.Concurrency ?? 16;
        if (concurrency is < 1 or > 64)
        {
            Console.Error.WriteLine("--concurrency 必须在 1 到 64 之间。");
            return 1;
        }

        var configService = new ConfigService(paths);
        var folderService = CreateFolderService(options, paths);
        var scanner = new VersionScanner(new IsolationStore(paths.IsolationFile));
        var planner = new RepairPlanner(folderService, scanner, configService);
        var plan = planner.CreatePlan(options.Positionals[1], options.Positionals[2]);
        var mirror = string.IsNullOrWhiteSpace(options.Mirror)
            ? plan.DefaultMirror
            : MirrorResolver.Parse(options.Mirror);

        if (!options.Json)
        {
            Console.WriteLine($"版本: {plan.VersionName} · 文件夹: {plan.FolderName}");
            Console.WriteLine($"镜像: {MirrorResolver.Describe(mirror)}");
            Console.WriteLine($"并发: {concurrency}");
            if (plan.AssetIndex is not null)
            {
                var state = plan.AssetIndexItem is null ? "已有效" : "需要修复";
                Console.WriteLine($"资源索引: {plan.AssetIndex.Id}（{state}）");
            }

            Console.WriteLine("正在校验文件；有效文件不会重复下载。按 Ctrl+C 可取消。");
            Console.WriteLine();
        }

        using var httpClient = HttpClients.CreateDownloadClient();
        var downloader = new Downloader(httpClient, concurrency);
        var service = new RepairService(planner, downloader);

        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += handler;

        var consoleGate = new object();
        var lastPhase = string.Empty;
        IProgress<RepairProgress>? progress = null;
        if (!options.Json && !Console.IsOutputRedirected)
        {
            progress = new Progress<RepairProgress>(value =>
            {
                lock (consoleGate)
                {
                    if (!string.Equals(lastPhase, value.Phase, StringComparison.Ordinal))
                    {
                        if (lastPhase.Length > 0)
                            Console.WriteLine();
                        lastPhase = value.Phase;
                    }

                    Console.Write("\r" + FormatProgress(value));
                    if (value.Total > 0 && value.Completed >= value.Total)
                        Console.WriteLine();
                }
            });
        }

        try
        {
            var result = service
                .RepairAsync(plan, mirror, progress, cts.Token)
                .GetAwaiter()
                .GetResult();

            if (options.Json)
                Console.WriteLine(JsonSerializer.Serialize(result, JsonOutputOptions));
            else
                PrintRepairResult(result);

            return result.Succeeded ? 0 : 1;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("修复已取消；未完成的临时文件已清理。");
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static int RunVersions(CliOptions options, BlPaths paths)
    {
        var mirror = ResolveMirror(options, paths);
        using var http = HttpClients.CreateDownloadClient();
        var service = new GameInstallService(
            paths,
            http,
            new Downloader(http, options.Concurrency ?? 16),
            CreateFolderService(options, paths),
            new ConfigService(paths));

        var versions = service
            .GetMinecraftVersionsAsync(options.IncludeSnapshots, mirror, CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        if (options.Json)
        {
            Console.WriteLine(JsonSerializer.Serialize(versions, JsonOutputOptions));
            return 0;
        }

        Console.WriteLine($"Minecraft 版本：{versions.Count}");
        foreach (var version in versions)
        {
            var date = version.ReleaseTime == default
                ? string.Empty
                : version.ReleaseTime.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Console.WriteLine($"- {version.Id}（{version.Type}，{date}）");
        }

        return 0;
    }

    private static int RunLoaderVersions(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3)
        {
            Console.Error.WriteLine("用法: beacon loader-versions <fabric|forge|neoforge> <minecraftVersion> [--json]");
            return 1;
        }

        var loader = ParseLoader(options.Positionals[1]);
        if (loader is null || loader == LoaderKind.Vanilla)
        {
            Console.Error.WriteLine("加载器只能是 fabric、forge 或 neoforge。");
            return 1;
        }

        var mirror = ResolveMirror(options, paths);
        using var http = HttpClients.CreateDownloadClient();
        var service = new GameInstallService(
            paths,
            http,
            new Downloader(http, options.Concurrency ?? 16),
            CreateFolderService(options, paths),
            new ConfigService(paths));

        var versions = service
            .GetLoaderVersionsAsync(
                loader.Value,
                options.Positionals[2],
                mirror,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        if (options.Json)
        {
            Console.WriteLine(JsonSerializer.Serialize(versions, JsonOutputOptions));
            return 0;
        }

        Console.WriteLine($"{loader} 版本（Minecraft {options.Positionals[2]}）：{versions.Count}");
        foreach (var version in versions.Take(40))
        {
            var label = string.IsNullOrWhiteSpace(version.Label) ? string.Empty : $"（{version.Label}）";
            Console.WriteLine($"- {version.Version}{label}");
        }

        if (versions.Count > 40)
            Console.WriteLine($"... 还有 {versions.Count - 40} 个");

        return 0;
    }

    private static int RunInstall(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3)
        {
            Console.Error.WriteLine(
                "用法: beacon install <folderId|path> <minecraftVersion> " +
                "[--loader vanilla|fabric|forge|neoforge] [--loader-version <version>] " +
                "[--name <instance>] [--java-path <java.exe>] [--mirror auto|official|bmclapi] " +
                "[--concurrency 1-64] [--json]");
            return 1;
        }

        var folderService = CreateFolderService(options, paths);
        var folder = folderService.FindFolder(options.Positionals[1]);
        if (folder is null)
        {
            Console.Error.WriteLine($"找不到游戏文件夹：{options.Positionals[1]}");
            return 1;
        }

        if (!folder.Exists)
        {
            Console.Error.WriteLine($"游戏文件夹不可用：{folder.Path}");
            return 1;
        }

        var loader = ParseLoader(options.Loader ?? "vanilla");
        if (loader is null)
        {
            Console.Error.WriteLine("加载器只能是 vanilla、fabric、forge 或 neoforge。");
            return 1;
        }

        var mirror = ResolveMirror(options, paths);
        var configService = new ConfigService(paths);
        using var http = HttpClients.CreateDownloadClient();
        var service = new GameInstallService(
            paths,
            http,
            new Downloader(http, options.Concurrency ?? 16),
            folderService,
            configService);

        var request = new GameInstallRequest(
            folder,
            options.Name ?? string.Empty,
            options.Positionals[2],
            loader.Value,
            options.LoaderVersion,
            options.JavaPath ?? options.PlanJavaPath,
            mirror);

        var progress = options.Json ? null : new InstallProgressWriter();
        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            var result = service
                .InstallAsync(request, progress, cts.Token)
                .GetAwaiter()
                .GetResult();

            if (options.Json)
                Console.WriteLine(JsonSerializer.Serialize(result, JsonOutputOptions));
            else
                PrintInstallResult("已创建实例", result);

            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("安装已取消；未完成的临时目录已清理。");
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static int RunModify(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 3 || string.IsNullOrWhiteSpace(options.Loader))
        {
            Console.Error.WriteLine(
                "用法: beacon modify <folderId|path> <instance> " +
                "--loader vanilla|fabric|forge|neoforge [--loader-version <version>] " +
                "[--java-path <java.exe>] [--mirror auto|official|bmclapi] [--json]");
            return 1;
        }

        var folderService = CreateFolderService(options, paths);
        var folder = folderService.FindFolder(options.Positionals[1]);
        if (folder is null || !folder.Exists)
        {
            Console.Error.WriteLine($"游戏文件夹不可用：{options.Positionals[1]}");
            return 1;
        }

        var loader = ParseLoader(options.Loader);
        if (loader is null)
        {
            Console.Error.WriteLine("加载器只能是 vanilla、fabric、forge 或 neoforge。");
            return 1;
        }

        var mirror = ResolveMirror(options, paths);
        using var http = HttpClients.CreateDownloadClient();
        var service = new GameInstallService(
            paths,
            http,
            new Downloader(http, options.Concurrency ?? 16),
            folderService,
            new ConfigService(paths));

        var request = new GameInstallRequest(
            folder,
            options.Positionals[2],
            string.Empty,
            loader.Value,
            options.LoaderVersion,
            options.JavaPath ?? options.PlanJavaPath,
            mirror);

        var progress = options.Json ? null : new InstallProgressWriter();
        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        Console.CancelKeyPress += handler;

        try
        {
            var result = service
                .ModifyAsync(request, progress, cts.Token)
                .GetAwaiter()
                .GetResult();

            if (options.Json)
                Console.WriteLine(JsonSerializer.Serialize(result, JsonOutputOptions));
            else
                PrintInstallResult("已修改实例", result);

            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("修改已取消。");
            return 130;
        }
        finally
        {
            Console.CancelKeyPress -= handler;
        }
    }

    private static int RunInstances(CliOptions options, BlPaths paths)
    {
        if (options.Positionals.Count < 2)
        {
            Console.Error.WriteLine(
                "用法: beacon instances <list|rename|delete|duplicate> ...");
            return 1;
        }

        var action = options.Positionals[1].ToLowerInvariant();
        var folderService = CreateFolderService(options, paths);
        var manager = new InstanceManager(paths, new ConfigService(paths));

        var folder = options.Positionals.Count >= 3
            ? folderService.FindFolder(options.Positionals[2])
            : folderService.GetSelectedFolder();
        if (folder is null)
        {
            Console.Error.WriteLine("找不到游戏文件夹。");
            return 1;
        }

        switch (action)
        {
            case "list":
            {
                var versions = manager.List(folder);
                if (options.Json)
                {
                    Console.WriteLine(JsonSerializer.Serialize(
                        new
                        {
                            folder = new { folder.Id, folder.Name, folder.Path },
                            versions,
                        },
                        JsonOutputOptions));
                    return 0;
                }

                Console.WriteLine($"实例（{folder.Name}，{versions.Count} 个）:");
                foreach (var version in versions)
                {
                    var loader = version.Loader == LoaderKind.Vanilla
                        ? "原版"
                        : version.Loader.ToString();
                    if (!string.IsNullOrWhiteSpace(version.LoaderVersion))
                        loader += " " + version.LoaderVersion;

                    Console.WriteLine($"- {version.FolderName}");
                    Console.WriteLine(
                        $"    {version.BaseVersion ?? "未知"} · {loader} · " +
                        $"隔离 {(version.Isolated ? "是" : "否")} · " +
                        $"JSON {version.VersionJsonPath}");
                }

                return 0;
            }

            case "rename":
            {
                if (options.Positionals.Count < 5)
                {
                    Console.Error.WriteLine(
                        "用法: beacon instances rename <folderId|path> <instance> <newName>");
                    return 1;
                }

                manager.Rename(folder, options.Positionals[3], options.Positionals[4]);
                Console.WriteLine($"已重命名：{options.Positionals[3]} -> {options.Positionals[4]}");
                return 0;
            }

            case "delete":
            {
                if (options.Positionals.Count < 4)
                {
                    Console.Error.WriteLine(
                        "用法: beacon instances delete <folderId|path> <instance> --yes");
                    return 1;
                }

                if (!options.Yes)
                {
                    Console.Error.WriteLine("删除实例需要 --yes 确认。");
                    return 1;
                }

                manager.Delete(folder, options.Positionals[3]);
                Console.WriteLine($"已删除实例：{options.Positionals[3]}");
                return 0;
            }

            case "duplicate":
            {
                if (options.Positionals.Count < 5)
                {
                    Console.Error.WriteLine(
                        "用法: beacon instances duplicate <folderId|path> <instance> <newName>");
                    return 1;
                }

                manager.Duplicate(folder, options.Positionals[3], options.Positionals[4]);
                Console.WriteLine($"已复制实例：{options.Positionals[3]} -> {options.Positionals[4]}");
                return 0;
            }

            default:
                Console.Error.WriteLine($"未知实例操作：{action}");
                return 1;
        }
    }

    private static void PrintInstallResult(string title, GameInstallResult result)
    {
        Console.WriteLine($"{title}：{result.InstanceName}");
        Console.WriteLine($"Minecraft: {result.MinecraftVersion}");
        var loader = result.Loader == LoaderKind.Vanilla
            ? "原版"
            : result.Loader + (string.IsNullOrWhiteSpace(result.LoaderVersion)
                ? string.Empty
                : " " + result.LoaderVersion);
        Console.WriteLine($"加载器: {loader}");
        Console.WriteLine($"目录: {result.VersionDirectory}");
        Console.WriteLine($"JSON: {result.VersionJsonPath}");
        Console.WriteLine($"客户端 Jar: {result.ClientJarPath}");

        foreach (var warning in result.Warnings.Take(10))
            Console.WriteLine($"警告: {warning}");
        if (result.Warnings.Count > 10)
            Console.WriteLine($"... 还有 {result.Warnings.Count - 10} 条警告");
    }

    private static LoaderKind? ParseLoader(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "" or "vanilla" => LoaderKind.Vanilla,
            "fabric" => LoaderKind.Fabric,
            "forge" => LoaderKind.Forge,
            "neoforge" => LoaderKind.NeoForge,
            _ => null,
        };

    private static MirrorMode ResolveMirror(CliOptions options, BlPaths paths)
    {
        if (!string.IsNullOrWhiteSpace(options.Mirror))
            return MirrorResolver.Parse(options.Mirror);

        var config = new ConfigService(paths).LoadOrCreate();
        return MirrorResolver.Parse(config.Global.Mirror);
    }

    private sealed class InstallProgressWriter : IProgress<InstallProgress>
    {
        private string? _phase;

        public void Report(InstallProgress value)
        {
            if (string.Equals(_phase, value.Phase, StringComparison.Ordinal))
                return;

            _phase = value.Phase;
            Console.WriteLine(value.Phase);
        }
    }

    private static string FormatProgress(RepairProgress progress)
    {
        var percent = progress.Total == 0
            ? 100
            : progress.Completed * 100 / progress.Total;
        var speed = ByteFormatter.Format(progress.BytesPerSecond) + "/s";

        var file = progress.CurrentFile ?? string.Empty;
        if (file.Length > 40)
            file = "…" + file[^39..];

        return $"{progress.Phase} {progress.Completed}/{progress.Total} ({percent}%) {speed} {file}";
    }

    private static void PrintRepairResult(RepairResult result)
    {
        Console.WriteLine();
        Console.WriteLine(
            $"检查 {result.Checked} 个文件：下载 {result.Downloaded}，" +
            $"已有效 {result.Skipped}，失败 {result.Failed}。");
        Console.WriteLine(
            $"下载量: {ByteFormatter.Format(result.BytesDownloaded)} · " +
            $"HTTP 请求: {result.HttpRequests} · 用时: {result.Duration:hh\\:mm\\:ss}");

        if (result.Warnings.Count > 0)
        {
            Console.WriteLine("警告:");
            foreach (var warning in result.Warnings.Take(10))
                Console.WriteLine($"  ! {warning}");
            if (result.Warnings.Count > 10)
                Console.WriteLine($"  ... 还有 {result.Warnings.Count - 10} 条警告");
        }

        if (result.Failures.Count > 0)
        {
            Console.Error.WriteLine("失败:");
            foreach (var failure in result.Failures.Take(20))
            {
                Console.Error.WriteLine($"  [{failure.Kind}] {failure.Path}");
                foreach (var line in failure.Message.Split(
                             ['\r', '\n'],
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    Console.Error.WriteLine($"      {line}");
                }
            }

            if (result.Failures.Count > 20)
                Console.Error.WriteLine($"  ... 还有 {result.Failures.Count - 20} 个失败");
            return;
        }

        Console.WriteLine(result.Downloaded > 0 ? "修复完成。" : "所有文件均已有效，无需下载。");
    }

    private static GameFolderService CreateFolderService(CliOptions options, BlPaths paths)
    {
        var configService = new ConfigService(paths);
        return new GameFolderService(paths, configService, options.LauncherDirectory);
    }

    private static bool TryParseOptions(string[] args, out CliOptions options)
    {
        options = new CliOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--launcher-dir":
                    if (++i >= args.Length)
                    {
                        Console.Error.WriteLine("--launcher-dir 需要一个路径。");
                        return false;
                    }

                    options.LauncherDirectory = args[i];
                    break;

                case "--name":
                    if (++i >= args.Length)
                    {
                        Console.Error.WriteLine("--name 需要一个名称。");
                        return false;
                    }

                    options.Name = args[i];
                    break;

                case "--json":
                    options.Json = true;
                    break;

                case "--min-memory":
                    if (!TryReadInt(args, ref i, "--min-memory", out var minMemory))
                        return false;
                    options.MinMemoryMb = minMemory;
                    break;

                case "--max-memory":
                    if (!TryReadInt(args, ref i, "--max-memory", out var maxMemory))
                        return false;
                    options.MaxMemoryMb = maxMemory;
                    break;

                case "--java":
                    options.JavaMode = ReadOptionValue(args, ref i, "--java");
                    if (options.JavaMode is null)
                        return false;
                    options.PlanJavaPath = options.JavaMode;
                    break;

                case "--java-path":
                    options.JavaPath = ReadOptionValue(args, ref i, "--java-path");
                    if (options.JavaPath is null)
                        return false;
                    break;

                case "--jvm-arg":
                {
                    var value = ReadOptionValue(args, ref i, "--jvm-arg");
                    if (value is null)
                        return false;
                    options.JvmArgs.Add(value);
                    break;
                }

                case "--jvm-args":
                {
                    var value = ReadOptionValue(args, ref i, "--jvm-args");
                    if (value is null)
                        return false;
                    options.JvmArgs.AddRange(value.Split(
                        ';',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
                }

                case "--clear-jvm-args":
                    options.ClearJvmArgs = true;
                    break;

                case "--isolation":
                    options.IsolationMode = ReadOptionValue(args, ref i, "--isolation");
                    if (options.IsolationMode is null)
                        return false;
                    break;

                case "--loader":
                    options.Loader = ReadOptionValue(args, ref i, "--loader");
                    if (options.Loader is null)
                        return false;
                    break;

                case "--loader-version":
                    options.LoaderVersion = ReadOptionValue(args, ref i, "--loader-version");
                    if (options.LoaderVersion is null)
                        return false;
                    break;

                case "--snapshots":
                    options.IncludeSnapshots = true;
                    break;

                case "--yes":
                    options.Yes = true;
                    break;

                case "--mirror":
                    options.Mirror = ReadOptionValue(args, ref i, "--mirror");
                    if (options.Mirror is null)
                        return false;
                    break;

                case "--concurrency":
                    if (!TryReadInt(args, ref i, "--concurrency", out var concurrency))
                        return false;
                    options.Concurrency = concurrency;
                    break;

                case "--window":
                {
                    var value = ReadOptionValue(args, ref i, "--window");
                    if (value is null)
                        return false;

                    if (!TryParseWindow(value, out var width, out var height))
                    {
                        Console.Error.WriteLine("--window 格式应为 <宽>x<高>，例如 854x480。");
                        return false;
                    }

                    options.WindowWidth = width;
                    options.WindowHeight = height;
                    break;
                }

                case "--fullscreen":
                    options.FullScreen = true;
                    break;

                case "--no-fullscreen":
                    options.FullScreen = false;
                    break;

                case "--require":
                    if (!TryReadInt(args, ref i, "--require", out var required))
                        return false;
                    options.RequireJavaMajor = required;
                    break;

                case "--account":
                    options.Account = ReadOptionValue(args, ref i, "--account");
                    if (options.Account is null)
                        return false;
                    break;

                case "--offline":
                    options.OfflineName = ReadOptionValue(args, ref i, "--offline");
                    if (options.OfflineName is null)
                        return false;
                    break;

                case "--help":
                case "-h":
                    options.Help = true;
                    break;

                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        Console.Error.WriteLine($"未知选项: {arg}");
                        return false;
                    }

                    options.Positionals.Add(arg);
                    break;
            }
        }

        return true;
    }

    private static string? ReadOptionValue(string[] args, ref int index, string option)
    {
        if (++index >= args.Length)
        {
            Console.Error.WriteLine($"{option} 需要一个值。");
            return null;
        }

        return args[index];
    }

    private static bool TryReadInt(string[] args, ref int index, string option, out int value)
    {
        var raw = ReadOptionValue(args, ref index, option);
        if (raw is null)
        {
            value = 0;
            return false;
        }

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            Console.Error.WriteLine($"{option} 需要一个整数：{raw}");
            return false;
        }

        return true;
    }

    private static bool TryParseWindow(string value, out int width, out int height)
    {
        width = 0;
        height = 0;

        var parts = value.Split(['x', 'X', '×'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 &&
               int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out width) &&
               int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"未知命令: {command}");
        PrintHelp();
        return 1;
    }

    private static bool IsHelp(string arg) =>
        arg is "--help" or "-h" or "help" or "/?";

    private static bool IsVersion(string arg) =>
        arg is "--version" or "-v" or "version";

    private static void TrySetUtf8Console()
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (IOException)
        {
            // Redirected/limited consoles may reject encoding changes.
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine($"{BuildInfo.DisplayName} {BuildInfo.Version}");
        Console.WriteLine("用法:");
        Console.WriteLine("  beacon info [--launcher-dir <dir>]");
        Console.WriteLine("  beacon folders list [--launcher-dir <dir>] [--json]");
        Console.WriteLine("  beacon folders add <path> [--name <name>]");
        Console.WriteLine("  beacon folders remove <id|path>");
        Console.WriteLine("  beacon folders select <id|path>");
        Console.WriteLine("  beacon scan [folderId|path] [--launcher-dir <dir>] [--json]");
        Console.WriteLine("  beacon settings global show [--json]");
        Console.WriteLine("  beacon settings global set [--min-memory <MB>] [--max-memory <MB>]");
        Console.WriteLine("         [--java auto|manual] [--java-path <java.exe>] [--jvm-arg <arg>]...");
        Console.WriteLine("         [--jvm-args <a;b>] [--clear-jvm-args] [--isolation always|modded|never]");
        Console.WriteLine("         [--mirror auto|official|bmclapi] [--window <宽>x<高>] [--fullscreen|--no-fullscreen]");
        Console.WriteLine("  beacon java [--json] [--require <major>]");
        Console.WriteLine("  beacon login offline <name>");
        Console.WriteLine("  beacon login microsoft");
        Console.WriteLine("  beacon accounts list [--json]");
        Console.WriteLine("  beacon accounts select <id|name>");
        Console.WriteLine("  beacon accounts remove <id|name>");
        Console.WriteLine("  beacon plan <folderId|path> <version> [--java <java.exe>] [--account <id|name>] [--json]");
        Console.WriteLine("  beacon launch <folderId|path> <version> --offline <name>");
        Console.WriteLine("         [--java <java.exe>] [--account <id|name>]");
        Console.WriteLine("  beacon repair <folderId|path> <version> [--mirror auto|official|bmclapi]");
        Console.WriteLine("         [--concurrency 1-64] [--json]");
        Console.WriteLine("  beacon versions [--snapshots] [--json]");
        Console.WriteLine("  beacon loader-versions <fabric|forge|neoforge> <minecraftVersion> [--json]");
        Console.WriteLine("  beacon install <folderId|path> <minecraftVersion> [--loader vanilla|fabric|forge|neoforge]");
        Console.WriteLine("         [--loader-version <version>] [--name <instance>] [--java-path <java.exe>]");
        Console.WriteLine("         [--mirror auto|official|bmclapi] [--concurrency 1-64] [--json]");
        Console.WriteLine("  beacon modify <folderId|path> <instance> --loader vanilla|fabric|forge|neoforge");
        Console.WriteLine("         [--loader-version <version>] [--java-path <java.exe>] [--json]");
        Console.WriteLine("  beacon instances list [folderId|path] [--json]");
        Console.WriteLine("  beacon instances rename <folderId|path> <instance> <newName>");
        Console.WriteLine("  beacon instances delete <folderId|path> <instance> --yes");
        Console.WriteLine("  beacon instances duplicate <folderId|path> <instance> <newName>");
        Console.WriteLine("  beacon config path");
        Console.WriteLine("  beacon config init");
        Console.WriteLine("  beacon config show");
        Console.WriteLine("  beacon --version");
        Console.WriteLine("  beacon --help");
    }

    private sealed class CliOptions
    {
        public string? LauncherDirectory { get; set; }
        public string? Name { get; set; }
        public bool Json { get; set; }
        public bool Help { get; set; }
        public int? MinMemoryMb { get; set; }
        public int? MaxMemoryMb { get; set; }
        public string? JavaMode { get; set; }
        public string? JavaPath { get; set; }
        public string? PlanJavaPath { get; set; }
        public List<string> JvmArgs { get; } = [];
        public bool ClearJvmArgs { get; set; }
        public string? IsolationMode { get; set; }
        public string? Loader { get; set; }
        public string? LoaderVersion { get; set; }
        public bool IncludeSnapshots { get; set; }
        public bool Yes { get; set; }
        public string? Mirror { get; set; }
        public int? Concurrency { get; set; }
        public int? WindowWidth { get; set; }
        public int? WindowHeight { get; set; }
        public bool? FullScreen { get; set; }
        public int? RequireJavaMajor { get; set; }
        public string? Account { get; set; }
        public string? OfflineName { get; set; }
        public List<string> Positionals { get; } = [];

        public bool HasSettingsChanges =>
            MinMemoryMb is not null ||
            MaxMemoryMb is not null ||
            !string.IsNullOrWhiteSpace(JavaMode) ||
            !string.IsNullOrWhiteSpace(JavaPath) ||
            JvmArgs.Count > 0 ||
            ClearJvmArgs ||
            !string.IsNullOrWhiteSpace(IsolationMode) ||
            !string.IsNullOrWhiteSpace(Mirror) ||
            WindowWidth is not null ||
            WindowHeight is not null ||
            FullScreen is not null;
    }
}
