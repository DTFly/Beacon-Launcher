namespace Beacon.Core.Updates;

/// <summary>
/// 替换正在运行的启动器文件。Windows 允许重命名正在运行的 exe，
/// 因此先把旧文件改成 .old，再把新文件放到原路径；任何一步失败都恢复旧文件。
/// </summary>
public static class UpdateFileSwap
{
    public const string BackupSuffix = ".old";

    private const int Attempts = 20;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    public static void Apply(string targetExe, string newExe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetExe);
        ArgumentException.ThrowIfNullOrWhiteSpace(newExe);

        targetExe = Path.GetFullPath(targetExe);
        newExe = Path.GetFullPath(newExe);

        if (!File.Exists(targetExe))
            throw new UpdateException("找不到当前启动器文件。");

        if (!File.Exists(newExe))
            throw new UpdateException("已下载的更新包不存在。");

        var backup = targetExe + BackupSuffix;
        DeleteWithRetry(backup);
        MoveWithRetry(targetExe, backup);

        try
        {
            MoveWithRetry(newExe, targetExe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                MoveWithRetry(backup, targetExe);
            }
            catch (Exception restoreError) when (restoreError is IOException or UnauthorizedAccessException)
            {
                throw new UpdateException(
                    "更新替换失败，且无法恢复原启动器。请手动把 .old 文件改回原文件名。",
                    new AggregateException(ex, restoreError));
            }

            throw new UpdateException("更新替换失败，已恢复原启动器。", ex);
        }
    }

    /// <summary>新版本无法启动时，把备份文件恢复为原启动器。</summary>
    public static bool TryRestore(string targetExe)
    {
        if (string.IsNullOrWhiteSpace(targetExe))
            return false;

        targetExe = Path.GetFullPath(targetExe);
        var backup = targetExe + BackupSuffix;
        if (!File.Exists(backup))
            return false;

        try
        {
            if (File.Exists(targetExe))
            {
                var failed = targetExe + ".failed";
                DeleteWithRetry(failed);
                MoveWithRetry(targetExe, failed);
            }

            MoveWithRetry(backup, targetExe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>新版本启动后清理旧文件；更新器进程退出前无法删除自己所在的文件。</summary>
    public static void TryCleanupBackup(string targetExe)
    {
        if (string.IsNullOrWhiteSpace(targetExe))
            return;

        try
        {
            DeleteWithRetry(targetExe + BackupSuffix);
            DeleteWithRetry(targetExe + ".failed");

            // 旧版本更新器使用的锁文件；新版改为命名互斥量，不再产生该文件。
            DeleteWithRetry(targetExe + ".update.lock");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 下次启动还会再试。
        }
    }

    private static void MoveWithRetry(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination);
                return;
            }
            catch (Exception ex) when (
                attempt < Attempts &&
                ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    private static void DeleteWithRetry(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (!File.Exists(path))
                return;

            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception ex) when (
                attempt < Attempts &&
                ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }
}
