using TextFlow.App.Dictation;
using TextFlow.Core.Plugins;

namespace TextFlow.App.Plugins;

/// <summary>
/// Dictation as a plugin: only a view of <see cref="DictationSetup"/>, as <see cref="DictationSettingsView"/> is. Its
/// on/off lives in <c>VoiceEnabled</c>, never in <c>Plugins</c>, so the two cannot disagree.
/// </summary>
internal sealed class DictationPlugin : IPlugin
{
    private readonly DictationSetup _setup;
    private readonly Func<string> _keyName;

    public DictationPlugin(DictationSetup setup, Func<string> keyName)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _keyName = keyName ?? throw new ArgumentNullException(nameof(keyName));
        _setup.Changed += _ => Changed?.Invoke(); // both live as long as the app
    }

    public event Action? Changed;

    public const string PluginKey = "dictation";

    public string Key => PluginKey;

    public string Title => "Dictado por voz";

    public string Description => DictationStatusText.Description(_keyName());

    public string Glyph => "\uE720"; // Microphone

    public PluginState State
    {
        get
        {
            var status = _setup.Status;
            var message = status.State == DictationSetupState.Downloading
                ? DictationStatusText.Progress(status)
                : DictationStatusText.Message(status, _setup, _keyName());
            return new PluginState(
                status.Wanted, Message: message,
                NeedsAttention: status.State is DictationSetupState.Downloading or DictationSetupState.Failed);
        }
    }

    public Task SetEnabledAsync(bool enabled) => enabled ? _setup.EnableAsync() : _setup.DisableAsync();
}
