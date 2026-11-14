namespace Beacon.Core.Utilities;

public static class LogRedaction
{
    public static string Redact(string value, string? secret) =>
        string.IsNullOrEmpty(secret)
            ? value
            : value.Replace(secret, "***", StringComparison.Ordinal);
}
