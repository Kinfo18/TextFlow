using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Tests.Diagnostics;

/// <summary>Diagnóstico › Dictado (V0.2 H5.2).</summary>
public sealed class DictationSummaryTests
{
    private const int WindowsShutdown = VoiceWorkerExited.EndedByWindowsCode;
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(-5));

    private static DictationFinished Phrase(
        double totalMs, DictationStatus status = DictationStatus.Inserted, double? peak = 0.1, int? words = 5,
        string? runtime = VoiceRuntimes.ParakeetCpu) =>
        new(T0, "chrome.exe", status, DictationFailure.None, VoiceError: null, Insertion: null, AudioMs: 2000, DecodeMs: 300, totalMs,
            PeakLevel: peak, Words: words, Runtime: runtime);

    private static VoiceWorkerExited Exit(VoiceWorkerExitReason reason, int? code = -1) => new(T0, reason, code, UptimeSeconds: 10);

    [Fact]
    public void NoEvents_GiveAnEmptySummary()
    {
        var summary = DictationSummary.From([]);

        Assert.Equal((0, 0, 0, 0), (summary.Phrases, summary.Inserted, summary.ColdStarts, summary.VoiceFaults));
        Assert.Null(summary.MedianMs);
        Assert.Null(summary.LoadMs);
        Assert.Empty(summary.Runtimes);
    }

    [Fact]
    public void Phrases_AreCountedByHowTheyEnded_WithoutTapsOrCancelledOnes()
    {
        var summary = DictationSummary.From(
        [
            Phrase(900),
            Phrase(1100),
            Phrase(50, DictationStatus.Failed, runtime: null),
            Phrase(0, DictationStatus.Discarded, runtime: null),
            Phrase(0, DictationStatus.Cancelled, runtime: null),
        ]);

        Assert.Equal((3, 2), (summary.Phrases, summary.Inserted));
        Assert.Equal((DictationStatus.Failed, 1), Assert.Single(summary.NotInserted.Select(n => (n.Key, n.Value))));
        Assert.Equal((VoiceRuntimes.ParakeetCpu, 2), Assert.Single(summary.Runtimes.Select(r => (r.Key, r.Value))));
    }

    [Fact]
    public void Waits_CountInsertedPhrasesOnly()
    {
        var summary = DictationSummary.From([Phrase(800), Phrase(1000), Phrase(1800), Phrase(9000, DictationStatus.Empty)]);

        Assert.Equal(1000, summary.MedianMs);
        Assert.Equal(1800, summary.P95Ms);
    }

    [Fact]
    public void TooQuiet_IsAnEmptyPhraseWithWordsUnderTheSilenceLevel()
    {
        var summary = DictationSummary.From(
        [
            Phrase(4600, DictationStatus.Empty, peak: 0.006, words: 2),
            Phrase(500, DictationStatus.Empty, peak: 0.002, words: 0),
            Phrase(500, DictationStatus.Empty, peak: null, words: null),
        ]);

        Assert.Equal(3, summary.NotInserted[DictationStatus.Empty]);
        Assert.Equal(1, summary.TooQuiet);
    }

    [Fact]
    public void ColdStarts_AreModelLoads()
    {
        var summary = DictationSummary.From(
        [
            new VoiceModelLoaded(T0, VoiceRuntimes.Cuda12, LoadMs: 1200, WarmupMs: 100),
            new VoiceModelLoaded(T0, VoiceRuntimes.Cuda12, LoadMs: 3000, WarmupMs: 100),
        ]);

        Assert.Equal((2, 2100d), (summary.ColdStarts, summary.LoadMs!.Value));
    }

    [Fact]
    public void VoiceFaults_AreCrashesAndFailedLoads_NotWhatTextFlowOrWindowsEnded()
    {
        var summary = DictationSummary.From(
        [
            new VoiceModelLoadFailed(T0, VoiceErrorCode.Unknown, TimedOut: false),
            Exit(VoiceWorkerExitReason.ModelFailed),
            Exit(VoiceWorkerExitReason.Crashed),
            Exit(VoiceWorkerExitReason.Crashed, WindowsShutdown), // as logged up to v0.1.12
            Exit(VoiceWorkerExitReason.EndedByWindows, WindowsShutdown),
            Exit(VoiceWorkerExitReason.ModelIdle, 0),
            Exit(VoiceWorkerExitReason.Resumed, 0),
            Exit(VoiceWorkerExitReason.Stopped, 0),
        ]);

        Assert.Equal(2, summary.VoiceFaults);
    }
}
