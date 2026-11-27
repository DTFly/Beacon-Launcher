using System.Security.Cryptography;

namespace Beacon.Core.Updates;

/// <summary>
/// 校验更新清单的分离签名。签名使用 ECDSA P-256 + SHA-256，
/// 格式为 DER（OpenSSL 默认输出），公钥为 SubjectPublicKeyInfo。
/// </summary>
public static class UpdateSignatureVerifier
{
    public static bool Verify(
        ReadOnlySpan<byte> manifest,
        ReadOnlySpan<byte> signature,
        string publicKeyBase64)
    {
        if (manifest.IsEmpty || signature.IsEmpty || string.IsNullOrWhiteSpace(publicKeyBase64))
            return false;

        try
        {
            var publicKey = Convert.FromBase64String(publicKeyBase64.Trim());
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(publicKey, out _);

            if (ecdsa.KeySize != 256)
                return false;

            return ecdsa.VerifyData(
                manifest,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }
}
