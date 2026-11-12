namespace Beacon.Core.Configuration;

public sealed class ConfigException : Exception
{
    public string ConfigPath { get; }

    public ConfigException(string configPath, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ConfigPath = configPath;
    }
}
