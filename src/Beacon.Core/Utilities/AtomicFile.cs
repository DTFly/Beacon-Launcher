using System.Text;

namespace Beacon.Core.Utilities;

/// <summary>
/// 同目录临时文件 + 原子替换。所有配置、账户、缓存文件的写入都经过这里，
/// 避免进程中断时留下半截文件。
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string content, Encoding? encoding = null) =>
        Write(path, temp => File.WriteAllText(temp, content, encoding ?? TextEncodings.Utf8NoBom));

    public static void WriteAllBytes(string path, byte[] bytes) =>
        Write(path, temp => File.WriteAllBytes(temp, bytes));

    public static void Copy(string sourcePath, string destinationPath) =>
        Write(destinationPath, temp => File.Copy(sourcePath, temp, overwrite: true));

    public static async Task WriteAllBytesAsync(
        string path,
        byte[] bytes,
        CancellationToken cancellationToken = default)
    {
        EnsureDirectory(path);
        var temp = CreateTempPath(path);

        try
        {
            await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    public static void Write(string path, Action<string> writeTemp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(writeTemp);

        EnsureDirectory(path);
        var temp = CreateTempPath(path);

        try
        {
            writeTemp(temp);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void EnsureDirectory(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
    }

    private static string CreateTempPath(string path) =>
        path + ".beacon-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
        }
    }
}
