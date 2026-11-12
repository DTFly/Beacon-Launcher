using System.Net;
using System.Text;
using Beacon.Core.Auth;
using Beacon.Core.Configuration;

namespace Beacon.Core.Tests;

public sealed class MicrosoftAuthTests
{
    private const string ClientId = "test-client-id";
    private const string ProfileId = "069a79f444e94726a5befca90e38aaf5";
    private const string ProfileName = "Notch";

    private const string DeviceCodeJson = """
        {
          "device_code": "dev-code",
          "user_code": "USER-123",
          "verification_uri": "https://microsoft.com/devicelogin",
          "expires_in": 900,
          "interval": 1,
          "message": "open the page"
        }
        """;

    private const string XboxUserJson = """
        {
          "Token": "xbl-token",
          "DisplayClaims": { "xui": [ { "uhs": "user-hash" } ] }
        }
        """;

    private const string XstsJson = """
        {
          "Token": "xsts-token",
          "DisplayClaims": { "xui": [ { "uhs": "user-hash", "xid": "123456789" } ] }
        }
        """;

    private const string MinecraftLoginJson = """
        { "access_token": "mc-access-token", "expires_in": 86400 }
        """;

    private const string ProfileJson = """
        { "id": "069a79f444e94726a5befca90e38aaf5", "name": "Notch" }
        """;

    [Fact]
    public async Task Device_code_login_completes_full_chain()
    {
        var tokenPolls = 0;
        var sawUserAgent = false;

        var service = CreateService(new FakeHandler(async (request, cancellationToken) =>
        {
            sawUserAgent |= request.Headers.UserAgent.ToString().Contains("BeaconLauncher");
            var path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/devicecode", StringComparison.Ordinal))
                return Json(HttpStatusCode.OK, DeviceCodeJson);

            if (path.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                if (body.Contains("device_code", StringComparison.Ordinal))
                {
                    tokenPolls++;
                    return tokenPolls == 1
                        ? Json(HttpStatusCode.BadRequest, """{"error":"authorization_pending"}""")
                        : Json(HttpStatusCode.OK,
                            """{"access_token":"msa-access-token","refresh_token":"refresh-1","expires_in":3600}""");
                }
            }

            return path switch
            {
                "/user/authenticate" => Json(HttpStatusCode.OK, XboxUserJson),
                "/xsts/authorize" => Json(HttpStatusCode.OK, XstsJson),
                "/authentication/login_with_xbox" => Json(HttpStatusCode.OK, MinecraftLoginJson),
                "/minecraft/profile" => Json(HttpStatusCode.OK, ProfileJson),
                _ => Json(HttpStatusCode.NotFound, $"unexpected path {path}"),
            };
        }));

        var code = await service.StartDeviceCodeAsync(TestContext.Current.CancellationToken);
        Assert.Equal("USER-123", code.UserCode);

        var session = await service.CompleteDeviceCodeAsync(code, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProfileName, session.Name);
        Assert.Equal("069a79f4-44e9-4726-a5be-fca90e38aaf5", session.Uuid);
        Assert.Equal("123456789", session.Xuid);
        Assert.Equal("mc-access-token", session.AccessToken);
        Assert.Equal("refresh-1", session.RefreshToken);
        Assert.Equal(2, tokenPolls);
        Assert.True(sawUserAgent);

        var launch = service.ToLaunchSession(session);
        Assert.Equal("msa", launch.UserType);
        Assert.Equal("123456789", launch.Xuid);
    }

    [Fact]
    public async Task Device_code_login_requires_refresh_token()
    {
        var service = CreateService(new FakeHandler(async (request, cancellationToken) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/devicecode", StringComparison.Ordinal))
                return Json(HttpStatusCode.OK, DeviceCodeJson);

            if (path.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                if (body.Contains("device_code", StringComparison.Ordinal))
                {
                    return Json(HttpStatusCode.OK,
                        """{"access_token":"msa-access-token","expires_in":3600}""");
                }
            }

            return Json(HttpStatusCode.NotFound, "{}");
        }));

        var code = await service.StartDeviceCodeAsync(TestContext.Current.CancellationToken);
        var ex = await Assert.ThrowsAsync<MicrosoftAuthException>(
            () => service.CompleteDeviceCodeAsync(
                code,
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("刷新令牌", ex.Message);
    }

    [Fact]
    public async Task Refresh_invalid_grant_requires_relogin()
    {
        var service = CreateService(new FakeHandler((_, _) =>
            Task.FromResult(Json(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}"""))));

        var ex = await Assert.ThrowsAsync<MicrosoftAuthException>(
            () => service.RefreshAsync("old-refresh-token", cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(ex.RequiresRelogin);
        Assert.Contains("过期", ex.Message);
    }

    [Fact]
    public async Task Xsts_error_maps_to_friendly_message()
    {
        var service = CreateService(FullChainHandler(
            xsts: Json(HttpStatusCode.Unauthorized, """{"XErr":2148916233,"Message":"no xbox"}""")));

        var code = await service.StartDeviceCodeAsync(TestContext.Current.CancellationToken);
        var ex = await Assert.ThrowsAsync<MicrosoftAuthException>(
            () => service.CompleteDeviceCodeAsync(code, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("Xbox 账号", ex.Message);
    }

    [Fact]
    public async Task Profile_404_reports_no_game_ownership()
    {
        var service = CreateService(FullChainHandler(
            profile: Json(HttpStatusCode.NotFound, "{}")));

        var code = await service.StartDeviceCodeAsync(TestContext.Current.CancellationToken);
        var ex = await Assert.ThrowsAsync<MicrosoftAuthException>(
            () => service.CompleteDeviceCodeAsync(code, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("所有权", ex.Message);
    }

    [Fact]
    public void Token_store_roundtrip_is_encrypted()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var store = new MicrosoftTokenStore(paths);
        var accountId = Guid.NewGuid();
        const string refreshToken = "refresh-secret-value";

        store.SaveRefreshToken(accountId, refreshToken);

        Assert.Equal(refreshToken, store.GetRefreshToken(accountId));
        var bytes = File.ReadAllBytes(paths.TokensFile);
        Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(refreshToken)));
        Assert.Equal("BLTK"u8.ToArray(), bytes.AsSpan(0, 4).ToArray());

        store.Remove(accountId);
        Assert.Null(store.GetRefreshToken(accountId));
    }

    [Fact]
    public async Task Microsoft_account_login_persists_refresh_token_and_refresh_works()
    {
        using var temp = new TempDirectory();
        var paths = new BlPaths(temp.Path);
        var accounts = new AccountService(paths);
        var tokens = new MicrosoftTokenStore(paths);
        var refreshCount = 0;

        var service = new MicrosoftAccountService(
            accounts,
            tokens,
            CreateService(new FakeHandler(async (request, cancellationToken) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path.EndsWith("/devicecode", StringComparison.Ordinal))
                    return Json(HttpStatusCode.OK, DeviceCodeJson);

                if (path.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal))
                {
                    var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                    if (body.Contains("refresh_token", StringComparison.Ordinal))
                    {
                        refreshCount++;
                        return Json(HttpStatusCode.OK,
                            """{"access_token":"msa-access-token-2","refresh_token":"refresh-2","expires_in":3600}""");
                    }

                    return Json(HttpStatusCode.OK,
                        """{"access_token":"msa-access-token","refresh_token":"refresh-1","expires_in":3600}""");
                }

                return path switch
                {
                    "/user/authenticate" => Json(HttpStatusCode.OK, XboxUserJson),
                    "/xsts/authorize" => Json(HttpStatusCode.OK, XstsJson),
                    "/authentication/login_with_xbox" => Json(HttpStatusCode.OK, MinecraftLoginJson),
                    "/minecraft/profile" => Json(HttpStatusCode.OK, ProfileJson),
                    _ => Json(HttpStatusCode.NotFound, "{}"),
                };
            })));

        var code = await service.StartDeviceCodeAsync(TestContext.Current.CancellationToken);
        var account = await service.LoginAsync(code, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("microsoft", account.Type);
        Assert.Equal(ProfileName, account.Name);
        Assert.Equal("refresh-1", tokens.GetRefreshToken(account.Id));

        var selected = accounts.GetSelected();
        Assert.NotNull(selected);
        Assert.Equal(account.Id, selected.Id);

        var session = await service.RefreshSessionAsync(account, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("mc-access-token", session.AccessToken);
        Assert.Equal("msa", session.UserType);
        Assert.Equal("refresh-2", tokens.GetRefreshToken(account.Id));
        Assert.Equal(1, refreshCount);
    }

    private static MicrosoftAuthService CreateService(FakeHandler handler)
        => new(
            ClientId,
            new HttpClient(handler),
            delay: (_, _) => Task.CompletedTask);

    private static FakeHandler FullChainHandler(
        HttpResponseMessage? xsts = null,
        HttpResponseMessage? profile = null)
        => new(async (request, cancellationToken) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/devicecode", StringComparison.Ordinal))
                return Json(HttpStatusCode.OK, DeviceCodeJson);

            if (path.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                if (body.Contains("device_code", StringComparison.Ordinal))
                {
                    return Json(HttpStatusCode.OK,
                        """{"access_token":"msa-access-token","refresh_token":"refresh-1","expires_in":3600}""");
                }
            }

            return path switch
            {
                "/user/authenticate" => Json(HttpStatusCode.OK, XboxUserJson),
                "/xsts/authorize" => xsts ?? Json(HttpStatusCode.OK, XstsJson),
                "/authentication/login_with_xbox" => Json(HttpStatusCode.OK, MinecraftLoginJson),
                "/minecraft/profile" => profile ?? Json(HttpStatusCode.OK, ProfileJson),
                _ => Json(HttpStatusCode.NotFound, "{}"),
            };
        });

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => _handler(request, cancellationToken);
    }
}
