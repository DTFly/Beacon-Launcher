using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Beacon.Core.Updates;

namespace Beacon.App.Services.Updates;

/// <summary>
/// 无界面更新器。由正在运行的启动器以同一个 exe 启动，等待父进程退出后替换文件并重启。
/// 该模式必须在 Avalonia 初始化之前拦截。
/// </summary>
internal static class UpdateApplier
{
    public const string Verb = "--apply-update";

    private const int ParentWaitMilliseconds = 60_000;
    private static readonly TimeSpan UpdateMutexWait = TimeSpan.FromSeconds(30);

    public static bool TryHandle(string[] args, out int exitCode)
    {
        if (args.Length == 0 ||
            !string.Equals(args[0], Verb, StringComparison.Ordinal))
        {
            exitCode = 0;
            return false;
        }

        exitCode = Run(args);
        return true;
    }

    private static int Run(string[] args)
    {
        if (args.Length < 4)
        {
            ShowError("更新失败", "更新器参数不完整。");
            return 2;
        }

        var targetExe = Path.GetFullPath(args[2]);
        var newExe = Path.GetFullPath(args[3]);
        var logPath = args.Length > 4
            ? args[4]
            : Path.Combine(
                Path.GetDirectoryName(targetExe) ?? AppContext.BaseDirectory,
                "update.log");

        try
        {
            Log(logPath, $"更新器启动：{targetExe}");

            if (int.TryParse(args[1], out var parentPid) && parentPid > 0)
                WaitForParent(parentPid);

            using var updateMutex = AcquireUpdateMutex(targetExe);
            try
            {
                UpdateFileSwap.Apply(targetExe, newExe);
                Log(logPath, "文件替换完成，正在启动新版本。");

                var workingDirectory = Path.GetDirectoryName(targetExe) ?? AppContext.BaseDirectory;
                if (!TryStart(targetExe, workingDirectory))
                {
                    if (UpdateFileSwap.TryRestore(targetExe) &&
                        TryStart(targetExe, workingDirectory))
                    {
                        throw new UpdateException("新版本启动失败，已恢复旧版本。");
                    }

                    throw new UpdateException("新版本启动失败，且无法恢复旧版本。");
                }

                Log(logPath, "新版本已启动。");
                return 0;
            }
            finally
            {
                try
                {
                    updateMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // 已释放或未持有，无需处理。
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(logPath, "更新失败：" + ex);
            ShowError(
                "更新失败",
                $"{ex.Message}{Environment.NewLine}{Environment.NewLine}详细信息：{logPath}");
            return 1;
        }
    }

    private static void WaitForParent(int parentPid)
    {
        try
        {
            using var parent = Process.GetProcessById(parentPid);
            if (!parent.WaitForExit(ParentWaitMilliseconds))
                throw new UpdateException("等待启动器退出超时。");
        }
        catch (ArgumentException)
        {
            // 父进程已经退出。
        }
    }

    /// <summary>
    /// 用命名互斥量保证同一个启动器路径同时只有一个更新器。
    /// 互斥量是内核对象，不会在 exe 旁边留下锁文件。
    /// </summary>
    private static Mutex AcquireUpdateMutex(string targetExe)
    {
        var name = CreateUpdateMutexName(targetExe);
        var mutex = new Mutex(initiallyOwned: false, name);

        try
        {
            bool acquired;
            try
            {
                acquired = mutex.WaitOne(UpdateMutexWait);
            }
            catch (AbandonedMutexException)
            {
                // 上一个更新器异常退出；互斥量已归当前线程所有。
                acquired = true;
            }

            if (!acquired)
                throw new UpdateException("另一个更新进程正在运行，请稍后再试。");

            return mutex;
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
    }

    private static string CreateUpdateMutexName(string targetExe)
    {
        var normalized = Path.GetFullPath(targetExe).ToUpperInvariant();
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
        return $@"Local\BeaconLauncher.Update.{hash}";
    }

    private static bool TryStart(string path, string workingDirectory)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
            });
            return true;
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or
            System.ComponentModel.Win32Exception or
            IOException)
        {
            return false;
        }
    }

    private static void Log(string path, string message)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            File.AppendAllText(
                path,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 日志失败不能影响更新流程。
        }
    }

    private static void ShowError(string title, string message)
    {
        try
        {
            MessageBoxW(IntPtr.Zero, message, title, 0x00000010);
        }
        catch
        {
            // 没有桌面会话时只能依赖日志。
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
