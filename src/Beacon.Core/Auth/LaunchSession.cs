namespace Beacon.Core.Auth;

/// <summary>
/// 启动游戏时使用的会话信息。离线账号和微软账号共用这一结构。
/// </summary>
public sealed record LaunchSession(
    string Name,
    string Uuid,
    string AccessToken,
    string UserType = "legacy",
    string? Xuid = null,
    string? ClientId = null);
