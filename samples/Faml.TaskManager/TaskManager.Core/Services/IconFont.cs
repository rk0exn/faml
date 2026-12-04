using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace TaskManager.Core.Services;

/// <summary>
/// Chooses the icon font of the UI, as WinUI 3 does: Segoe Fluent Icons (Windows 11), otherwise Segoe MDL2 Assets
/// (Windows 10). Both share the code points used here. When neither is installed the icons are hidden (decorative
/// icons collapse, caption buttons fall back to plain text) and the application continues normally.
/// Detection reads the font registration in the registry instead of enumerating every installed font, so it adds
/// well under a millisecond to startup.
///   Resources set: Icon.FontFamily (FontFamily), Icon.Visibility (Visibility), Caption.FontFamily (FontFamily),
///                  Glyph.Minimize / Glyph.Maximize / Glyph.Restore / Glyph.Close (string)
/// </summary>
public static class IconFont
{
    public const string Fluent = "Segoe Fluent Icons";
    public const string Mdl2 = "Segoe MDL2 Assets";

    /// <summary>The icon font in use, or null when none is installed.</summary>
    public static string? Current { get; private set; }

    public static void Apply(ResourceDictionary resources)
    {
        bool fluent = IsInstalled(Fluent), mdl2 = IsInstalled(Mdl2);
        Current = fluent ? Fluent : mdl2 ? Mdl2 : null;
        // With Fluent present, MDL2 stays in the list as WPF's per-glyph fallback.
        var family = Current == null ? null : new FontFamily(fluent && mdl2 ? Fluent + ", " + Mdl2 : Current);
        resources["Icon.FontFamily"] = family ?? new FontFamily("Segoe UI");
        resources["Icon.Visibility"] = family == null ? Visibility.Collapsed : Visibility.Visible;
        resources["Caption.FontFamily"] = family ?? new FontFamily("Segoe UI");
        resources["Glyph.Minimize"] = family == null ? "—" : "";
        resources["Glyph.Maximize"] = family == null ? "□" : "";
        resources["Glyph.Restore"] = family == null ? "❐" : "";
        resources["Glyph.Close"] = family == null ? "✕" : "";
    }

    private static bool IsInstalled(string face)
    {
        try
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts");
                if (key == null) continue;
                foreach (string name in key.GetValueNames())
                    if (name.StartsWith(face, StringComparison.OrdinalIgnoreCase) && (name.Length == face.Length || name[face.Length] is ' ' or '('))
                        return true;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException) { }
        return false;
    }
}
