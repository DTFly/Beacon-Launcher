using System.Security.Cryptography;
using System.Text;

namespace Beacon.Core.Utilities;

/// <summary>项目内使用的哈希/随机键计算。</summary>
public static class Hashing
{
    public static string Sha1Hex(string value) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(value)));

    public static string Sha256Hex(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string RandomHex(int byteCount) =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(byteCount));
}
