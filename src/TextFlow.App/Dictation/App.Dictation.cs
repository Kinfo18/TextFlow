using TextFlow.Contracts.Voice;
using TextFlow.Core.Dictation;
using TextFlow.Core.Input;
using TextFlow.Core.Voice;

namespace TextFlow.App;

/// <summary>The dictation choices of Complementos › Dictado por voz (V0.2 H4.4): what they are, saving and applying them.</summary>
public partial class App
{
    internal DictationKeyOptions DictationKey =>
        DictationKeyOptions.From(_settings.DictationKey, _settings.DictationHoldMs, _settings.DictationMinHoldMs);

    /// <summary>The dictation key as settings.json names it (e.g. "RCtrl").</summary>
    internal string DictationKeyName => DictationKeyOptions.KeyName(DictationKey.VirtualKey);

    /// <summary>The key to hold, at once; the thresholds stay as they are.</summary>
    internal Task SetDictationKeyAsync(uint virtualKey)
    {
        if (DictationKey.VirtualKey == virtualKey)
        {
            return Task.CompletedTask;
        }

        _settings = _settings with { DictationKey = DictationKeyOptions.KeyName(virtualKey) };
        SaveSettings();
        return _engine?.SetDictationKeyAsync(DictationKey) ?? Task.CompletedTask;
    }

    /// <summary>Null is Windows' default.</summary>
    internal DictationMicrophone? DictationMicrophone => _settings.DictationMicrophone;

    /// <summary>From the next phrase on.</summary>
    internal void SetDictationMicrophone(DictationMicrophone? microphone)
    {
        if (_settings.DictationMicrophone != microphone)
        {
            _settings = _settings with { DictationMicrophone = microphone };
            SaveSettings();
            _engine?.SetDictationMicrophone(microphone?.Id);
        }
    }

    /// <summary>The connected microphones, as the voice worker sees them; null while dictation is off.</summary>
    internal async Task<IReadOnlyList<MicrophoneInfo>?> ListMicrophonesAsync() =>
        _voice is { } voice ? await voice.ListMicrophonesAsync(CancellationToken.None) : null;

    /// <summary>The words dictation is told to expect (H2.4).</summary>
    internal IReadOnlyList<string> DictationWords => _settings.DictationWords ?? DictationVocabulary.DefaultWords;

    /// <param name="words">Null goes back to the default ones.</param>
    internal void SetDictationWords(IReadOnlyList<string>? words)
    {
        _settings = _settings with { DictationWords = words };
        SaveSettings();
        _engine?.SetDictationWords(words);
        CheckerSettingsChanged();
    }

    /// <summary>V0.2 H4.2: the engine for a PC with NVIDIA: the chosen one, or this PC's default.</summary>
    internal DictationEngine DictationEngine => _dictationSetup?.Engine ?? _settings.DictationEngine ?? DictationEngine.Gpu;

    internal Task SetDictationEngineAsync(DictationEngine engine)
    {
        if (_settings.DictationEngine == engine)
        {
            return Task.CompletedTask;
        }

        _settings = _settings with { DictationEngine = engine };
        SaveSettings();
        return _dictationSetup?.EngineChangedAsync() ?? Task.CompletedTask;
    }
}
