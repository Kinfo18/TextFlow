using TextFlow.Core.Plugins;

namespace TextFlow.App.Plugins;

/// <summary>«Pulido del dictado» (V0.2 H6.1): on by default. What it does is <see cref="Core.Dictation.DictationPolish"/>.</summary>
internal sealed class DictationPolishPlugin(Func<bool> isOn, Action<bool> setOn) : IPlugin
{
    public const string PluginKey = "dictation-polish";

    public event Action? Changed;

    public string Key => PluginKey;

    public string Title => "Pulido del dictado";

    public string Description => "Arregla espacios, signos y la mayúscula inicial, pone números y horas en cifras, y aplica tus reglas antes de escribir";

    public string Glyph => "\uE8D2"; // Font

    public PluginState State => new(isOn());

    public Task SetEnabledAsync(bool enabled)
    {
        setOn(enabled);
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
