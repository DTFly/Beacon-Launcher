using System;
using System.IO;

namespace Beacon.App.Services.Updates;

/// <summary>
/// 自动更新只对正式发布的单文件 exe 生效。
/// 通过 dotnet exec / dotnet run 启动时，进程路径是 dotnet.exe，绝不能把宿主当作目标替换。
/// </summary>
public static class UpdateSupport
{
    public static bool IsPortableExecutable
    {
        get
        {
            if (!OperatingSystem.IsWindows())
                return false;

            var path = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;

            var name = Path.GetFileNameWithoutExtension(path);
            return !name.Equals("dotnet", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static bool TryGetExecutablePath(out string path)
    {
        path = string.Empty;

        if (!IsPortableExecutable || Environment.ProcessPath is not { } processPath)
            return false;

        path = processPath;
        return true;
    }
}
