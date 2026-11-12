using System.Security.Cryptography;
using System.Text;

namespace Beacon.Core.Auth;

public static class OfflineUuid
{
    public static Guid Compute(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // Java: UUID.nameUUIDFromBytes(("OfflinePlayer:" + name).getBytes(UTF_8))
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));

        // MD5 UUID v3: set version and IETF variant bits.
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

        // Guid.Parse reads the canonical big-endian UUID string, matching Java's UUID bytes.
        return Guid.Parse(Convert.ToHexString(hash));
    }

    public static string ComputeString(string name) => Compute(name).ToString("D");
}
