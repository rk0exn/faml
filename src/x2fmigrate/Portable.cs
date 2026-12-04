using System.Text;

/// <summary>The few runtime APIs x2fmigrate uses that differ between .NET and its .NET Framework 4.8 build.</summary>
static class Portable
{
#if NETFRAMEWORK
    public static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

    public static string TrimEndingSeparator(string path) =>
        path.Length > Path.GetPathRoot(path)!.Length ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : path;

    public static string RelativePath(string relativeTo, string path)
    {
        string from = TrimEndingSeparator(Path.GetFullPath(relativeTo)) + Path.DirectorySeparatorChar;
        var relative = new Uri(from).MakeRelativeUri(new Uri(Path.GetFullPath(path)));
        return Uri.UnescapeDataString(relative.ToString()).Replace('/', Path.DirectorySeparatorChar);
    }

    // One command-line argument, quoted as the C runtime (CommandLineToArgvW) reads it.
    public static string QuoteArgument(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0) return arg;
        var quoted = new StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
#else
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static string TrimEndingSeparator(string path) => Path.TrimEndingDirectorySeparator(path);
    public static string RelativePath(string relativeTo, string path) => Path.GetRelativePath(relativeTo, path);
#endif
}
