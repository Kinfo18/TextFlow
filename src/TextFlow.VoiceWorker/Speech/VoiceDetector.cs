using Whisper.net;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>
/// Finds speech in a recording with whisper.cpp's Silero VAD (V0.2 H4.1), on the CPU: ~10 ms per phrase. Whisper needs
/// it because it always answers something: over 71 recordings without speech it invented text in all 71, with high
/// confidence. It only says whether somebody spoke: cutting the silences at the ends was tried and made whisper worse
/// (2.4 → 3.8 % WER in a quiet room) without being faster. Create it after the speech model, which picks the native runtime.
/// </summary>
internal sealed class VoiceDetector : IDisposable
{
    /// <summary>Below Silero's usual 0.5: missing real speech is worse than asking whisper in vain.</summary>
    private const float Threshold = 0.35f;

    private static readonly TimeSpan MinSpeech = TimeSpan.FromMilliseconds(100);

    private readonly WhisperVadFactory _factory;
    private readonly WhisperVadProcessor _processor;

    private VoiceDetector(WhisperVadFactory factory, WhisperVadProcessor processor)
    {
        _factory = factory;
        _processor = processor;
    }

    /// <summary>Shipped next to the worker (see the project file).</summary>
    public static string ModelPath => Path.Combine(AppContext.BaseDirectory, "speech", "ggml-silero-v5.1.2.bin");

    /// <summary>Null when the detector cannot be loaded: dictation goes on without it, and the log shows no SpeechMs.</summary>
    public static VoiceDetector? TryCreate()
    {
        WhisperVadFactory? factory = null;
        try
        {
            factory = WhisperVadFactory.FromPath(ModelPath);
            var processor = factory.CreateBuilder()
                .WithThreshold(Threshold)
                .WithMinSpeechDuration(MinSpeech)
                .WithUseGpu(false)
                .Build();
            return new VoiceDetector(factory, processor);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            factory?.Dispose();
            return null;
        }
    }

    /// <summary>How much speech there is; 0 when nobody spoke, null when the detector failed (whisper then decides alone).</summary>
    public double? SpeechMs(float[] samples)
    {
        try
        {
            return _processor.DetectSpeech(samples).Sum(s => (s.End - s.Start).TotalMilliseconds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _processor.Dispose();
        _factory.Dispose();
    }
}
