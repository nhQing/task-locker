using System.Globalization;

namespace TaskLocker.App.Infrastructure;

public static class Formatting
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>350 MB, 1,2 GB...</summary>
    public static string Bytes(long bytes)
    {
        const double mb = 1024d * 1024d;
        const double gb = mb * 1024d;
        return bytes switch
        {
            >= (long)gb => (bytes / gb).ToString("0.0", Vietnamese) + " GB",
            >= (long)mb => (bytes / mb).ToString("0", Vietnamese) + " MB",
            > 0 => "< 1 MB",
            _ => "0 MB",
        };
    }

    public static string Count(int count, string unit) => count.ToString(Vietnamese) + " " + unit;
}
