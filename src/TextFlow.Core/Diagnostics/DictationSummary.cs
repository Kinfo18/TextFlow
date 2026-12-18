using TextFlow.Core.Dictation;
using TextFlow.Core.Voice;
using static TextFlow.Core.Diagnostics.SummaryMath;

namespace TextFlow.Core.Diagnostics;

/// <summary>Dictation in one day of <see cref="DiagnosticEvent"/>s, for Diagnóstico (V0.2 H5.2). Content-free.</summary>
/// <param name="Phrases">Phrases dictated, whatever came of them; cancelled ones and taps of the key are not.</param>
/// <param name="NotInserted">By status, without <see cref="DictationStatus.Inserted"/>, cancelled ones or taps.</param>
/// <param name="TooQuiet">Of the empty ones, those with words heard but too low to trust: a microphone to turn up.</param>
/// <param name="MedianMs">Of the inserted ones, from the key release to the text being in.</param>
/// <param name="Runtimes">Phrases by engine, one of <see cref="VoiceRuntimes"/>.</param>
/// <param name="ColdStarts">Times the model was loaded: the dictation that asked for it waited.</param>
/// <param name="LoadMs">How long those loads took (median).</param>
/// <param name="VoiceFaults">Failed model loads, and voice worker exits that TextFlow or Windows did not ask for.</param>
public sealed record DictationSummary(
    int Phrases,
    int Inserted,
    IReadOnlyDictionary<DictationStatus, int> NotInserted,
    int TooQuiet,
    double? MedianMs,
    double? P95Ms,
    IReadOnlyDictionary<string, int> Runtimes,
    int ColdStarts,
    double? LoadMs,
    int VoiceFaults)
{
    /// <summary>The exit code of a process ended because Windows is shutting down or the user signs out.</summary>
    private const int EndedByWindows = 0x40010004;

    public static DictationSummary From(IEnumerable<DiagnosticEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var all = events.ToArray();
        var phrases = all.OfType<DictationFinished>()
            .Where(d => d.Status is not (DictationStatus.Cancelled or DictationStatus.Discarded))
            .ToArray();
        var waits = phrases.Where(d => d.Status == DictationStatus.Inserted).Select(d => d.TotalMs).Order().ToArray();
        var loads = all.OfType<VoiceModelLoaded>().Select(load => load.LoadMs).Order().ToArray();

        return new DictationSummary(
            phrases.Length,
            waits.Length,
            CountBy(phrases.Where(d => d.Status != DictationStatus.Inserted), d => d.Status),
            phrases.Count(d => d is { Status: DictationStatus.Empty, Words: > 0, PeakLevel: < DictationSession.SilencePeakLevel }),
            Median(waits),
            Percentile(waits, 0.95),
            CountBy(phrases.Where(d => d.Runtime is not null), d => d.Runtime!),
            loads.Length,
            Median(loads),
            all.OfType<VoiceModelLoadFailed>().Count() + all.OfType<VoiceWorkerExited>().Count(IsFault));
    }

    /// <summary>A worker replaced as ModelFailed already shows as a failed load or a failed phrase.</summary>
    private static bool IsFault(VoiceWorkerExited exit) =>
        exit.ExitCode != EndedByWindows
        && exit.Reason is not (VoiceWorkerExitReason.Stopped or VoiceWorkerExitReason.ModelIdle
            or VoiceWorkerExitReason.ModelFailed or VoiceWorkerExitReason.Resumed);
}
