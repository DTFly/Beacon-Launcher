namespace Beacon.Core.Auth;

/// <summary>
/// 把微软在线登录、账号文件和 DPAPI 令牌缓存串起来。
/// </summary>
public sealed class MicrosoftAccountService
{
    private readonly AccountService _accounts;
    private readonly MicrosoftTokenStore _tokens;
    private readonly MicrosoftAuthService _auth;

    public MicrosoftAccountService(
        AccountService accounts,
        MicrosoftTokenStore tokens,
        MicrosoftAuthService auth)
    {
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
    }

    public bool IsConfigured => _auth.IsConfigured;

    public MicrosoftTokenStore Tokens => _tokens;

    public Task<DeviceCodeInfo> StartDeviceCodeAsync(CancellationToken cancellationToken = default)
        => _auth.StartDeviceCodeAsync(cancellationToken);

    public async Task<AccountEntry> LoginAsync(
        DeviceCodeInfo code,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var session = await _auth.CompleteDeviceCodeAsync(code, progress, cancellationToken)
            .ConfigureAwait(false);

        var account = _accounts.UpsertMicrosoft(session.Name, session.Uuid);
        if (!string.IsNullOrWhiteSpace(session.RefreshToken))
            _tokens.SaveRefreshToken(account.Id, session.RefreshToken);

        return account;
    }

    public async Task<LaunchSession> RefreshSessionAsync(
        AccountEntry account,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (!AccountService.IsMicrosoft(account))
            throw new AccountException("该账号不是微软账号。");

        var refreshToken = _tokens.GetRefreshToken(account.Id)
            ?? throw new MicrosoftAuthException(
                "没有保存的微软登录，请重新登录微软账号。",
                requiresRelogin: true);

        MicrosoftSession session;
        try
        {
            session = await _auth.RefreshAsync(refreshToken, progress, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (MicrosoftAuthException ex) when (ex.RequiresRelogin)
        {
            _tokens.Remove(account.Id);
            throw;
        }

        if (!string.IsNullOrWhiteSpace(session.RefreshToken))
            _tokens.SaveRefreshToken(account.Id, session.RefreshToken);

        _accounts.UpsertMicrosoft(session.Name, session.Uuid);
        return _auth.ToLaunchSession(session);
    }
}
