using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace TextFlow.App;

/// <summary>
/// Theme brushes for elements built in code. <c>Application.Current.Resources[key]</c> answers with the Windows
/// theme, not TextFlow's: with Windows dark and TextFlow light it returned the dark-theme yellow, green and pink,
/// unreadable on the light background. This looks the key up in the theme TextFlow actually shows.
/// </summary>
internal static class ThemeBrushes
{
    public static Brush Get(string key)
    {
        var resources = Application.Current.Resources;
        if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
        {
            foreach (var themeKey in ThemeKeys())
            {
                foreach (var dictionary in resources.MergedDictionaries.Prepend(resources))
                {
                    if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out var theme)
                        && theme is ResourceDictionary themed
                        && Find(themed, key) is { } brush)
                    {
                        return brush;
                    }
                }
            }
        }

        return (Brush)resources[key]; // high contrast follows Windows, as the rest of the UI does
    }

    /// <summary>
    /// WinUI's own brushes point at a color ("SystemFillColorSuccess" + "Brush") that they look up in the Windows theme
    /// even when the brush comes from the other one, so the color is taken from the same dictionary.
    /// </summary>
    private static Brush? Find(ResourceDictionary themed, string key)
    {
        const string suffix = "Brush";
        if (key.EndsWith(suffix, StringComparison.Ordinal)
            && themed.TryGetValue(key[..^suffix.Length], out var value) && value is Windows.UI.Color color)
        {
            return new SolidColorBrush(color);
        }

        return themed.TryGetValue(key, out var brush) ? brush as Brush : null;
    }

    private static string[] ThemeKeys() => EffectiveTheme() == ApplicationTheme.Light ? ["Light"] : ["Dark", "Default"];

    private static ApplicationTheme EffectiveTheme() => App.Current.Theme switch
    {
        AppTheme.Light => ApplicationTheme.Light,
        AppTheme.Dark => ApplicationTheme.Dark,
        _ => Application.Current.RequestedTheme,
    };
}
