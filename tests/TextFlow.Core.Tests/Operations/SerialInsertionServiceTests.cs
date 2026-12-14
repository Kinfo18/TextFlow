using TextFlow.Contracts.Insertion;
using TextFlow.Contracts.Targeting;
using TextFlow.Core.Operations;
using TextFlow.Core.Tests.Engine;

namespace TextFlow.Core.Tests.Operations;

/// <summary>V0.2 H2.3: expansions and dictation never insert at the same time.</summary>
public sealed class SerialInsertionServiceTests : IDisposable
{
    private readonly GatedInsertion _inner = new();
    private readonly SerialInsertionService _serial;

    public SerialInsertionServiceTests()
    {
        _serial = new SerialInsertionService(_inner);
    }

    public void Dispose() => _serial.Dispose();

    private static InsertionRequest Request(string text) => new(FakeResolver.Notepad, text);

    [Fact]
    public async Task SecondInsertion_WaitsForTheFirst_AndKeepsTheOrder()
    {
        var first = _serial.InsertAsync(Request("uno"), CancellationToken.None);
        var second = _serial.InsertAsync(Request("dos"), CancellationToken.None);
        await Task.Delay(50);

        Assert.Equal(["uno"], _inner.Started);
        Assert.False(second.IsCompleted);

        _inner.Release.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["uno", "dos"], _inner.Started);
        Assert.Equal(1, _inner.MaxConcurrent);
    }

    [Fact]
    public async Task CancelledWhileWaiting_ReportsCancelled_WithoutInserting()
    {
        var first = _serial.InsertAsync(Request("uno"), CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        var second = _serial.InsertAsync(Request("dos"), cancel.Token);

        await cancel.CancelAsync();
        var result = await second.WaitAsync(TimeSpan.FromSeconds(5));
        _inner.Release.SetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(InsertionStatus.Cancelled, result.Status);
        Assert.Equal(["uno"], _inner.Started);
    }

    [Fact]
    public async Task AFailingInsertion_ReleasesTheTurn()
    {
        _inner.Throw = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => _serial.InsertAsync(Request("uno"), CancellationToken.None));

        _inner.Throw = false;
        _inner.Release.SetResult();
        var result = await _serial.InsertAsync(Request("dos"), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.Succeeded);
    }

    private sealed class GatedInsertion : ITextInsertionService
    {
        private int _running;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Started { get; } = [];

        public int MaxConcurrent { get; private set; }

        public bool Throw { get; set; }

        public async Task<InsertionResult> InsertAsync(InsertionRequest request, CancellationToken ct)
        {
            if (Throw)
            {
                throw new InvalidOperationException();
            }

            var running = Interlocked.Increment(ref _running);
            MaxConcurrent = Math.Max(MaxConcurrent, running);
            lock (Started)
            {
                Started.Add(request.Text);
            }

            await Release.Task.ConfigureAwait(false);
            Interlocked.Decrement(ref _running);
            return new InsertionResult(InsertionStatus.Success, InsertionStrategyKind.Clipboard, TimeSpan.Zero, InputSent: true);
        }
    }
}
