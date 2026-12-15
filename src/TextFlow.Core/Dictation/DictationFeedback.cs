using TextFlow.Contracts.Voice;

namespace TextFlow.Core.Dictation;

/// <summary>
/// What the user sees and hears of a dictation (V0.2 H3): the ORB and the "speak now" cue. Driven by
/// <see cref="DictationController"/>, in order, from any thread; implementations hand the work to their UI thread.
/// </summary>
public interface IDictationFeedback
{
    /// <summary>The microphone is open and the key has been held long enough not to be a shortcut: speak now.</summary>
    void Listening();

    /// <summary>Released: transcribing and inserting.</summary>
    void Processing();

    /// <summary>The phrase on display ended; show how for a moment (<see cref="DictationOrbMessage.For"/>).</summary>
    void Finished(DictationOutcome outcome);

    /// <summary>Cancelled, discarded or never really started: hide at once.</summary>
    void Hide();
}

public enum DictationOrbKind
{
    Listening,
    Processing,
    Done,

    /// <summary>Nothing went wrong, but nothing was typed (silence, text offered, not allowed here).</summary>
    Notice,
    Error,
}

/// <summary>One state of the ORB: an icon per kind (never colour alone), a short text, and how long a result stays.</summary>
public sealed record DictationOrbMessage(DictationOrbKind Kind, string Text, TimeSpan Visible)
{
    public static DictationOrbMessage Listening { get; } = new(DictationOrbKind.Listening, "Escuchando…", Timeout.InfiniteTimeSpan);

    /// <summary>Hidden after 2 min even if the outcome never comes (a hung worker): 60 s of audio take far less.</summary>
    public static DictationOrbMessage Processing { get; } = new(DictationOrbKind.Processing, "Escribiendo…", TimeSpan.FromMinutes(2));

    private static readonly TimeSpan Brief = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan Read = TimeSpan.FromSeconds(2.5);

    /// <summary>How a finished phrase is shown; null hides the ORB at once (cancelled, a tap).</summary>
    public static DictationOrbMessage? For(DictationOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.OfferedText is not null)
        {
            return new(DictationOrbKind.Notice, "Está en el portapapeles", Read);
        }

        return outcome.Status switch
        {
            DictationStatus.Inserted => new(DictationOrbKind.Done, "Listo", Brief),
            DictationStatus.Empty => new(DictationOrbKind.Notice, "No oí nada", Read),
            DictationStatus.NotAllowed => new(DictationOrbKind.Notice, "Aquí no se dicta", Read),
            DictationStatus.NoTarget => new(DictationOrbKind.Notice, "No hay dónde escribir", Read),
            DictationStatus.TargetLost => new(DictationOrbKind.Notice, "Cambiaste de campo", Read),
            DictationStatus.Failed => new(DictationOrbKind.Error, FailureText(outcome), Read),
            _ => null,
        };
    }

    private static string FailureText(DictationOutcome outcome) => outcome.Failure switch
    {
        DictationFailure.WorkerUnavailable or DictationFailure.TimedOut => "El dictado no responde",
        DictationFailure.Insertion => "No pude escribir ahí",
        DictationFailure.Voice => outcome.VoiceError switch
        {
            VoiceErrorCode.NoMicrophone or VoiceErrorCode.MicrophoneNotFound => "No encuentro el micrófono",
            VoiceErrorCode.MicrophoneAccessDenied => "Windows bloquea el micrófono",
            VoiceErrorCode.MicrophoneLost => "Se perdió el micrófono",
            VoiceErrorCode.NoGpu => "Falta una GPU NVIDIA",
            VoiceErrorCode.ModelNotFound or VoiceErrorCode.ModelLoadFailed => "Falta el modelo de voz",
            _ => "No se pudo dictar",
        },
        _ => "No se pudo dictar",
    };
}
