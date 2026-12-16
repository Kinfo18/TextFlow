using Microsoft.Extensions.Time.Testing;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Tests.Engine;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Tests.Voice;

/// <summary>The next dictation works after a suspend, a lost GPU or a worker that gave up (V0.2 H5.1).</summary>
public sealed class VoiceRecoveryTests : IAsyncDisposable
{
    private static readonly VoiceModelFiles Files = new(@"C:\data\models\turbo.bin", @"C:\data\voz\cuda12-1");

    private readonly FakeTimeProvider _time = new();
    private readonly FakeLauncher _launcher = new();
    private readonly ListSink _sink = new();
    private readonly VoiceWorkerSupervisor _supervisor;

    public VoiceRecoveryTests()
    {
        _supervisor = new VoiceWorkerSupervisor(
            _launcher, _sink, _time, new VoiceWorkerOptions { HeartbeatInterval = TimeSpan.FromDays(1) });
    }

    public async ValueTask DisposeAsync() => await _supervisor.DisposeAsync();

    [Theory]
    [InlineData(VoiceErrorCode.Unknown)]
    [InlineData(VoiceErrorCode.ModelNotLoaded)]
    public async Task FailedTranscription_ReplacesTheWorker_AndTheNextDictationWorks(VoiceErrorCode code)
    {
        _launcher.Enqueue(new WorkerScript(TranscribeError: code));
        await StartAsync();
        var broken = _launcher.Last;

        var error = await Assert.ThrowsAsync<VoiceRequestException>(DictateAsync);
        var text = await DictateAsync(); // right away: it waits for the fresh worker, no clock needed

        Assert.Equal(code, error.Code);
        Assert.Equal("hola", text);
        Assert.True(broken.Killed);
        Assert.Equal(VoiceWorkerExitReason.ModelFailed, Assert.Single(_sink.Events.OfType<VoiceWorkerExited>()).Reason);
    }

    [Fact]
    public async Task FailedTranscription_WhileTheNextPhraseIsSpoken_WaitsForThatPhrase()
    {
        await StartAsync();
        await _supervisor.EnsureModelAsync(Files, CancellationToken.None);
        await _supervisor.StartCaptureAsync(null, CancellationToken.None);
        var first = await _supervisor.StopCaptureAsync(keepAudio: true, CancellationToken.None);
        await _supervisor.StartCaptureAsync(null, CancellationToken.None); // the second phrase
        var worker = _launcher.Last;

        worker.Script = new WorkerScript(TranscribeError: VoiceErrorCode.Unknown);
        await Assert.ThrowsAsync<VoiceRequestException>(() => _supervisor.TranscribeAsync(first.Id, null, CancellationToken.None));
        worker.Script = new WorkerScript();
        var second = await _supervisor.StopCaptureAsync(keepAudio: true, CancellationToken.None);
        var reply = await _supervisor.TranscribeAsync(second.Id, null, CancellationToken.None);

        Assert.Equal("hola", reply.Text);
        Assert.Equal(2, worker.Transcriptions);
        await ReadyAsync(launches: 2);
        Assert.Equal(VoiceWorkerExitReason.ModelFailed, Assert.Single(_sink.Events.OfType<VoiceWorkerExited>()).Reason);
    }

    [Fact]
    public async Task ManyFailedTranscriptions_NeverFault()
    {
        _launcher.DefaultScript = new WorkerScript(TranscribeError: VoiceErrorCode.Unknown);
        await StartAsync();

        for (var i = 0; i < 7; i++)
        {
            await Assert.ThrowsAsync<VoiceRequestException>(DictateAsync);
        }

        Assert.Empty(_sink.Events.OfType<VoiceWorkerFaulted>());
    }

    [Fact]
    public async Task Resume_WithTheModelLoaded_ReplacesTheWorker_AndTheNextDictationWorks()
    {
        await StartAsync();
        await DictateAsync();

        _supervisor.NotifyResumed();
        var text = await DictateAsync();

        Assert.Equal("hola", text);
        Assert.Equal(2, _launcher.Workers.Count);
        Assert.Equal(1, _launcher.Last.ModelLoads);
        Assert.Equal(VoiceWorkerExitReason.Resumed, Assert.Single(_sink.Events.OfType<VoiceWorkerExited>()).Reason);
    }

    [Fact]
    public async Task Resume_WithoutAModel_KeepsTheWorker()
    {
        await StartAsync();

        _supervisor.NotifyResumed();
        await _supervisor.PingAsync(CancellationToken.None);

        Assert.Single(_launcher.Workers);
    }

    [Fact]
    public async Task Resume_DuringADictation_WaitsForItToEnd()
    {
        await StartAsync();
        await _supervisor.EnsureModelAsync(Files, CancellationToken.None);
        await _supervisor.StartCaptureAsync(null, CancellationToken.None);
        var first = _launcher.Last;

        _supervisor.NotifyResumed(); // speaking
        var stopped = await _supervisor.StopCaptureAsync(keepAudio: true, CancellationToken.None);
        _supervisor.NotifyResumed(); // audio kept, not transcribed yet
        var reply = await _supervisor.TranscribeAsync(stopped.Id, null, CancellationToken.None);

        Assert.Equal("hola", reply.Text);
        Assert.Equal(1, first.Transcriptions);
        await ReadyAsync(launches: 2);
        Assert.True(first.Killed);
    }

    [Fact]
    public async Task Resume_DuringACancelledDictation_ReplacesTheWorkerWhenTheMicrophoneCloses()
    {
        await StartAsync();
        await _supervisor.EnsureModelAsync(Files, CancellationToken.None);
        await _supervisor.StartCaptureAsync(null, CancellationToken.None);

        _supervisor.NotifyResumed();
        Assert.False(_launcher.Last.Killed);
        await _supervisor.StopCaptureAsync(keepAudio: false, CancellationToken.None);

        await ReadyAsync(launches: 2);
    }

    [Fact]
    public async Task Resume_WhileFaulted_StartsAgain()
    {
        await FaultAsync();

        _supervisor.NotifyResumed();

        await ReadyAsync(launches: 1);
    }

    [Fact]
    public async Task Resume_WhileStopped_DoesNotStartAnything()
    {
        _supervisor.NotifyResumed();
        await StartAsync();
        await _supervisor.StopAsync();

        _supervisor.NotifyResumed();

        await Task.Delay(50);
        Assert.Equal(VoiceWorkerState.Stopped, _supervisor.State);
        Assert.Equal(1, _launcher.Attempts);
    }

    [Fact]
    public async Task DictatingWhileFaulted_TriesAgain()
    {
        await FaultAsync();

        Assert.Equal("hola", await DictateAsync());
    }

    private async Task<string> DictateAsync()
    {
        await _supervisor.EnsureModelAsync(Files, CancellationToken.None);
        await _supervisor.StartCaptureAsync(null, CancellationToken.None);
        var stopped = await _supervisor.StopCaptureAsync(keepAudio: true, CancellationToken.None);
        return (await _supervisor.TranscribeAsync(stopped.Id, null, CancellationToken.None)).Text;
    }

    private async Task StartAsync()
    {
        _supervisor.Start();
        await ReadyAsync(launches: 1);
    }

    private async Task FaultAsync()
    {
        _launcher.FailNext(5);
        _supervisor.Start();
        for (var i = 0; i < 600 && _supervisor.State != VoiceWorkerState.Faulted; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(2);
        }

        Assert.Equal(VoiceWorkerState.Faulted, _supervisor.State);
    }

    private async Task ReadyAsync(int launches) =>
        await Eventually.TrueAsync(
            () => _launcher.Workers.Count == launches && _supervisor.State == VoiceWorkerState.Ready,
            $"worker {launches} is ready");
}
