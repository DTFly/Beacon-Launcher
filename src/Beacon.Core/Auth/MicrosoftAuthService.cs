using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Beacon.Core.Build;

namespace Beacon.Core.Auth;

public sealed class MicrosoftAuthException : AccountException
{
    public MicrosoftAuthException(string message, bool requiresRelogin = false) : base(message)
    {
        RequiresRelogin = requiresRelogin;
    }

    public bool RequiresRelogin { get; }
}

public sealed record DeviceCodeInfo(
    string DeviceCode,
    string UserCode,
    string VerificationUri,
    int ExpiresInSeconds,
    int IntervalSeconds,
    string Message);

public sealed record MicrosoftSession(
    string Name,
    string Uuid,
    string Xuid,
    string AccessToken,
    string RefreshToken,
    TimeSpan ExpiresIn);

/// <summary>
/// 微软 OAuth 设备码流程 + Xbox Live/XSTS + Minecraft Services。
/// 只负责在线验证，不负责账号落盘和令牌持久化。
/// </summary>
public sealed class MicrosoftAuthService
{
    private const string Scope = "XboxLive.signin offline_access";

    private static readonly Uri DeviceCodeEndpoint =
        new("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode");
    private static readonly Uri TokenEndpoint =
        new("https://login.microsoftonline.com/consumers/oauth2/v2.0/token");
    private static readonly Uri XboxUserAuthEndpoint =
        new("https://user.auth.xboxlive.com/user/authenticate");
    private static readonly Uri XstsEndpoint =
        new("https://xsts.auth.xboxlive.com/xsts/authorize");
    private static readonly Uri MinecraftLoginEndpoint =
        new("https://api.minecraftservices.com/authentication/login_with_xbox");
    private static readonly Uri MinecraftProfileEndpoint =
        new("https://api.minecraftservices.com/minecraft/profile");

    private readonly HttpClient _http;
    private readonly string _clientId;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public MicrosoftAuthService(
        string? clientId = null,
        HttpClient? httpClient = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _clientId = (clientId ?? BuildSecrets.MsClientId).Trim();
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _delay = delay ?? ((value, token) => Task.Delay(value, token));
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_clientId);

    public async Task<DeviceCodeInfo> StartDeviceCodeAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        using var response = await SendAsync(
                () => CreateFormRequest(
                    DeviceCodeEndpoint,
                    new Dictionary<string, string>
                    {
                        ["client_id"] = _clientId,
                        ["scope"] = Scope,
                    }),
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
            throw CreateOAuthException(json, "申请微软设备码失败");

        var data = Deserialize(json, MicrosoftAuthJsonContext.Default.DeviceCodeResponse);
        if (string.IsNullOrWhiteSpace(data.DeviceCode) ||
            string.IsNullOrWhiteSpace(data.UserCode) ||
            string.IsNullOrWhiteSpace(data.VerificationUri))
        {
            throw new MicrosoftAuthException("微软设备码响应缺少必要字段。");
        }

        return new DeviceCodeInfo(
            data.DeviceCode,
            data.UserCode,
            data.VerificationUri,
            Math.Max(1, data.ExpiresIn),
            Math.Max(1, data.Interval),
            data.Message ?? string.Empty);
    }

    public async Task<MicrosoftSession> CompleteDeviceCodeAsync(
        DeviceCodeInfo code,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        ArgumentNullException.ThrowIfNull(code);

        var intervalSeconds = Math.Max(1, code.IntervalSeconds);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, code.ExpiresInSeconds));
        OAuthTokenResponse? token = null;

        progress?.Report("等待浏览器授权...");
        while (token is null)
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new MicrosoftAuthException("设备码已过期，请重新开始微软登录。");

            await _delay(TimeSpan.FromSeconds(intervalSeconds), cancellationToken)
                .ConfigureAwait(false);

            var poll = await PollTokenAsync(code.DeviceCode, cancellationToken).ConfigureAwait(false);
            if (poll.Pending)
            {
                if (poll.SlowDown)
                    intervalSeconds += 5;
                continue;
            }

            token = poll.Token
                ?? throw new MicrosoftAuthException("微软登录返回了空令牌。");
        }

        if (string.IsNullOrWhiteSpace(token.RefreshToken))
        {
            throw new MicrosoftAuthException(
                "微软登录没有返回刷新令牌，无法保持登录。请确认应用允许 offline_access。");
        }

        progress?.Report("正在验证 Xbox Live...");
        return await CompleteXboxChainAsync(token, cancellationToken, progress)
            .ConfigureAwait(false);
    }

    public async Task<MicrosoftSession> RefreshAsync(
        string refreshToken,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new MicrosoftAuthException("没有保存的微软登录，请重新登录。", requiresRelogin: true);

        progress?.Report("正在刷新微软登录...");

        using var response = await SendAsync(
                () => CreateFormRequest(
                    TokenEndpoint,
                    new Dictionary<string, string>
                    {
                        ["client_id"] = _clientId,
                        ["grant_type"] = "refresh_token",
                        ["refresh_token"] = refreshToken,
                        ["scope"] = Scope,
                    }),
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var error = TryDeserialize(json, MicrosoftAuthJsonContext.Default.OAuthErrorResponse);
            if (error?.Error is "invalid_grant" or "interaction_required")
                throw new MicrosoftAuthException("微软登录已过期，请重新登录。", requiresRelogin: true);

            throw CreateOAuthException(json, "刷新微软登录失败");
        }

        var token = Deserialize(json, MicrosoftAuthJsonContext.Default.OAuthTokenResponse);
        if (string.IsNullOrWhiteSpace(token.AccessToken))
            throw new MicrosoftAuthException("微软登录响应缺少访问令牌。");

        token.RefreshToken ??= refreshToken;

        progress?.Report("正在刷新 Xbox Live...");
        return await CompleteXboxChainAsync(token, cancellationToken, progress)
            .ConfigureAwait(false);
    }

    public LaunchSession ToLaunchSession(MicrosoftSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new LaunchSession(
            session.Name,
            session.Uuid,
            session.AccessToken,
            "msa",
            string.IsNullOrWhiteSpace(session.Xuid) ? null : session.Xuid);
    }

    private async Task<TokenPollResult> PollTokenAsync(
        string deviceCode,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
                () => CreateFormRequest(
                    TokenEndpoint,
                    new Dictionary<string, string>
                    {
                        ["client_id"] = _clientId,
                        ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                        ["device_code"] = deviceCode,
                    }),
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            return new TokenPollResult(
                Pending: false,
                SlowDown: false,
                Deserialize(json, MicrosoftAuthJsonContext.Default.OAuthTokenResponse));
        }

        var error = TryDeserialize(json, MicrosoftAuthJsonContext.Default.OAuthErrorResponse);
        switch (error?.Error)
        {
            case "authorization_pending":
                return new TokenPollResult(Pending: true, SlowDown: false, Token: null);
            case "slow_down":
                return new TokenPollResult(Pending: true, SlowDown: true, Token: null);
            case "expired_token":
                throw new MicrosoftAuthException("设备码已过期，请重新开始微软登录。");
            case "authorization_declined":
                throw new MicrosoftAuthException("微软登录已被拒绝。");
            case "bad_verification_code":
                throw new MicrosoftAuthException("设备码无效，请重新开始微软登录。");
            default:
                throw CreateOAuthException(json, "微软登录失败");
        }
    }

    private async Task<MicrosoftSession> CompleteXboxChainAsync(
        OAuthTokenResponse token,
        CancellationToken cancellationToken,
        IProgress<string>? progress)
    {
        var xbl = await AuthenticateXboxAsync(token.AccessToken, cancellationToken)
            .ConfigureAwait(false);
        var xblUhs = xbl.DisplayClaims?.Xui.FirstOrDefault()?.Uhs;
        if (string.IsNullOrWhiteSpace(xbl.Token) || string.IsNullOrWhiteSpace(xblUhs))
            throw new MicrosoftAuthException("Xbox Live 验证响应无效。");

        progress?.Report("正在获取 Xbox 授权...");
        var xsts = await AuthorizeXstsAsync(xbl.Token, cancellationToken).ConfigureAwait(false);
        var xstsClaim = xsts.DisplayClaims?.Xui.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(xsts.Token) || string.IsNullOrWhiteSpace(xstsClaim?.Uhs))
            throw new MicrosoftAuthException("Xbox Live 授权响应无效。");

        progress?.Report("正在登录 Minecraft...");
        var minecraft = await LoginMinecraftAsync(
                xsts.Token,
                xstsClaim.Uhs,
                cancellationToken)
            .ConfigureAwait(false);

        progress?.Report("正在读取 Minecraft 档案...");
        var profile = await GetProfileAsync(minecraft.AccessToken, cancellationToken)
            .ConfigureAwait(false);

        if (!Guid.TryParseExact(profile.Id, "N", out var uuid) &&
            !Guid.TryParse(profile.Id, out uuid))
        {
            throw new MicrosoftAuthException("Minecraft 档案返回了无效的 UUID。");
        }

        if (string.IsNullOrWhiteSpace(profile.Name))
            throw new MicrosoftAuthException("Minecraft 档案没有返回玩家名称。");

        return new MicrosoftSession(
            profile.Name.Trim(),
            uuid.ToString("D"),
            xstsClaim.Xid ?? string.Empty,
            minecraft.AccessToken,
            token.RefreshToken ?? string.Empty,
            TimeSpan.FromSeconds(Math.Max(0, minecraft.ExpiresIn)));
    }

    private async Task<XboxAuthResponse> AuthenticateXboxAsync(
        string microsoftAccessToken,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                RpsTicket = "d=" + microsoftAccessToken,
            },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT",
        };

        using var response = await SendAsync(
                () => CreateJsonRequest(XboxUserAuthEndpoint, payload),
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new MicrosoftAuthException(
                response.StatusCode == HttpStatusCode.Unauthorized
                    ? "微软账号验证失败，请重新登录。"
                    : $"Xbox Live 验证失败（HTTP {(int)response.StatusCode}）。");
        }

        return Deserialize(json, MicrosoftAuthJsonContext.Default.XboxAuthResponse);
    }

    private async Task<XboxAuthResponse> AuthorizeXstsAsync(
        string xblToken,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { xblToken },
            },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT",
        };

        using var response = await SendAsync(
                () => CreateJsonRequest(XstsEndpoint, payload),
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var error = TryDeserialize(json, MicrosoftAuthJsonContext.Default.XboxErrorResponse);
            if (error is not null && error.XErr != 0)
                throw CreateXboxException(error.XErr);

            throw new MicrosoftAuthException(
                $"Xbox Live 授权失败（HTTP {(int)response.StatusCode}）。");
        }

        return Deserialize(json, MicrosoftAuthJsonContext.Default.XboxAuthResponse);
    }

    private async Task<MinecraftLoginResponse> LoginMinecraftAsync(
        string xstsToken,
        string userHash,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            identityToken = $"XBL3.0 x={userHash};{xstsToken}",
        };

        using var response = await SendAsync(
                () => CreateJsonRequest(MinecraftLoginEndpoint, payload),
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    "Minecraft 登录被拒绝，请确认账号拥有 Minecraft: Java Edition。",
                HttpStatusCode.TooManyRequests => "Minecraft 登录请求过于频繁，请稍后重试。",
                _ => $"Minecraft 登录失败（HTTP {(int)response.StatusCode}）。",
            };
            throw new MicrosoftAuthException(message);
        }

        var login = Deserialize(json, MicrosoftAuthJsonContext.Default.MinecraftLoginResponse);
        if (string.IsNullOrWhiteSpace(login.AccessToken))
            throw new MicrosoftAuthException("Minecraft 登录响应缺少访问令牌。");

        return login;
    }

    private async Task<MinecraftProfileResponse> GetProfileAsync(
        string minecraftAccessToken,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, MinecraftProfileEndpoint);
                    request.Headers.UserAgent.ParseAdd(BuildInfo.UserAgent);
                    request.Headers.Accept.ParseAdd("application/json");
                    request.Headers.Authorization =
                        new System.Net.Http.Headers.AuthenticationHeaderValue(
                            "Bearer",
                            minecraftAccessToken);
                    return request;
                },
                cancellationToken)
            .ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new MicrosoftAuthException("该微软账号没有 Minecraft: Java Edition 的所有权。");

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new MicrosoftAuthException("Minecraft 访问令牌无效，请重新登录。");

        if (!response.IsSuccessStatusCode)
            throw new MicrosoftAuthException(
                $"读取 Minecraft 档案失败（HTTP {(int)response.StatusCode}）。");

        return Deserialize(json, MicrosoftAuthJsonContext.Default.MinecraftProfileResponse);
    }

    private static MicrosoftAuthException CreateXboxException(long xerr) => new(
        xerr switch
        {
            2148916233 => "该微软账号没有 Xbox 账号，请先创建 Xbox 档案。",
            2148916235 => "Xbox Live 在你所在的地区不可用。",
            2148916236 or 2148916237 => "Xbox 账号需要完成年龄验证。",
            2148916238 => "儿童账号需要加入家庭组并由成人批准后才能登录。",
            _ => $"Xbox Live 验证失败（XErr {xerr}）。",
        });

    private static MicrosoftAuthException CreateOAuthException(string json, string fallback)
    {
        var error = TryDeserialize(json, MicrosoftAuthJsonContext.Default.OAuthErrorResponse);
        var code = error?.Error;
        var message = code switch
        {
            "unauthorized_client" or "invalid_client" =>
                "微软登录失败：应用配置无效或未启用设备码登录。",
            "invalid_grant" => "微软登录已过期，请重新登录。",
            "interaction_required" => "需要重新进行微软登录。",
            "consent_required" => "需要同意应用权限后才能登录。",
            "authorization_declined" => "微软登录已被拒绝。",
            "expired_token" => "设备码已过期，请重新开始微软登录。",
            "slow_down" => "请求过于频繁，请稍后重试。",
            _ when !string.IsNullOrWhiteSpace(code) => $"{fallback}（{code}）。",
            _ => fallback + "。",
        };

        var requiresRelogin = code is "invalid_grant" or "interaction_required";
        return new MicrosoftAuthException(message, requiresRelogin);
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
        {
            throw new MicrosoftAuthException("微软登录不可用。");
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = requestFactory();
            try
            {
                return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (attempt == 0)
            {
                await _delay(TimeSpan.FromMilliseconds(500), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new MicrosoftAuthException(
                    $"无法连接 {request.RequestUri?.Host}：{ex.GetBaseException().Message}");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new MicrosoftAuthException(
                    $"连接 {request.RequestUri?.Host} 超时。");
            }
        }
    }

    private static HttpRequestMessage CreateFormRequest(
        Uri uri,
        IReadOnlyDictionary<string, string> form)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.UserAgent.ParseAdd(BuildInfo.UserAgent);
        request.Headers.Accept.ParseAdd("application/json");
        request.Content = new FormUrlEncodedContent(form);
        return request;
    }

    private static HttpRequestMessage CreateJsonRequest<T>(Uri uri, T payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.UserAgent.ParseAdd(BuildInfo.UserAgent);
        request.Headers.Accept.ParseAdd("application/json");
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");
        return request;
    }

    private static T Deserialize<T>(string json, JsonTypeInfo<T> typeInfo)
        => TryDeserialize(json, typeInfo)
           ?? throw new MicrosoftAuthException("微软登录响应格式无效。");

    private static T? TryDeserialize<T>(string json, JsonTypeInfo<T> typeInfo)
    {
        try
        {
            return JsonSerializer.Deserialize(json, typeInfo);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private readonly record struct TokenPollResult(
        bool Pending,
        bool SlowDown,
        OAuthTokenResponse? Token);
}

internal sealed class DeviceCodeResponse
{
    [JsonPropertyName("device_code")]
    public string DeviceCode { get; set; } = string.Empty;

    [JsonPropertyName("user_code")]
    public string UserCode { get; set; } = string.Empty;

    [JsonPropertyName("verification_uri")]
    public string VerificationUri { get; set; } = string.Empty;

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }

    [JsonPropertyName("interval")]
    public int Interval { get; set; } = 5;

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

internal sealed class OAuthTokenResponse
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

internal sealed class OAuthErrorResponse
{
    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; set; }
}

internal sealed class XboxAuthResponse
{
    [JsonPropertyName("Token")]
    public string Token { get; set; } = string.Empty;

    [JsonPropertyName("DisplayClaims")]
    public XboxDisplayClaims? DisplayClaims { get; set; }
}

internal sealed class XboxDisplayClaims
{
    [JsonPropertyName("xui")]
    public List<XboxUserClaim> Xui { get; set; } = [];
}

internal sealed class XboxUserClaim
{
    [JsonPropertyName("uhs")]
    public string? Uhs { get; set; }

    [JsonPropertyName("xid")]
    public string? Xid { get; set; }
}

internal sealed class XboxErrorResponse
{
    [JsonPropertyName("XErr")]
    public long XErr { get; set; }

    [JsonPropertyName("Message")]
    public string? Message { get; set; }
}

internal sealed class MinecraftLoginResponse
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = string.Empty;

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}

internal sealed class MinecraftProfileResponse
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DeviceCodeResponse))]
[JsonSerializable(typeof(OAuthTokenResponse))]
[JsonSerializable(typeof(OAuthErrorResponse))]
[JsonSerializable(typeof(XboxAuthResponse))]
[JsonSerializable(typeof(XboxErrorResponse))]
[JsonSerializable(typeof(MinecraftLoginResponse))]
[JsonSerializable(typeof(MinecraftProfileResponse))]
internal partial class MicrosoftAuthJsonContext : JsonSerializerContext
{
}
