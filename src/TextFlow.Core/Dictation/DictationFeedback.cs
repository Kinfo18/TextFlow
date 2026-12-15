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

    /// <summary>Still recording, but close to the longest phrase kept (<paramref name="reached"/>: at it, so nothing more
    /// is recorded). Stays until the key is released.</summary>
    void Limit(bool reached);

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

/// <summary>
/// One state of the ORB. The orb itself has no text (its motion and tint say listening / writing / done); a notice or
/// an error also opens the island beside it with an icon per kind (never colour alone), a title and what to do.
/// </summary>
public sealed record DictationOrbMessage(DictationOrbKind Kind, string Text, TimeSpan Visible, string Detail = "")
{
    public static DictationOrbMessage Listening { get; } = new(DictationOrbKind.Listening, "Escuchando…", Timeout.InfiniteTimeSpan);

    /// <summary>Hidden after 2 min even if the outcome never comes (a hung worker): 60 s of audio take far less.</summary>
    public static DictationOrbMessage Processing { get; } = new(DictationOrbKind.Processing, "Escribiendo…", TimeSpan.FromMinutes(2));

    /// <summary>On display until the release: there is still time to finish the sentence.</summary>
    public static DictationOrbMessage LimitNear { get; } = new(
        DictationOrbKind.Notice, "Te quedan 10 segundos", Timeout.InfiniteTimeSpan, "Termina la frase y suelta la tecla.");

    public static DictationOrbMessage LimitReached { get; } = new(
        DictationOrbKind.Notice, "Ya no estoy grabando", Timeout.InfiniteTimeSpan, "Llegaste a 1 minuto. Suelta la tecla para escribir el texto.");

    private static readonly TimeSpan Brief = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan NoticeTime = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ErrorTime = TimeSpan.FromSeconds(6);

    /// <summary>Whether the island opens beside the orb.</summary>
    public bool HasIsland => Kind is DictationOrbKind.Notice or DictationOrbKind.Error;

    /// <summary>How a finished phrase is shown; null hides the ORB at once (cancelled, a tap).</summary>
    /// <param name="offered">Whether <see cref="DictationOutcome.OfferedText"/>, if any, really reached the clipboard.</param>
    public static DictationOrbMessage? For(DictationOutcome outcome, bool offered = true)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.OfferedText is not null && !offered)
        {
            return Error("No escribí lo que dictaste", "Tampoco pude copiarlo. Vuelve a dictarlo.");
        }

        if (outcome.Status == DictationStatus.Doubtful)
        {
            return Notice("No te entendí bien", "Revisa el texto: está en el portapapeles.");
        }

        if (outcome.OfferedText is not null)
        {
            return Notice("Lo dejé en el portapapeles", "Pégalo con Ctrl+V donde lo necesites.");
        }

        return outcome.Status switch
        {
            DictationStatus.Inserted when outcome.Truncated =>
                Notice("Escribí solo el primer minuto", "Lo que dijiste después no se grabó."),
            DictationStatus.Inserted => new(DictationOrbKind.Done, "Listo", Brief),
            DictationStatus.Empty => Notice("No oí nada", "Habla mientras mantienes la tecla pulsada."),
            DictationStatus.NotAllowed => Notice("Aquí no se dicta", "Esta app o este campo están excluidos."),
            DictationStatus.NoTarget => Notice("No hay dónde escribir", "Haz clic en un campo de texto y vuelve a intentarlo."),
            DictationStatus.TargetLost => Notice("Cambiaste de campo", "No escribí nada para no equivocarme de sitio."),
            DictationStatus.Failed => Failure(outcome),
            _ => null,
        };
    }

    private static DictationOrbMessage Notice(string title, string detail) => new(DictationOrbKind.Notice, title, NoticeTime, detail);

    private static DictationOrbMessage Error(string title, string detail) => new(DictationOrbKind.Error, title, ErrorTime, detail);

    private static DictationOrbMessage Failure(DictationOutcome outcome) => outcome.Failure switch
    {
        DictationFailure.WorkerUnavailable or DictationFailure.TimedOut =>
            Error("El dictado no responde", "Vuelve a intentarlo en unos segundos."),
        DictationFailure.Insertion => Error("No pude escribir ahí", "Prueba de nuevo o en otro campo."),
        DictationFailure.Voice => outcome.VoiceError switch
        {
            VoiceErrorCode.NoMicrophone or VoiceErrorCode.MicrophoneNotFound =>
                Error("No se encontró un micrófono", "Conecta un micrófono y vuelve a intentarlo."),
            VoiceErrorCode.MicrophoneAccessDenied =>
                Error("Windows bloquea el micrófono", "Permítelo en Configuración › Privacidad › Micrófono."),
            VoiceErrorCode.MicrophoneLost => Error("Se perdió el micrófono", "Comprueba que siga conectado."),
            VoiceErrorCode.NoGpu => Error("Falta una GPU NVIDIA", "El dictado necesita una tarjeta NVIDIA compatible."),
            VoiceErrorCode.ModelNotFound or VoiceErrorCode.ModelLoadFailed =>
                Error("Falta el modelo de voz", "Vuelve a descargarlo para poder dictar."),
            _ => Error("No se pudo dictar", "Vuelve a intentarlo."),
        },
        _ => Error("No se pudo dictar", "Vuelve a intentarlo."),
    };
}
