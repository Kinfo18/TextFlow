namespace TextFlow.Core.Plugins;

/// <summary>
/// The plugins of this TextFlow, in the order they are shown. Everything the UI asks of a plugin goes through here: one
/// that fails is reported and shown as unavailable, and the others go on (ADR-0010).
/// </summary>
public sealed class PluginHost
{
    private static readonly PluginState Unavailable = new(
        IsOn: false, CanToggle: false, "Este complemento falló. Reinicia TextFlow para volver a usarlo.", NeedsAttention: true);

    private readonly Action<Exception> _onFault;

    /// <param name="onFault">Records a plugin's failure; only the exception type may reach the log (ADR-0006).</param>
    /// <exception cref="ArgumentException">Two plugins share a key: they would share their saved state.</exception>
    public PluginHost(IEnumerable<IPlugin> plugins, Action<Exception> onFault)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        _onFault = onFault ?? throw new ArgumentNullException(nameof(onFault));
        Plugins = [.. plugins];
        if (Plugins.DistinctBy(p => p.Key, StringComparer.Ordinal).Count() != Plugins.Count)
        {
            throw new ArgumentException("Two plugins have the same key.", nameof(plugins));
        }
    }

    public IReadOnlyList<IPlugin> Plugins { get; }

    /// <summary>The plugin's state now; never throws.</summary>
    public PluginState Read(IPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        try
        {
            return plugin.State;
        }
        catch (Exception ex)
        {
            _onFault(ex);
            return Unavailable;
        }
    }

    /// <summary>Turns a plugin on or off; a failure is reported, not thrown. Read its state afterwards.</summary>
    public async Task SetEnabledAsync(IPlugin plugin, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        try
        {
            await plugin.SetEnabledAsync(enabled).ConfigureAwait(true); // the caller is the UI
        }
        catch (Exception ex)
        {
            _onFault(ex);
        }
    }
}
