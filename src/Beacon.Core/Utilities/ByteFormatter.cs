namespace Beacon.Core.Utilities;

public static class ByteFormatter
{
    public static string Format(long bytes)
    {
        const double unit = 1024;
        if (bytes < unit)
            return $"{bytes} B";

        var value = bytes / unit;
        if (value < unit)
            return $"{value:0.0} KB";

        value /= unit;
        return value < unit ? $"{value:0.0} MB" : $"{value / unit:0.00} GB";
    }
}
