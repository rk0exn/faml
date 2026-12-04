using System;
using System.Collections;
using System.Windows;
using Microsoft.Win32;
using TaskManager.Core.ViewModels;

namespace TaskManager.Core.Services;

public enum AppTheme { Light, Dark }

public interface IThemeService
{
    AppTheme Current { get; }
    void Apply(AppTheme theme);
    event EventHandler? Changed;
}

/// <summary>
/// Switches the palette at run time. The palettes are the "Theme.Light" and "Theme.Dark" dictionaries declared in
/// App markup; their entries are copied to the application's top-level resources, which every view and style uses
/// through DynamicResource, so the whole UI (templates included) follows without being rebuilt.
/// </summary>
public sealed class ThemeService : IThemeService
{
    public static ThemeService Instance { get; } = new();
    private ThemeService() { }

    public AppTheme Current { get; private set; } = AppTheme.Light;
    private ResourceDictionary? _applied;
    public event EventHandler? Changed;

    /// <summary>The Windows app mode (Settings > Personalization > Colors).</summary>
    public static AppTheme SystemTheme
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0 ? AppTheme.Dark : AppTheme.Light;
        }
    }

    public void Apply(AppTheme theme)
    {
        var resources = Application.Current.Resources;
        if (resources[theme == AppTheme.Dark ? "Theme.Dark" : "Theme.Light"] is not ResourceDictionary palette)
            throw new InvalidOperationException("The application resources do not define Theme.Light / Theme.Dark.");
        // One merged dictionary per theme, swapped in a single step: setting each palette key on the application
        // resources invalidated every DynamicResource reference in the tree once per key (~40 tree walks per switch).
        var applied = new ResourceDictionary();
        foreach (DictionaryEntry entry in palette) applied[entry.Key] = entry.Value;
        var merged = resources.MergedDictionaries;
        int index = _applied == null ? -1 : merged.IndexOf(_applied);
        if (index >= 0) merged[index] = applied; else merged.Add(applied);
        _applied = applied;
        Format.DarkPalette = theme == AppTheme.Dark;
        Current = theme;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
