using TextFlow.Core.Plugins;

namespace TextFlow.App.Plugins;

/// <summary>«Variables extra» (V0.2 H6.4): on by default. What they give is <see cref="Core.Templates.ExtraVariables"/>.</summary>
internal sealed class ExtraVariablesPlugin(Func<bool> isOn, Action<bool> setOn) : IPlugin
{
    public const string PluginKey = "extra-variables";

    public event Action? Changed;

    public string Key => PluginKey;

    public string Title => "Variables extra";

    public string Description => "Saludo según la hora, día, mes y fechas como «dentro de 3 días» dentro de tus textos";

    public string Glyph => "\uE943"; // Code

    public PluginState State => isOn()
        ? new PluginState(IsOn: true)
        : new PluginState(IsOn: false, Message: "Apagadas, los textos que las usan no se insertan y TextFlow te avisa.");

    public static bool IsEnabled(AppSettings settings) => PluginSettings.IsEnabled(settings.Plugins, PluginKey, byDefault: true);

    public Task SetEnabledAsync(bool enabled)
    {
        setOn(enabled);
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
