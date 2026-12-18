using System.Threading.Channels;
using TextFlow.Core.Dictation;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>The live level of the orb (V0.2 H3.2).</summary>
public sealed class CaptureLevelMeterTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly Channel<float?> _shown = Channel.CreateUnbounded<float?>();

    private async Task<float?> NextAsync() => await _shown.Reader.ReadAsync().AsTask().WaitAsync(Patience);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.006, 0)] // the quiet microphone of the PC without GPU
    [InlineData(0.01, 0)]
    [InlineData(0.0562, 0.5)]
    [InlineData(0.32, 1)]
    [InlineData(1, 1)]
    public void Motion_IsLogarithmic_AndSilenceIsStill(double peak, double expected)
    {
        Assert.Equal(expected, CaptureLevelMeter.ToMotion(peak), 0.01);
    }

    [Fact]
    public async Task Started_KeepsShowingTheLevel()
    {
        var peaks = new Queue<double>([0, 1]);
        using var meter = new CaptureLevelMeter(_ => Task.FromResult(peaks.Count > 0 ? peaks.Dequeue() : 0), l => _shown.Writer.TryWrite(l));

        meter.Start();

        Assert.Equal(0f, await NextAsync());
        Assert.Equal(1f, await NextAsync());
        Assert.Equal(0f, await NextAsync());
    }

    [Fact]
    public async Task Stopped_WhileAsking_ShowsNothing()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var meter = new CaptureLevelMeter(
            async stop =>
            {
                stop.Register(() => cancelled.TrySetResult());
                asked.TrySetResult();
                await cancelled.Task;
                return 1; // the answer arrives anyway
            },
            l => _shown.Writer.TryWrite(l));
        meter.Start();
        await asked.Task.WaitAsync(Patience);

        meter.Stop();

        await cancelled.Task.WaitAsync(Patience);
        await Task.Delay(50);
        Assert.False(_shown.Reader.TryRead(out _));
    }

    [Fact]
    public async Task WorkerGone_SaysTheLevelIsUnknown_OnceAndStops()
    {
        var reads = 0;
        using var meter = new CaptureLevelMeter(
            _ => ++reads == 1 ? Task.FromResult(1.0) : Task.FromException<double>(new VoiceWorkerUnavailableException()),
            l => _shown.Writer.TryWrite(l));

        meter.Start();

        Assert.Equal(1f, await NextAsync());
        Assert.Null(await NextAsync());
        await Task.Delay(CaptureLevelMeter.Interval * 3);
        Assert.Equal(2, reads);
    }
}
