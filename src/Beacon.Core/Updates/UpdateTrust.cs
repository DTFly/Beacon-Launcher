namespace Beacon.Core.Updates;

/// <summary>
/// 更新清单的固定入口与签名公钥。
/// 公钥对应本地私钥 build/update-signing-key.local.pem；私钥不得提交或随程序发布。
/// </summary>
public static class UpdateTrust
{
    public const string PublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEzvWL0mf5KSnn/s3XhdgRv2zvysznVytTJ/fKBDGzn+x+iDHK3Vb10pFLTDX+R26xTTtsufhUmdxeWdIpK3W3sg==";

    /// <summary>
    /// 发布仓库确定后替换这里的 owner/repo。当前仓库还没有远程地址。
    /// GitHub Releases 的 latest/download 会重定向到最新发布资产。
    /// </summary>
    public const string DefaultManifestUrl =
        "https://github.com/DTFly/Beacon-Launcher/releases/latest/download/latest.json";

    public const string ManifestUrlEnvironmentVariable = "BEACON_UPDATE_MANIFEST_URL";

    public static Uri GetManifestUri()
    {
        var configured = Environment.GetEnvironmentVariable(ManifestUrlEnvironmentVariable);
        var value = string.IsNullOrWhiteSpace(configured)
            ? DefaultManifestUrl
            : configured.Trim();

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            throw new UpdateException($"更新清单地址无效：{value}");

        if (uri.Scheme != Uri.UriSchemeHttps &&
            !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            throw new UpdateException("更新清单地址必须使用 HTTPS。");
        }

        return uri;
    }
}
