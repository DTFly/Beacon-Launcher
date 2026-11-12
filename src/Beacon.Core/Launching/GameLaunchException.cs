namespace Beacon.Core.Launching;

public sealed class GameLaunchException : Exception
{
    public GameLaunchException(string message) : base(message)
    {
    }

    public GameLaunchException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
