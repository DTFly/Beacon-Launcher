using System.Text;
using System.Text.Json;
using Beacon.Core.Configuration;

namespace Beacon.Core.Auth;

public class AccountException : Exception
{
    public AccountException(string message) : base(message)
    {
    }

    public AccountException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed class AccountService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly BlPaths _paths;

    public AccountService(BlPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public string AccountsFile => _paths.AccountsFile;

    public AccountsFile LoadOrCreate()
    {
        _paths.EnsureCreated();

        if (!File.Exists(_paths.AccountsFile))
        {
            var created = new AccountsFile();
            Save(created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(_paths.AccountsFile, Encoding.UTF8);
            var accounts = JsonSerializer.Deserialize(json, AccountsJsonContext.Default.AccountsFile)
                ?? throw new AccountException($"账号文件为空或格式无效：{_paths.AccountsFile}");

            if (accounts.SchemaVersion != 1)
                throw new AccountException($"不支持的账号文件版本：{accounts.SchemaVersion}");

            TryDelete(_paths.AccountsFile + ".bak");
            return accounts;
        }
        catch (JsonException ex)
        {
            throw new AccountException($"账号文件损坏：{_paths.AccountsFile}", ex);
        }
    }

    public IReadOnlyList<AccountEntry> GetAccounts() => LoadOrCreate().Accounts;

    public AccountEntry? GetSelected()
    {
        var file = LoadOrCreate();
        if (!string.IsNullOrWhiteSpace(file.SelectedAccountId))
        {
            var selected = file.Accounts.FirstOrDefault(a =>
                string.Equals(a.Id.ToString("N"), file.SelectedAccountId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Id.ToString("D"), file.SelectedAccountId, StringComparison.OrdinalIgnoreCase));

            if (selected is not null)
                return selected;
        }

        return file.Accounts.FirstOrDefault();
    }

    public AccountEntry LoginOffline(string name)
    {
        var normalizedName = ValidateOfflineName(name);
        var file = LoadOrCreate();
        var uuid = OfflineUuid.ComputeString(normalizedName);

        var account = file.Accounts.FirstOrDefault(a =>
            string.Equals(a.Type, "offline", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.Name, normalizedName, StringComparison.Ordinal));

        if (account is null)
        {
            account = new AccountEntry
            {
                Id = Guid.NewGuid(),
                Type = "offline",
                Name = normalizedName,
                Uuid = uuid,
                LastUsedUtc = DateTimeOffset.UtcNow,
            };
            file.Accounts.Add(account);
        }
        else
        {
            account.Uuid = uuid;
            account.LastUsedUtc = DateTimeOffset.UtcNow;
        }

        file.SelectedAccountId = account.Id.ToString("N");
        Save(file);
        return account;
    }

    public bool Select(string idOrName)
    {
        var file = LoadOrCreate();
        var account = Find(file, idOrName);
        if (account is null)
            return false;

        account.LastUsedUtc = DateTimeOffset.UtcNow;
        file.SelectedAccountId = account.Id.ToString("N");
        Save(file);
        return true;
    }

    public bool Remove(string idOrName)
    {
        var file = LoadOrCreate();
        var account = Find(file, idOrName);
        if (account is null)
            return false;

        file.Accounts.Remove(account);
        if (string.Equals(file.SelectedAccountId, account.Id.ToString("N"), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(file.SelectedAccountId, account.Id.ToString("D"), StringComparison.OrdinalIgnoreCase))
        {
            file.SelectedAccountId = null;
        }

        Save(file);
        return true;
    }

    public static LaunchSession CreateSession(AccountEntry account)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (IsMicrosoft(account))
        {
            throw new AccountException(
                "微软账号需要在启动前刷新登录，不能使用离线会话。请让启动器先完成微软登录。");
        }

        var name = ValidateOfflineName(account.Name);
        var uuid = Guid.TryParse(account.Uuid, out var parsed)
            ? parsed.ToString("D")
            : OfflineUuid.ComputeString(name);

        var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))
            .ToLowerInvariant();

        return new LaunchSession(name, uuid, token);
    }

    public static bool IsMicrosoft(AccountEntry account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return string.Equals(account.Type, "microsoft", StringComparison.OrdinalIgnoreCase);
    }

    public AccountEntry UpsertMicrosoft(string name, string uuid)
    {
        var normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length == 0)
            throw new AccountException("微软账号名称为空。");

        if (!Guid.TryParse(uuid, out var parsedUuid))
            throw new AccountException($"微软账号 UUID 无效：{uuid}");

        var normalizedUuid = parsedUuid.ToString("D");
        var file = LoadOrCreate();
        var account = file.Accounts.FirstOrDefault(a =>
            IsMicrosoft(a) &&
            string.Equals(a.Uuid, normalizedUuid, StringComparison.OrdinalIgnoreCase));

        if (account is null)
        {
            account = new AccountEntry
            {
                Id = Guid.NewGuid(),
                Type = "microsoft",
                Name = normalizedName,
                Uuid = normalizedUuid,
                LastUsedUtc = DateTimeOffset.UtcNow,
            };
            file.Accounts.Add(account);
        }
        else
        {
            account.Name = normalizedName;
            account.LastUsedUtc = DateTimeOffset.UtcNow;
        }

        file.SelectedAccountId = account.Id.ToString("N");
        Save(file);
        return account;
    }

    public AccountEntry? FindAccount(string idOrName) => Find(LoadOrCreate(), idOrName);

    public static string ValidateOfflineName(string? name)
    {
        var normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
            throw new AccountException("离线用户名不能为空。");

        if (normalized.Length > 16)
            throw new AccountException("离线用户名不能超过 16 个字符。");

        if (normalized.Any(char.IsControl))
            throw new AccountException("离线用户名不能包含控制字符。");

        return normalized;
    }

    private static AccountEntry? Find(AccountsFile file, string idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName))
            return null;

        var byId = file.Accounts.FirstOrDefault(a =>
            string.Equals(a.Id.ToString("N"), idOrName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a.Id.ToString("D"), idOrName, StringComparison.OrdinalIgnoreCase));

        return byId ?? file.Accounts.FirstOrDefault(a =>
            string.Equals(a.Name, idOrName, StringComparison.OrdinalIgnoreCase));
    }

    private void Save(AccountsFile accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        _paths.EnsureCreated();

        var json = JsonSerializer.Serialize(accounts, AccountsJsonContext.Default.AccountsFile);
        var tempFile = _paths.AccountsFile + ".tmp";

        try
        {
            File.WriteAllText(tempFile, json, Utf8NoBom);
            File.Move(tempFile, _paths.AccountsFile, overwrite: true);
            TryDelete(_paths.AccountsFile + ".bak");
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不应影响账号读写。
        }
    }
}
