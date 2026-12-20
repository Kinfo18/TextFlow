using TextFlow.Contracts.Voice;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>Loads the speech model (<see cref="SpeechEngines"/> in the worker, fakes in tests).</summary>
internal interface ISpeechModels
{
    /// <summary>Reads the model into memory and warms it up. Slow (0.5–3 s): never called on the pipe loop.</summary>
    /// <exception cref="SpeechModelException">Missing file, unreadable model, no GPU.</exception>
    ILoadedSpeechModel Load(LoadModelRequest request);
}

/// <summary>A model ready to transcribe.</summary>
internal interface ILoadedSpeechModel : IDisposable
{
    /// <summary>The engine in use, one of <see cref="VoiceRuntimes"/>.</summary>
    string Runtime { get; }

    double LoadMs { get; }

    double WarmupMs { get; }

    /// <summary>Why the GPU was given up before loading this model on the CPU (V0.2 H4.2); null otherwise.</summary>
    VoiceErrorCode? GpuFailure => null;

    /// <summary>
    /// A moment of work on silence, so a GPU that slowed down between phrases is fast by the time the phrase ends. Same
    /// rules as <see cref="TranscribeAsync"/>: one call at a time, never on the pipe loop.
    /// </summary>
    /// <returns>False when this engine has nothing to wake.</returns>
    Task<bool> KeepAwakeAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>
    /// Spanish speech to text (V0.2 H2.1). One call at a time: the worker serializes them. Slow (~0.4 s warm): never
    /// called on the pipe loop.
    /// </summary>
    /// <param name="samples">16 kHz mono, −1…1. The caller zeroes it afterwards.</param>
    /// <param name="prompt">Vocabulary hint, or null.</param>
    Task<HeardSpeech> TranscribeAsync(float[] samples, string? prompt, CancellationToken cancellationToken);
}

/// <param name="Text">What was said, trimmed; empty when nobody spoke or nothing was understood. User content.</param>
internal sealed record HeardSpeech(string Text, TranscriptionQuality Quality);

internal sealed class SpeechModelException : Exception
{
    public SpeechModelException()
    {
    }

    public SpeechModelException(VoiceErrorCode code, Exception? innerException = null)
        : base($"Speech model error: {code}.", innerException)
    {
        Code = code;
    }

    public SpeechModelException(string message)
        : base(message)
    {
    }

    public SpeechModelException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public VoiceErrorCode Code { get; } = VoiceErrorCode.ModelLoadFailed;
}
