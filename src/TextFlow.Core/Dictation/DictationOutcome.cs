using TextFlow.Contracts.Insertion;
using TextFlow.Contracts.Targeting;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;

namespace TextFlow.Core.Dictation;

public enum DictationState
{
    Idle,

    /// <summary>The microphone is open (the key is held).</summary>
    Listening,

    /// <summary>Released: transcribing and inserting. A new phrase may already be listening.</summary>
    Processing,
}

public enum DictationStatus
{
    /// <summary>The text reached the captured field.</summary>
    Inserted,

    /// <summary>Whisper heard nothing worth inserting.</summary>
    Empty,

    /// <summary>Another key, Esc, or the app stopped it: nothing inserted.</summary>
    Cancelled,

    /// <summary>Released too soon to be speech (a tap): nothing inserted.</summary>
    Discarded,

    /// <summary>Nothing usable had the focus when the key went down: nothing recorded.</summary>
    NoTarget,

    /// <summary>
    /// The field captured when the key went down may not be dictated into (password field, excluded app, elevated
    /// window): nothing recorded.
    /// </summary>
    NotAllowed,

    /// <summary>
    /// The captured field is gone or no longer has the focus: the text was not typed anywhere else (spec §8) and is
    /// handed back in <see cref="DictationOutcome.OfferedText"/> to offer it (H2.3).
    /// </summary>
    TargetLost,

    /// <summary>
    /// Whisper probably did not understand (<see cref="DictationOutcome.Doubt"/>): not typed, handed back in
    /// <see cref="DictationOutcome.OfferedText"/> (H4.1).
    /// </summary>
    Doubtful,

    Failed,
}

public enum DictationFailure
{
    None,

    /// <summary>The voice worker is not running, or went away mid-phrase.</summary>
    WorkerUnavailable,

    /// <summary>The worker did not answer in time (it is killed and restarted).</summary>
    TimedOut,

    /// <summary>The worker refused: see <see cref="DictationOutcome.VoiceError"/> (no microphone, no GPU…).</summary>
    Voice,

    /// <summary>The insertion failed: see <see cref="DictationOutcome.Insertion"/>.</summary>
    Insertion,

    Unknown,
}

/// <summary>How one dictation ended. Only <see cref="OfferedText"/> carries user content.</summary>
/// <param name="Target">The field captured when the key went down; null for <see cref="DictationStatus.NoTarget"/>.</param>
/// <param name="OfferedText">The transcribed text when it could not be inserted (<see cref="DictationStatus.TargetLost"/>)
/// or should not be without a look (<see cref="DictationStatus.Doubtful"/>); otherwise null. User content: never log it.</param>
/// <param name="AudioMs">Audio transcribed; 0 when it never got that far.</param>
/// <param name="DecodeMs">Whisper's time, without waiting for the model.</param>
/// <param name="InsertMs">Time to put the text in the field, waiting for its turn included; null when it was not tried.</param>
/// <param name="TotalMs">From the key release to the end; 0 when it ended before the release.</param>
/// <param name="Doubt">Why the text was not trusted; <see cref="DictationDoubt.None"/> otherwise.</param>
/// <param name="Hearing">How well it was heard; null when it never got that far.</param>
/// <param name="Truncated">Held past the longest phrase kept: what was said after it was not recorded.</param>
public sealed record DictationOutcome(
    DictationStatus Status,
    ActiveTarget? Target,
    DictationFailure Failure = DictationFailure.None,
    VoiceErrorCode? VoiceError = null,
    InsertionStatus? Insertion = null,
    string? OfferedText = null,
    double AudioMs = 0,
    double DecodeMs = 0,
    double TotalMs = 0,
    DictationDoubt Doubt = DictationDoubt.None,
    DictationHearing? Hearing = null,
    bool Truncated = false,
    double? InsertMs = null);

/// <summary>How well a phrase was heard (V0.2 H4.1), to tell from the log why a dictation came out wrong. Numbers only.</summary>
/// <param name="PeakLevel">Loudest sample, 0–1: near 0 means the microphone barely heard anything.</param>
/// <param name="Words">Words transcribed; with <paramref name="SpeechMs"/> it gives the speaking rate.</param>
/// <param name="Confidence">See <see cref="TranscriptionQuality"/>, as <paramref name="SpeechMs"/>.</param>
public sealed record DictationHearing(double PeakLevel, int Words, double? Confidence, double? SpeechMs);

/// <summary>One dictation ended (V0.2 H2.1). Content-free: never the text.</summary>
public sealed record DictationFinished(
    DateTimeOffset At,
    [property: SafeToLog] string TargetProcess,
    DictationStatus Status,
    DictationFailure Failure,
    VoiceErrorCode? VoiceError,
    InsertionStatus? Insertion,
    double AudioMs,
    double DecodeMs,
    double TotalMs,
    DictationDoubt Doubt = DictationDoubt.None,
    double? PeakLevel = null,
    int? Words = null,
    double? Confidence = null,
    double? SpeechMs = null,
    bool Truncated = false,
    [property: SafeToLog] string? Runtime = null,
    double? InsertMs = null) : DiagnosticEvent(At);

/// <summary>A dictation that could not be inserted was handed to the user (V0.2 H2.3). Content-free.</summary>
/// <param name="Shown">False when the template fields window was busy and the text could not be offered.</param>
public sealed record DictationTextOffered(DateTimeOffset At, [property: SafeToLog] string TargetProcess, bool Shown) : DiagnosticEvent(At);
