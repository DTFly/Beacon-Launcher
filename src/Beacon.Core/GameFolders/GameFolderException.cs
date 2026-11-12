namespace Beacon.Core.GameFolders;

public sealed class GameFolderException : Exception
{
    public string? FolderPath { get; }

    public GameFolderException(string message, string? folderPath = null, Exception? innerException = null)
        : base(message, innerException)
    {
        FolderPath = folderPath;
    }
}
