using Beacon.Core.Utilities;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Beacon.Core.Build;
using Beacon.Core.Configuration;
using Beacon.Core.Files;

namespace Beacon.Core.Launching;

public sealed record GameLaunchResult(
    int ExitCode,
    bool Succeeded,
    string LogPath,
    string? CrashReportPath,
    TimeSpan Duration,
    int ExtractedNativeFiles,
    IReadOnlyList<string> RecentOutput);

public sealed class GameLauncher
{
    private const int MaxRecentLines = 200;

    private readonly BlPaths _paths;

    public GameLauncher(BlPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public string CreateLogPath(LaunchPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _paths.EnsureCreated();

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
        return Path.Combine(
            _paths.LogsDirectory,
            $"game-{PathUtility.SanitizeFileName(plan.VersionName, "game", maxLength: 60)}-{stamp}.log");
    }

    public async Task<GameLaunchResult> LaunchAsync(
        LaunchPlan plan,
        string logPath,
        Action<string>? output = null,
        CancellationToken cancellationToken = default,
        Action? onStarted = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(logPath);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureLaunchable(plan);
        _paths.EnsureCreated();

        var logDirectory = Path.GetDirectoryName(Path.GetFullPath(logPath));
        if (!string.IsNullOrWhiteSpace(logDirectory))
            Directory.CreateDirectory(logDirectory);

        Directory.CreateDirectory(plan.GameDirectory);

        var extractedNatives = NativesExtractor.Extract(
            plan.NativeJars,
            plan.NativesDirectory,
            plan.ModernNatives);
        var startedAtUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();

        await using var log = new StreamWriter(logPath, append: false, TextEncodings.Utf8NoBom)
        {
            AutoFlush = true,
        };

        await log.WriteLineAsync(
            $"{BuildInfo.DisplayName} {BuildInfo.Version} · {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        await log.WriteLineAsync($"版本: {plan.VersionName} · 文件夹: {plan.FolderName}");
        await log.WriteLineAsync($"Java: {plan.Java.Path} (major {plan.Java.MajorVersion})");
        await log.WriteLineAsync($"工作目录: {plan.GameDirectory}");
        await log.WriteLineAsync($"本地库文件: 解压 {extractedNatives} 个到 {plan.NativesDirectory}");

        LegacyAssetMappingResult? mappedLegacyAssets = null;
        try
        {
            mappedLegacyAssets = MaterializeLegacyAssets(plan);
        }
        catch (GameLaunchException ex)
        {
            await log.WriteLineAsync($"旧版资源映射失败: {ex.Message}");
            throw;
        }

        if (mappedLegacyAssets is not null)
        {
            await log.WriteLineAsync(
                $"旧版资源映射: 复制 {mappedLegacyAssets.Copied} 个，" +
                $"已存在 {mappedLegacyAssets.Existing} 个。");
            foreach (var warning in mappedLegacyAssets.Warnings)
                await log.WriteLineAsync($"旧版资源警告: {warning}");
        }

        await log.WriteLineAsync("命令:");
        await log.WriteLineAsync(LogRedaction.Redact(plan.CommandPreview, plan.Session.AccessToken));
        await log.WriteLineAsync("---- 游戏输出 ----");

        var startInfo = new ProcessStartInfo
        {
            FileName = plan.Java.Path,
            WorkingDirectory = plan.GameDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in plan.JvmArguments)
            startInfo.ArgumentList.Add(argument);
        startInfo.ArgumentList.Add(plan.MainClass);
        foreach (var argument in plan.GameArguments)
            startInfo.ArgumentList.Add(argument);

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new GameLaunchException($"无法启动 Java 进程：{plan.Java.Path}");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new GameLaunchException($"无法启动 Java 进程：{plan.Java.Path}", ex);
        }

        try
        {
            onStarted?.Invoke();
        }
        catch
        {
            // A notification sink must never break the launch itself.
        }

        using (process)
        {
            var recent = new Queue<string>(MaxRecentLines);
            var gate = new object();

            void Publish(string line)
            {
                var safeLine = LogRedaction.Redact(line, plan.Session.AccessToken);
                lock (gate)
                {
                    if (recent.Count == MaxRecentLines)
                        recent.Dequeue();
                    recent.Enqueue(safeLine);
                    log.WriteLine(safeLine);
                }

                if (output is null)
                    return;

                try
                {
                    output(safeLine);
                }
                catch
                {
                    // A progress/callback sink must never break the game output pump.
                }
            }

            var stdoutTask = PumpAsync(process.StandardOutput, Publish, cancellationToken);
            var stderrTask = PumpAsync(process.StandardError, Publish, cancellationToken);

            var canceled = false;
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
                TryKill(process);
            }
            finally
            {
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            stopwatch.Stop();

            if (canceled)
                throw new OperationCanceledException("游戏启动已取消。", cancellationToken);

            string[] lastLines;
            lock (gate)
            {
                lastLines = recent.ToArray();
            }

            var crashReport = FindCrashReport(plan, startedAtUtc);
            var exitCode = process.ExitCode;

            await log.WriteLineAsync("---- 结束 ----");
            await log.WriteLineAsync(
                $"退出码: {exitCode} · 用时: {stopwatch.Elapsed:hh\\:mm\\:ss}" +
                (crashReport is null ? string.Empty : $" · 崩溃报告: {crashReport}"));

            return new GameLaunchResult(
                exitCode,
                exitCode == 0 && crashReport is null,
                logPath,
                crashReport,
                stopwatch.Elapsed,
                extractedNatives,
                lastLines);
        }
    }

    private static void EnsureLaunchable(LaunchPlan plan)
    {
        if (string.IsNullOrWhiteSpace(plan.MainClass))
            throw new GameLaunchException($"版本 {plan.VersionName} 没有 mainClass，无法启动。");

        if (plan.MissingFiles.Count > 0)
        {
            const int sampleCount = 12;
            var lines = plan.MissingFiles
                .Take(sampleCount)
                .Select(file => $"  [{file.Kind}] {file.Path}");
            var more = plan.MissingFiles.Count > sampleCount
                ? $"{Environment.NewLine}  ... 还有 {plan.MissingFiles.Count - sampleCount} 个文件"
                : string.Empty;
            throw new GameLaunchException(
                $"启动前检查失败：缺少 {plan.MissingFiles.Count} 个文件。" +
                $"{Environment.NewLine}请先在实例管理中运行修复后再启动。" +
                $"{Environment.NewLine}{string.Join(Environment.NewLine, lines)}{more}");
        }

        if (!File.Exists(plan.Java.Path))
            throw new GameLaunchException($"Java 不存在：{plan.Java.Path}");

        if (!File.Exists(plan.ClientJarPath))
            throw new GameLaunchException($"客户端 Jar 不存在：{plan.ClientJarPath}");

        var missingClasspath = plan.Classpath
            .Where(entry => !entry.Exists)
            .Select(entry => entry.Path)
            .ToList();
        if (missingClasspath.Count > 0)
        {
            throw new GameLaunchException(
                $"类路径中有 {missingClasspath.Count} 个文件不存在：" +
                $"{Environment.NewLine}{string.Join(Environment.NewLine, missingClasspath.Take(12))}");
        }

        var missingNatives = plan.NativeJars
            .Where(entry => !entry.Exists)
            .Select(entry => entry.Path)
            .ToList();
        if (missingNatives.Count > 0)
        {
            throw new GameLaunchException(
                $"本地库中有 {missingNatives.Count} 个文件不存在：" +
                $"{Environment.NewLine}{string.Join(Environment.NewLine, missingNatives.Take(12))}");
        }
    }

    private static LegacyAssetMappingResult? MaterializeLegacyAssets(LaunchPlan plan)
    {
        var layout = plan.LegacyAssets;
        if (layout is null || !layout.RequiresMapping)
            return null;

        var result = LegacyAssetMapper.Materialize(layout);
        if (result.MissingSources > 0)
        {
            throw new GameLaunchException(
                $"旧版资源不完整：有 {result.MissingSources} 个资源对象缺失。" +
                $"{Environment.NewLine}请先在实例管理中运行修复后再启动。");
        }

        if (result.Failures.Count > 0)
        {
            const int sampleCount = 8;
            var lines = result.Failures
                .Take(sampleCount)
                .Select(failure => $"  {failure.Path}：{failure.Message}");
            var more = result.Failures.Count > sampleCount
                ? $"{Environment.NewLine}  ... 还有 {result.Failures.Count - sampleCount} 个文件"
                : string.Empty;
            throw new GameLaunchException(
                $"旧版资源映射失败（{result.Failures.Count} 个文件）：" +
                $"{Environment.NewLine}{string.Join(Environment.NewLine, lines)}{more}");
        }

        return result;
    }

    private static async Task PumpAsync(
        StreamReader reader,
        Action<string> publish,
        CancellationToken cancellationToken)
    {
        try
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                publish(line);
        }
        catch (OperationCanceledException)
        {
            // The process is being stopped; its remaining output is not needed.
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The stream closes when the process exits.
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // The process may have exited between the check and the kill.
        }
    }

    private static string? FindCrashReport(LaunchPlan plan, DateTime startedAtUtc)
    {
        var directories = new[]
        {
            Path.Combine(plan.GameDirectory, "crash-reports"),
            Path.Combine(plan.VersionDirectory, "crash-reports"),
        };

        var newest = directories
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(directory =>
            {
                try
                {
                    return Directory.EnumerateFiles(directory, "crash-*.txt");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return Array.Empty<string>();
                }
            })
            .Select(path => new FileInfo(path))
            .Where(file => file.Exists && file.LastWriteTimeUtc >= startedAtUtc.AddMinutes(-1))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .FirstOrDefault();

        return newest?.FullName;
    }

}
