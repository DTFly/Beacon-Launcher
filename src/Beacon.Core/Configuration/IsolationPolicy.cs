namespace Beacon.Core.Configuration;

/// <summary>
/// 新安装实例的默认版本隔离策略。
/// 只决定安装时是否为新实例开启隔离；已有实例由各自的设置决定。
/// </summary>
public static class IsolationPolicy
{
    public const string Always = "always";
    public const string Modded = "modded";
    public const string Never = "never";

    /// <summary>
    /// 兼容旧配置：on/auto/off 分别迁移到 always/modded/never。
    /// </summary>
    public static string Normalize(string? mode)
    {
        var normalized = mode?.Trim().ToLowerInvariant();
        return normalized switch
        {
            "always" or "on" or "all" or "isolate" => Always,
            "never" or "off" or "none" or "shared" => Never,
            _ => Modded,
        };
    }

    /// <summary>
    /// 判断新安装的实例是否应默认开启隔离。
    /// </summary>
    public static bool ShouldIsolate(string? mode, bool modded) =>
        Normalize(mode) switch
        {
            Always => true,
            Never => false,
            _ => modded,
        };
}
