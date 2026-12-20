namespace TextFlow.Core.Plugins;

/// <param name="CanToggle">False while the plugin cannot be switched at all; its card shows the switch disabled.</param>
/// <param name="Message">What is going on or what to do, for the user; null when there is nothing to say.</param>
/// <param name="NeedsAttention">The message also shows in the list: a download, a failure or something left to do.</param>
public sealed record PluginState(bool IsOn, bool CanToggle = true, string? Message = null, bool NeedsAttention = false);

/// <summary>
/// A feature the user turns on and off and sets up in «Complementos» (V0.2 H6, ADR-0010). Plugins are built into TextFlow, never
/// loaded from elsewhere, and never touch the keyboard hook, the target, the clipboard or the insertion.
/// </summary>
public interface IPlugin
{
    /// <summary>Stable id, as saved in settings.json.</summary>
    string Key { get; }

    string Title { get; }

    string Description { get; }

    /// <summary>One character of Segoe Fluent Icons.</summary>
    string Glyph { get; }

    PluginState State { get; }

    /// <summary><see cref="State"/> changed, here or anywhere else. Raised on the UI thread.</summary>
    event Action? Changed;

    Task SetEnabledAsync(bool enabled);
}
