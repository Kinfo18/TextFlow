namespace TextFlow.Core.Plugins;

/// <summary>
/// Which plugins are on, as saved in settings.json. Keys are plain text, not an enum: one written by another version
/// must be kept, not make the whole file unreadable. A missing key means the plugin's default.
/// </summary>
public static class PluginSettings
{
    public static bool IsEnabled(IReadOnlyDictionary<string, bool>? saved, string key, bool byDefault) =>
        saved is not null && saved.TryGetValue(key, out var enabled) ? enabled : byDefault;

    /// <summary>A copy of <paramref name="saved"/> with that plugin on or off.</summary>
    public static IReadOnlyDictionary<string, bool> With(IReadOnlyDictionary<string, bool>? saved, string key, bool enabled) =>
        new Dictionary<string, bool>(saved ?? new Dictionary<string, bool>(), StringComparer.Ordinal) { [key] = enabled };
}
