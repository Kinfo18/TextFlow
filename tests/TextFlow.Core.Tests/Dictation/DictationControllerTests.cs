using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Core.Input;
using TextFlow.Core.Tests.Engine;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>V0.2 H2.2: the dictation key, as the hook reports it, drives the dictation session.</summary>
public sealed class DictationControllerTests : IDisposable
{
    private static readonly DictationKeyEvent Started = new(DictationKeyEdge.Started, CaptureAllowed: true);
    private static readonly DictationKeyEvent StartedWhereCaptureIsOff = new(DictationKeyEdge.Started, CaptureAllowed: false);
    private static readonly DictationKeyEvent Stopped = new(DictationKeyEdge.Stopped);
    private static readonly DictationKeyEvent Cancelled = new(DictationKeyEdge.Cancelled);
    private static readonly DictationKeyEvent Discarded = new(DictationKeyEdge.Discarded);
    private static readonly DictationKeyEvent Escape = new(DictationKeyEdge.Escape);
    private static readonly DictationKeyEvent Reset = new(DictationKeyEdge.Reset);

    private readonly FakePhrases _phrases = new();
    private readonly ListSink _sink = new();
    private readonly FakeTimeProvider _time = new();
    private readonly DictationController _controller;

    public DictationControllerTests()
    {
        _controller = new DictationController(_phrases, _sink, _time);
    }

    public void Dispose() => _controller.Dispose();

    [Fact]
    public void HoldThenRelease_BeginsThenEnds()
    {
        _controller.Handle(Started);
        _controller.Handle(Stopped);

        Assert.Equal(["begin", "end"], _phrases.Calls);
    }

    [Fact]
    public void Tap_IsDiscarded()
    {
        _controller.Handle(Started);
        _controller.Handle(Discarded);

        Assert.Equal(["begin", "discard"], _phrases.Calls);
    }

    [Fact]
    public void OtherKeyWhileHolding_Cancels()
    {
        _controller.Handle(Started);
        _controller.Handle(Cancelled);
        _controller.Handle(Stopped); // never comes after a cancel, but must not end anything if it did

        Assert.Equal(["begin", "cancel"], _phrases.Calls);
    }

    /// <summary>Paused, an excluded app, a password field: capture is off and the microphone never opens.</summary>
    [Fact]
    public void WhereCaptureIsOff_NothingRecords_AndTheReleaseIsIgnored()
    {
        _controller.Handle(StartedWhereCaptureIsOff);
        _controller.Handle(Stopped);
        _controller.Handle(StartedWhereCaptureIsOff);
        _controller.Handle(Discarded);
        _controller.Handle(StartedWhereCaptureIsOff);
        _controller.Handle(Cancelled);

        Assert.Empty(_phrases.Calls);
    }

    [Fact]
    public void Escape_WhileTranscribing_CancelsThePhrase()
    {
        _controller.Handle(Started);
        _controller.Handle(Stopped);
        _phrases.State = DictationState.Processing;

        _controller.Handle(Escape);

        Assert.Equal(["begin", "end", "cancel"], _phrases.Calls);
    }

    /// <summary>The hook was reinstalled mid-phrase: the key-up may never come, so the phrase is dropped now.</summary>
    [Fact]
    public void DetectorReset_WhileHolding_Cancels_AndALateReleaseIsIgnored()
    {
        _controller.Handle(Started);
        _controller.Handle(Reset);
        _controller.Handle(Stopped);

        Assert.Equal(["begin", "cancel"], _phrases.Calls);
    }

    [Fact]
    public void DetectorReset_WhenNotHolding_DoesNothing()
    {
        _controller.Handle(Reset);

        Assert.Empty(_phrases.Calls);
    }

    /// <summary>Pause or shutdown mid-phrase: the microphone closes and the release that follows does nothing.</summary>
    [Fact]
    public async Task CancelAll_DropsThePhrase_AndTheReleaseIsIgnored()
    {
        _controller.Handle(Started);

        await _controller.CancelAllAsync(TimeSpan.FromSeconds(5));
        _controller.Handle(Stopped);

        Assert.Equal(["begin", "cancel"], _phrases.Calls);
    }

    [Fact]
    public async Task CancelAll_GivesUpOnAStuckWorker()
    {
        _phrases.Hang = true;

        await _controller.CancelAllAsync(TimeSpan.FromMilliseconds(20)).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["cancel"], _phrases.Calls);
        Assert.Empty(_sink.Events);
    }

    [Fact]
    public void Escape_WhenIdle_DoesNothing()
    {
        _controller.Handle(Escape);

        Assert.Empty(_phrases.Calls);
    }

    /// <summary>A key-up the hook missed (it was reinstalled meanwhile) must not keep the microphone open forever.</summary>
    [Fact]
    public void HoldLongerThanTheWorkerKeeps_EndsThePhrase_AndTheLateReleaseIsIgnored()
    {
        _controller.Handle(Started);

        _time.Advance(DictationController.MaxListening - TimeSpan.FromMilliseconds(1));
        Assert.Equal(["begin"], _phrases.Calls);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(["begin", "end"], _phrases.Calls);

        _controller.Handle(Stopped);
        Assert.Equal(["begin", "end"], _phrases.Calls);
    }

    [Fact]
    public void ReleasedBeforeTheLimit_TheLimitTimerDoesNothingLater()
    {
        _controller.Handle(Started);
        _controller.Handle(Stopped);
        _controller.Handle(Started);

        _time.Advance(DictationController.MaxListening - TimeSpan.FromSeconds(1));

        Assert.Equal(["begin", "end", "begin"], _phrases.Calls);
    }

    [Fact]
    public void SessionFault_IsLoggedByTypeOnly_AndTheNextPhraseStillWorks()
    {
        _phrases.Throw = new InvalidOperationException("secret text");

        _controller.Handle(Started);
        _phrases.Throw = null;
        _controller.Handle(Stopped);
        _controller.Handle(Started);

        Assert.Equal(["begin", "end", "begin"], _phrases.Calls);
        var fault = Assert.IsType<EngineFault>(Assert.Single(_sink.Events));
        Assert.Equal(nameof(InvalidOperationException), fault.ExceptionType);
    }

    [Fact]
    public async Task RunAsync_HandlesKeysInOrder_UntilCancelled()
    {
        var keys = Channel.CreateUnbounded<DictationKeyEvent>();
        using var stop = new CancellationTokenSource();
        var run = _controller.RunAsync(keys.Reader, stop.Token);

        keys.Writer.TryWrite(Started);
        keys.Writer.TryWrite(Stopped);
        keys.Writer.Complete();
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["begin", "end"], _phrases.Calls);
    }

    private sealed class FakePhrases : IDictationPhrases
    {
        public List<string> Calls { get; } = [];

        public DictationState State { get; set; } = DictationState.Idle;

        public Exception? Throw { get; set; }

        public bool Hang { get; set; }

        public Task<bool> BeginAsync() => Record("begin", true);

        public Task<DictationOutcome?> EndAsync() => Record<DictationOutcome?>("end", null);

        public Task CancelAsync() => Hang ? RecordHang("cancel") : Record("cancel", true);

        private Task RecordHang(string call)
        {
            Calls.Add(call);
            return new TaskCompletionSource().Task;
        }

        public Task DiscardAsync() => Record("discard", true);

        private Task<T> Record<T>(string call, T result)
        {
            Calls.Add(call);
            return Throw is { } error ? Task.FromException<T>(error) : Task.FromResult(result);
        }
    }
}
