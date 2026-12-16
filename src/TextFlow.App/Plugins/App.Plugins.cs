using TextFlow.App.Dictation;
using TextFlow.App.Plugins;
using TextFlow.Core.Dictation;
using TextFlow.Core.Plugins;

namespace TextFlow.App;

/// <summary>The plugins and what they save (V0.2 H6, ADR-0010).</summary>
public partial class App
{
    /// <summary>Null until startup finishes.</summary>
    internal PluginHost? Plugins { get; private set; }

    /// <summary>«Mis reglas», ready to use: what a hand-edited file got wrong is left out.</summary>
    internal IReadOnlyList<WordRule> WordRuleList => WordRules.Clean(_settings.WordRules);

    private bool IsPolishOn => PluginSettings.IsEnabled(_settings.Plugins, DictationPolishPlugin.PluginKey, byDefault: true);

    /// <summary>Saves the rules and uses them from the next dictation on.</summary>
    internal void SetWordRules(IReadOnlyList<WordRule> rules)
    {
        _settings = _settings with { WordRules = WordRules.Clean(rules) };
        SaveSettings();
        ApplyDictationPolish();
    }

    private void StartPlugins(DictationSetup dictation)
    {
        Plugins = new PluginHost(
            [
                new DictationPlugin(dictation, () => DictationKeyName),
                new DictationPolishPlugin(() => IsPolishOn, SetPolishOn),
            ],
            RecordFault);
        ApplyDictationPolish();
    }

    private void SetPolishOn(bool enabled)
    {
        _settings = _settings with { Plugins = PluginSettings.With(_settings.Plugins, DictationPolishPlugin.PluginKey, enabled) };
        SaveSettings();
        ApplyDictationPolish();
    }

    private void ApplyDictationPolish() =>
        _engine?.SetDictationPolish(IsPolishOn ? new DictationPolish(WordRuleList) : null);
}
