using System;
using System.Windows;
using Microsoft.Win32;
using TinyRig.Core.Models;

namespace TinyRig.App.Services;

public sealed class ThemeManager
{
    private bool _initialized;

    public ThemePreference Preference { get; private set; } = ThemePreference.System;

    public bool IsDark { get; private set; }

    public event Action<bool>? ThemeChanged;

    public void Initialize(ThemePreference preference)
    {
        Preference = preference;
        IsDark = ResolveIsDark(preference);
        ReplaceThemeDictionary(IsDark);
        _initialized = true;
        ApplyToAllWindows(IsDark);
        ThemeChanged?.Invoke(IsDark);
    }

    public void SetPreference(ThemePreference preference)
    {
        Preference = preference;
        if (!_initialized)
        {
            Initialize(preference);
            return;
        }

        var dark = ResolveIsDark(preference);
        if (dark == IsDark)
        {
            return;
        }

        IsDark = dark;
        ReplaceThemeDictionary(dark);
        ApplyToAllWindows(dark);
        ThemeChanged?.Invoke(dark);
    }

    public bool RefreshSystemTheme()
    {
        if (!_initialized || Preference != ThemePreference.System)
        {
            return false;
        }

        var dark = DetectSystemDark();
        if (dark == IsDark)
        {
            return false;
        }

        IsDark = dark;
        ReplaceThemeDictionary(dark);
        ApplyToAllWindows(dark);
        ThemeChanged?.Invoke(dark);
        return true;
    }

    private static bool ResolveIsDark(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => DetectSystemDark(),
    };

    public static bool DetectSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int light && light == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyToAllWindows(bool dark)
    {
        if (Application.Current is null)
        {
            return;
        }

        foreach (Window window in Application.Current.Windows)
        {
            TitleBarTheme.Apply(window, dark);
        }
    }

    private static void ReplaceThemeDictionary(bool dark)
    {
        if (Application.Current is null)
        {
            return;
        }

        var theme = new ResourceDictionary
        {
            Source = new Uri(
                $"pack://application:,,,/TinyRig;component/Themes/{(dark ? "Dark" : "Light")}.xaml",
                UriKind.Absolute),
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var index = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (source.EndsWith("Light.xaml", StringComparison.OrdinalIgnoreCase)
                || source.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        if (index >= 0)
        {
            dictionaries[index] = theme;
        }
        else
        {
            dictionaries.Insert(0, theme);
        }
    }
}
