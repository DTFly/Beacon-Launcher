namespace Beacon.Core.Launching;

public sealed class LaunchPlanException : Exception
{
    public LaunchPlanException(string message) : base(message)
    {
    }

    public LaunchPlanException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
