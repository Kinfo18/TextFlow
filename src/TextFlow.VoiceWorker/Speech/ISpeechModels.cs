using TextFlow.Contracts.Voice;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>Loads the speech model (Whisper.net in the worker, fakes in tests).</summary>
internal interface ISpeechModels
{
    /// <summary>Reads the model into memory and warms it up. Slow (0.5–3 s): never called on the pipe loop.</summary>
    /// <exception cref="SpeechModelException">Missing file, unreadable model, no GPU.</exception>
    ILoadedSpeechModel Load(string modelPath, string? gpuPackPath);
}

/// <summary>A model ready to transcribe.</summary>
internal interface ILoadedSpeechModel : IDisposable
{
    /// <summary>The native runtime in use (<c>Cuda12</c>).</summary>
    string Runtime { get; }

    double LoadMs { get; }

    double WarmupMs { get; }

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
