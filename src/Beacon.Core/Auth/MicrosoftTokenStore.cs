using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Beacon.Core.Configuration;

namespace Beacon.Core.Auth;

/// <summary>
/// 微软刷新令牌缓存。只保存刷新令牌，不保存 Minecraft 访问令牌。
/// 整个 JSON 使用 Windows DPAPI（当前用户）加密后写入 tokens.bin。
/// </summary>
public sealed class MicrosoftTokenStore
{
    private static readonly byte[] Magic = "BLTK"u8.ToArray();
    private static readonly byte[] Entropy = "BeaconLauncher.MicrosoftTokens.v1"u8.ToArray();
    private const byte FormatVersion = 1;

    private readonly BlPaths _paths;

    public MicrosoftTokenStore(BlPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public string FilePath => _paths.TokensFile;

    public string? GetRefreshToken(Guid accountId)
    {
        var file = Load();
        var record = file.Accounts.FirstOrDefault(a => a.AccountId == accountId);
        return string.IsNullOrWhiteSpace(record?.RefreshToken) ? null : record.RefreshToken;
    }

    public void SaveRefreshToken(Guid accountId, string refreshToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        var file = Load();
        var record = file.Accounts.FirstOrDefault(a => a.AccountId == accountId);
        if (record is null)
        {
            record = new MicrosoftTokenRecord { AccountId = accountId };
            file.Accounts.Add(record);
        }

        record.RefreshToken = refreshToken;
        record.UpdatedUtc = DateTimeOffset.UtcNow;
        Save(file);
    }

    public void Remove(Guid accountId)
    {
        MicrosoftTokensFile file;
        try
        {
            file = Load();
        }
        catch (AccountException)
        {
            TryDelete();
            return;
        }

        if (file.Accounts.RemoveAll(a => a.AccountId == accountId) > 0)
            Save(file);
    }

    private MicrosoftTokensFile Load()
    {
        if (!File.Exists(_paths.TokensFile))
            return new MicrosoftTokensFile();

        var bytes = File.ReadAllBytes(_paths.TokensFile);
        if (bytes.Length < Magic.Length + 1 ||
            !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            throw new AccountException($"微软令牌缓存格式无效：{_paths.TokensFile}");
        }

        if (bytes[Magic.Length] != FormatVersion)
            throw new AccountException($"不支持的微软令牌缓存版本：{bytes[Magic.Length]}");

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("微软令牌缓存使用 Windows DPAPI，当前平台不受支持。");

        try
        {
            var plain = ProtectedData.Unprotect(
                bytes[(Magic.Length + 1)..],
                Entropy,
                DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize(
                       plain,
                       MicrosoftTokensJsonContext.Default.MicrosoftTokensFile)
                   ?? new MicrosoftTokensFile();
        }
        catch (CryptographicException ex)
        {
            throw new AccountException(
                "微软令牌缓存无法解密（可能来自其他 Windows 用户或电脑），请重新登录微软账号。",
                ex);
        }
    }

    private void Save(MicrosoftTokensFile file)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("微软令牌缓存使用 Windows DPAPI，当前平台不受支持。");

        _paths.EnsureCreated();

        var json = JsonSerializer.SerializeToUtf8Bytes(
            file,
            MicrosoftTokensJsonContext.Default.MicrosoftTokensFile);
        var encrypted = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);

        var bytes = new byte[Magic.Length + 1 + encrypted.Length];
        Magic.CopyTo(bytes, 0);
        bytes[Magic.Length] = FormatVersion;
        encrypted.CopyTo(bytes, Magic.Length + 1);

        var tempFile = _paths.TokensFile + ".tmp";
        try
        {
            File.WriteAllBytes(tempFile, bytes);
            File.Move(tempFile, _paths.TokensFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    private void TryDelete()
    {
        try
        {
            if (File.Exists(_paths.TokensFile))
                File.Delete(_paths.TokensFile);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public sealed class MicrosoftTokensFile
{
    public int SchemaVersion { get; set; } = 1;
    public List<MicrosoftTokenRecord> Accounts { get; set; } = [];
}

public sealed class MicrosoftTokenRecord
{
    public Guid AccountId { get; set; }
    public string RefreshToken { get; set; } = string.Empty;
    public DateTimeOffset UpdatedUtc { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MicrosoftTokensFile))]
internal partial class MicrosoftTokensJsonContext : JsonSerializerContext
{
}
