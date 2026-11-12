namespace Beacon.Core.Tests;

internal sealed class TempDirectory : IDisposable
{
    public string Path { get; }

    public TempDirectory()
    {
        var root = Environment.GetEnvironmentVariable("BEACON_TEST_TEMP_ROOT");
        if (string.IsNullOrWhiteSpace(root))
            root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BeaconLauncherTests");

        Path = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(root, Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Path);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
