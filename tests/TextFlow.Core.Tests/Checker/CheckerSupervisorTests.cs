using Microsoft.Extensions.Time.Testing;
using TextFlow.Core.Checker;
using TextFlow.Core.Tests.Engine;
using TextFlow.Core.Tests.Voice;

namespace TextFlow.Core.Tests.Checker;

public sealed class CheckerSupervisorTests : IAsyncDisposable
{
    private static readonly CheckerOptions Options = new(
        StartTimeout: TimeSpan.FromSeconds(10),
        StartPoll: TimeSpan.FromMilliseconds(250),
        HealthInterval: TimeSpan.FromSeconds(1),
        MaxMissedChecks: 3,
        FirstRestartDelay: TimeSpan.FromSeconds(1),
        PortRetryDelay: TimeSpan.FromSeconds(10),
        MaxFailures: 5,
        FailureWindow: TimeSpan.FromMinutes(10));

    private readonly FakeTimeProvider _time = new();
    private readonly FakeCheckerLauncher _launcher = new();
    private readonly ListSink _sink = new();
    private readonly CheckerSupervisor _supervisor;

    public CheckerSupervisorTests()
    {
        _supervisor = new CheckerSupervisor(_launcher, _sink, _time, Options);
    }

    public async ValueTask DisposeAsync() => await _supervisor.DisposeAsync();

    [Fact]
    public async Task Start_ReachesReady_AndLogsCheckerStarted()
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);

        Assert.Single(_sink.Events.OfType<CheckerStarted>());
        Assert.Empty(_sink.Events.OfType<CheckerExited>());
    }

    [Fact]
    public async Task WhileItDoesNotAnswer_StaysStarting_UntilItDoes()
    {
        _launcher.HealthyByDefault = false;
        await _supervisor.StartAsync();
        await Eventually.TrueAsync(() => _launcher.Processes.Count == 1, "it launches");

        await AdvanceAsync(steps: 8); // 2 s, well under the start timeout

        Assert.Equal(CheckerState.Starting, _supervisor.State);
        Assert.Empty(_sink.Events.OfType<CheckerStarted>());

        _launcher.Last.Healthy = true;
        await AdvanceUntilAsync(() => _supervisor.State == CheckerState.Ready, "it is ready");
        Assert.Single(_sink.Events.OfType<CheckerStarted>());
    }

    [Fact]
    public async Task PortBusy_IsReportedOnce_AndStartsWhenThePortIsFree()
    {
        _launcher.PortBusy = true;

        await _supervisor.StartAsync();
        await Eventually.TrueAsync(() => _supervisor.State == CheckerState.PortBusy, "port busy is reported");
        await AdvanceAsync(steps: 200); // 50 s

        Assert.InRange(_launcher.LaunchCalls, 2, 6); // tried again now and then, and never given up as a failure
        Assert.Equal(CheckerState.PortBusy, _supervisor.State);
        var exited = Assert.Single(_sink.Events.OfType<CheckerExited>());
        Assert.Equal(CheckerExitReason.PortBusy, exited.Reason);

        _launcher.PortBusy = false;
        await AdvanceUntilAsync(() => _supervisor.State == CheckerState.Ready, "it starts by itself");
    }

    [Fact]
    public async Task FirstCheck_IsAnnounced_AndForgottenWithTheServer()
    {
        var announced = 0;
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);
        Assert.False(_supervisor.IsUsed);
        _supervisor.StateChanged += state => announced += state == CheckerState.Ready ? 1 : 0;

        _launcher.Last.UsedSource.SetResult();
        await Eventually.TrueAsync(() => Volatile.Read(ref announced) == 1, "the first check is announced");
        Assert.True(_supervisor.IsUsed);

        await _supervisor.StartAsync();
        await ReadyAsync(launches: 2);
        Assert.False(_supervisor.IsUsed);
    }

    [Fact]
    public async Task ProcessDeath_RestartsIt_AndLogsCrashed()
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);

        _launcher.Last.Crash(exitCode: 3);
        await Eventually.TrueAsync(() => _supervisor.State == CheckerState.Restarting, "it waits to restart");
        await AdvanceUntilAsync(() => _launcher.Processes.Count == 2, "it restarts");
        await ReadyAsync(launches: 2);

        var exited = Assert.Single(_sink.Events.OfType<CheckerExited>());
        Assert.Equal(CheckerExitReason.Crashed, exited.Reason);
        Assert.Equal(1, exited.Failures);
        Assert.Equal(3, exited.ExitCode);
        Assert.Equal(2, _sink.Events.OfType<CheckerStarted>().Count());
    }

    [Theory]
    [InlineData(CheckerExited.EndedByWindowsCode)]
    [InlineData(CheckerExited.ConsoleClosedCode)]
    public async Task WindowsShutdown_IsNotLoggedAsACrash_AndItStillRestarts(int exitCode)
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);

        _launcher.Last.Crash(exitCode);
        await AdvanceUntilAsync(() => _launcher.Processes.Count == 2, "it restarts in case the shutdown is cancelled");
        await ReadyAsync(launches: 2);

        var exited = Assert.Single(_sink.Events.OfType<CheckerExited>());
        Assert.Equal(CheckerExitReason.EndedByWindows, exited.Reason);
        Assert.Equal(exitCode, exited.ExitCode);
    }

    [Fact]
    public async Task FiveFailuresInARow_Fault_WithoutMoreAttempts_UntilStartedAgain()
    {
        _launcher.CrashAtOnce = true;
        await _supervisor.StartAsync();

        await AdvanceUntilAsync(() => _supervisor.State == CheckerState.Faulted, "it gives up");
        await AdvanceAsync(steps: 400); // 100 s, longer than any wait

        Assert.Equal(5, _launcher.LaunchCalls);
        Assert.Equal(5, _sink.Events.OfType<CheckerExited>().Count());
        Assert.Equal(5, _sink.Events.OfType<CheckerExited>().Last().Failures);

        _launcher.CrashAtOnce = false;
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 6);
    }

    [Fact]
    public async Task ThreeMissedChecksInARow_KillAndReplaceIt()
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);
        var hung = _launcher.Last;

        hung.Healthy = false;
        await AdvanceUntilAsync(() => _launcher.Processes.Count == 2, "it is replaced");
        await ReadyAsync(launches: 2);

        Assert.True(hung.Killed > 0);
        var exited = Assert.Single(_sink.Events.OfType<CheckerExited>());
        Assert.Equal(CheckerExitReason.Hung, exited.Reason);
        Assert.Null(exited.ExitCode); // TextFlow killed it: its code says nothing
    }

    [Fact]
    public async Task TwoMissedChecksAndAGoodOne_DoNotKillIt()
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);
        var process = _launcher.Last;

        foreach (var answer in new[] { false, false, true, false, false, true })
        {
            process.Script.Enqueue(answer);
        }

        await AdvanceUntilAsync(() => process.Script.IsEmpty, "all the checks happened");
        await AdvanceAsync(steps: 8);

        Assert.Equal(0, process.Killed);
        Assert.Single(_launcher.Processes);
        Assert.Equal(CheckerState.Ready, _supervisor.State);
        Assert.Empty(_sink.Events.OfType<CheckerExited>());
    }

    [Fact]
    public async Task NeverAnswering_EndsInStartTimeout()
    {
        _launcher.HealthyByDefault = false;
        await _supervisor.StartAsync();

        await AdvanceUntilAsync(() => _sink.Events.OfType<CheckerExited>().Any(), "it times out");

        var exited = _sink.Events.OfType<CheckerExited>().First();
        Assert.Equal(CheckerExitReason.StartTimeout, exited.Reason);
        Assert.True(_launcher.Processes[0].Killed > 0);
    }

    [Fact]
    public async Task Stop_KillsTheProcess_AndStartsNoOther()
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);
        var process = _launcher.Last;

        await _supervisor.StopAsync();
        await AdvanceAsync(steps: 40);

        Assert.True(process.Killed > 0);
        Assert.True(process.Exited.IsCompleted);
        Assert.Equal(CheckerState.Stopped, _supervisor.State);
        Assert.Equal(1, _launcher.LaunchCalls);
    }

    [Fact]
    public async Task StartWhileRunning_KillsTheOldOneBeforeLaunchingTheNew_NeverTwoAlive()
    {
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);
        var first = _launcher.Last;

        await _supervisor.StartAsync();
        await ReadyAsync(launches: 2);

        Assert.True(first.Killed > 0);
        Assert.Equal(1, _launcher.MaxAlive);
        Assert.True(_launcher.Processes[1].LaunchedWhileOtherAlive is false);
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotStopTheSupervision()
    {
        _supervisor.StateChanged += _ => throw new InvalidOperationException("bad subscriber");
        await _supervisor.StartAsync();
        await ReadyAsync(launches: 1);

        _launcher.Last.Crash();
        await AdvanceUntilAsync(() => _launcher.Processes.Count == 2, "it restarts anyway");
        await ReadyAsync(launches: 2);
    }

    private async Task ReadyAsync(int launches)
    {
        await AdvanceUntilAsync(() => _supervisor.State == CheckerState.Ready && _launcher.Processes.Count == launches, "it is ready");
    }

    private async Task AdvanceAsync(int steps)
    {
        for (var i = 0; i < steps; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(2);
        }
    }

    private async Task AdvanceUntilAsync(Func<bool> condition, string because)
    {
        for (var i = 0; i < 2000 && !condition(); i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(2);
        }

        Assert.True(condition(), $"Never happened: {because}.");
    }
}

internal sealed class FakeCheckerLauncher : ICheckerLauncher
{
    private readonly Lock _gate = new();
    private readonly List<FakeCheckerProcess> _processes = [];
    private int _launchCalls;

    public bool PortBusy { get; set; }

    public bool HealthyByDefault { get; set; } = true;

    /// <summary>New processes are already dead.</summary>
    public bool CrashAtOnce { get; set; }

    public int LaunchCalls => Volatile.Read(ref _launchCalls);

    public int MaxAlive { get; private set; }

    public IReadOnlyList<FakeCheckerProcess> Processes
    {
        get
        {
            lock (_gate)
            {
                return _processes.ToArray();
            }
        }
    }

    public FakeCheckerProcess Last => Processes[^1];

    public ICheckerProcess Launch()
    {
        Interlocked.Increment(ref _launchCalls);
        if (PortBusy)
        {
            throw new CheckerPortBusyException();
        }

        lock (_gate)
        {
            var alive = _processes.Count(p => !p.Exited.IsCompleted);
            var process = new FakeCheckerProcess { Healthy = HealthyByDefault, LaunchedWhileOtherAlive = alive > 0 };
            _processes.Add(process);
            MaxAlive = Math.Max(MaxAlive, alive + 1);
            if (CrashAtOnce)
            {
                process.Crash();
            }

            return process;
        }
    }
}

internal sealed class FakeCheckerProcess : ICheckerProcess
{
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _killed;

    public Task Exited => _exited.Task;

    public int? ExitCode { get; private set; }

    public TaskCompletionSource UsedSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Used => UsedSource.Task;

    public long MemoryBytes => 0;

    public volatile bool Healthy = true;

    /// <summary>Answers to the next checks, before <see cref="Healthy"/> applies.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<bool> Script { get; } = new();

    public bool LaunchedWhileOtherAlive { get; init; }

    public int Killed => Volatile.Read(ref _killed);

    public void Crash(int exitCode = 1)
    {
        ExitCode = exitCode;
        _exited.TrySetResult();
    }

    public Task<bool> IsHealthyAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Script.TryDequeue(out var answer) ? answer : Healthy);

    public void Kill()
    {
        Interlocked.Increment(ref _killed);
        _exited.TrySetResult();
    }

    public void Dispose()
    {
    }
}
