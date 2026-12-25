using TextFlow.App.Checker;
using TextFlow.App.Dictation;
using TextFlow.App.Plugins;
using TextFlow.Core.Dictation;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Plugins;
using TextFlow.Infrastructure.Checker;

namespace TextFlow.App;

/// <summary>The plugins and what they save (V0.2 H6, ADR-0010).</summary>
public partial class App
{
    private CheckerSetup? _checker;

    /// <summary>Null until startup finishes.</summary>
    internal PluginHost? Plugins { get; private set; }

    /// <summary>«Mis reglas», ready to use: what a hand-edited file got wrong is left out.</summary>
    internal IReadOnlyList<WordRule> WordRuleList => WordRules.Clean(_settings.WordRules);

    private bool IsPolishOn => PluginSettings.IsEnabled(_settings.Plugins, DictationPolishPlugin.PluginKey, byDefault: true);

    /// <summary>Saves the rules; the next dictation uses them, and so does the checker after a restart of its server.</summary>
    internal void SetWordRules(IReadOnlyList<WordRule> rules)
    {
        _settings = _settings with { WordRules = WordRules.Clean(rules) };
        SaveSettings();
        ApplyDictationPolish();
        CheckerContentChanged();
    }

    private void StartPlugins(DictationSetup dictation, AppPaths paths, IDiagnosticSink sink)
    {
        _checker = new CheckerSetup(
            CheckerFiles.In(paths.Root),
            () => (DictationWords, WordRuleList),
            enabled => SetPluginOn(CheckerPlugin.PluginKey, enabled),
            action => _ui!.TryEnqueue(() => action()),
            sink);
        Plugins = new PluginHost(
            [
                new DictationPlugin(dictation, () => DictationKeyName),
                new DictationPolishPlugin(() => IsPolishOn, SetPolishOn),
                new ExtraVariablesPlugin(() => ExtraVariablesPlugin.IsEnabled(_settings), SetExtraVariablesOn),
                new CheckerPlugin(_checker),
            ],
            ex => RecordFault(ex, "Plugins"));
        ApplyDictationPolish();
        if (PluginSettings.IsEnabled(_settings.Plugins, CheckerPlugin.PluginKey, byDefault: false))
        {
            _ = _checker.EnableAsync(); // never blocks startup
        }
    }

    private void SetPluginOn(string key, bool enabled)
    {
        _settings = _settings with { Plugins = PluginSettings.With(_settings.Plugins, key, enabled) };
        SaveSettings();
    }

    private void CheckerContentChanged() => _ = _checker?.RulesChangedAsync();

    private void SetPolishOn(bool enabled)
    {
        SetPluginOn(DictationPolishPlugin.PluginKey, enabled);
        ApplyDictationPolish();
    }

    private void SetExtraVariablesOn(bool enabled)
    {
        SetPluginOn(ExtraVariablesPlugin.PluginKey, enabled);
        _engine?.SetExtraVariables(enabled);
    }

    private void ApplyDictationPolish() =>
        _engine?.SetDictationPolish(IsPolishOn ? new DictationPolish(WordRuleList) : null);
}
