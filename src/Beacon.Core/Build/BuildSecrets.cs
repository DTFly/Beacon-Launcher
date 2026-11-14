using System.Text;

namespace Beacon.Core.Build;

public static class BuildSecrets
{
    public static string MsClientId { get; } = Decode(GeneratedBuildSecrets.MsClientIdBase64);

    public static bool HasMsClientId => !string.IsNullOrWhiteSpace(MsClientId);

    public static string CurseForgeApiKey { get; } =
        Decode(GeneratedBuildSecrets.CurseForgeApiKeyBase64);

    public static bool HasCurseForgeApiKey => !string.IsNullOrWhiteSpace(CurseForgeApiKey);

    private static string Decode(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return string.Empty;

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(base64));
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }
}
