using System;
using System.Globalization;
using System.Windows.Media;

namespace TaskManager.Core.ViewModels;

/// <summary>
/// Display strings for values that change every sample. Values are quantized to what is displayed and the strings
/// are cached per quantized value, so a steady process list formats (and allocates) nothing per tick.
/// </summary>
internal static class Format
{
    private static readonly string?[] Percents = new string?[1001];          // 0.0% .. 100.0%
    private static readonly string?[] WholePercents = new string?[101];      // 0% .. 100%
    private static readonly string?[] Megabytes = new string?[1 << 16];      // 0.0 MB .. 6553.5 MB (tenths)
    private static readonly string?[] Rates = new string?[1 << 14];          // 0.0 .. 1638.3 MB/s (tenths)

    public static int Tenths(double value) => (int)Math.Round(value * 10);

    public static string Percent(int tenths) => Cached(Percents, Math.Clamp(tenths, 0, 1000), static t => (t / 10.0).ToString("0.0", CultureInfo.CurrentCulture) + "%");
    public static string Percent(double value) => Percent(Tenths(value));
    public static string WholePercent(double value) => Cached(WholePercents, Math.Clamp((int)Math.Round(value), 0, 100), static v => v.ToString(CultureInfo.CurrentCulture) + "%");

    /// <summary>Bytes as shown in the process list (KB below 1 MB, tenths of MB, GB above 10 GB).</summary>
    public static string Bytes(double bytes)
    {
        if (bytes >= 10.0 * (1L << 30)) return (bytes / (1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
        if (bytes >= 1L << 20)
        {
            int tenths = (int)(bytes * 10 / (1L << 20));
            return tenths < Megabytes.Length ? Cached(Megabytes, tenths, static t => (t / 10.0).ToString("0.0", CultureInfo.CurrentCulture) + " MB") : (bytes / (1L << 30)).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
        }
        return Kilobytes(bytes);
    }

    /// <summary>The key under which <see cref="Bytes"/> renders the same text (to skip unchanged updates).</summary>
    public static long BytesKey(long bytes) => bytes >= 1L << 20 ? bytes * 10 / (1L << 20) : -(bytes >> 10) - 1;

    private static string Kilobytes(double bytes)
    {
        Span<char> buffer = stackalloc char[16];
        ((long)(bytes / 1024)).TryFormat(buffer, out int written, default, CultureInfo.CurrentCulture);
        " KB".AsSpan().CopyTo(buffer[written..]);
        return buffer[..(written + 3)].ToString();
    }

    public static string Rate(double bytesPerSecond)
    {
        int tenths = (int)(bytesPerSecond * 10 / (1L << 20));
        return tenths < Rates.Length ? Cached(Rates, tenths, static t => (t / 10.0).ToString("0.0", CultureInfo.CurrentCulture) + " MB/秒") : (bytesPerSecond / (1L << 20)).ToString("0", CultureInfo.CurrentCulture) + " MB/秒";
    }

    public static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

    private static string Cached(string?[] table, int index, Func<int, string> create) => table[index] ??= create(index);

    // ---- Heat map (Task Manager style), one palette per theme ----
    private static readonly Brush[] LightHeat = Create("#00FFFFFF", "#FFFFF4D1", "#FFFFECB3", "#FFFFE08A", "#FFFFD054", "#FFFFB940", "#FFFF9F43");
    private static readonly Brush[] DarkHeat = Create("#00000000", "#FF3A3320", "#FF4A3D1A", "#FF5E4A14", "#FF77590F", "#FF94660A", "#FFB36B06");
    private static Brush[] _heat = LightHeat;

    public static bool DarkPalette { set => _heat = value ? DarkHeat : LightHeat; }

    public static int HeatLevel(double share) => share switch
    {
        < 0.005 => 0, < 0.05 => 1, < 0.15 => 2, < 0.30 => 3, < 0.50 => 4, < 0.75 => 5, _ => 6
    };

    public static Brush Heat(int level) => _heat[level];

    private static Brush[] Create(params string[] colors)
    {
        var result = new Brush[colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            brush.Freeze();
            result[i] = brush;
        }
        return result;
    }
}
