using TextFlow.Core.Diagnostics;

namespace TextFlow.Core.Checker;

/// <summary>
/// Keeps the checker's server running while it is on (V0.2 H6.3): starts it, waits until it answers, watches it, and
/// starts another when it ends or hangs, waiting longer each time and giving up after too many failures. Start, Stop and
/// Dispose run one at a time; <see cref="StateChanged"/> comes from any thread.
/// </summary>
public sealed class CheckerSupervisor : IAsyncDisposable
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(10);

    private readonly ICheckerLauncher _launcher;
    private readonly IDiagnosticSink _sink;
    private readonly TimeProvider _time;
    private readonly CheckerOptions _options;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Queue<DateTimeOffset> _failures = new();
    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;
    private volatile ICheckerProcess? _process;
    private volatile int _state;

    public CheckerSupervisor(ICheckerLauncher launcher, IDiagnosticSink sink, TimeProvider? time = null, CheckerOptions? options = null)
    {
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _time = time ?? TimeProvider.System;
        _options = options ?? CheckerOptions.Default;
    }

    /// <summary>Also raised, with the same state, when <see cref="IsUsed"/> turns true.</summary>
    public event Action<CheckerState>? StateChanged;

    public CheckerState State => (CheckerState)_state;

    /// <summary>Whether the server running now has been asked to check something: the extension really uses it.</summary>
    public bool IsUsed => _process?.Used.IsCompleted ?? false;

    /// <summary>What the server uses now, in bytes; 0 when there is none.</summary>
    public long MemoryBytes => _process?.MemoryBytes ?? 0;

    /// <summary>Starts it, or replaces the one running so that it reads its files again. Returns before it is ready.</summary>
    public async Task StartAsync()
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            await EndAsync().ConfigureAwait(false);
            _failures.Clear();
            var stop = new CancellationTokenSource();
            _stop = stop;
            Set(CheckerState.Starting);
            _running = Task.Run(() => RunAsync(stop.Token));
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Ends the server; when this returns, its process is gone.</summary>
    public async Task StopAsync()
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            await EndAsync().ConfigureAwait(false);
            Set(CheckerState.Stopped);
        }
        finally
        {
            _turn.Release();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task EndAsync()
    {
        if (_stop is not { } stop)
        {
            return;
        }

        _stop = null;
        await stop.CancelAsync().ConfigureAwait(false);
        await _running.ConfigureAwait(false);
        stop.Dispose();
    }

    private async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                var (reason, exitCode) = await RunOnceAsync(stop).ConfigureAwait(false);
                if (reason == CheckerExitReason.PortBusy)
                {
                    // Not a failure of the server: it starts by itself once the other program closes.
                    if (State != CheckerState.PortBusy)
                    {
                        _sink.Record(new CheckerExited(_time.GetUtcNow(), reason, _failures.Count));
                        Set(CheckerState.PortBusy);
                    }

                    await Task.Delay(_options.PortRetryDelay, _time, stop).ConfigureAwait(false);
                    continue;
                }

                var failures = CountFailure();
                _sink.Record(new CheckerExited(_time.GetUtcNow(), reason, failures, exitCode));
                if (failures >= _options.MaxFailures)
                {
                    Set(CheckerState.Faulted);
                    return;
                }

                Set(CheckerState.Restarting);
                await Task.Delay(_options.FirstRestartDelay * Math.Pow(2, failures - 1), _time, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Asked to stop: whoever asked sets the state.
        }
        catch (Exception ex)
        {
            _sink.Record(EngineFault.From(_time.GetUtcNow(), ex));
            Set(CheckerState.Faulted);
        }
    }

    /// <summary>One server from start to end. Its process is gone when this returns or throws.</summary>
    private async Task<(CheckerExitReason Reason, int? ExitCode)> RunOnceAsync(CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        ICheckerProcess process;
        try
        {
            process = _launcher.Launch();
        }
        catch (CheckerPortBusyException)
        {
            return (CheckerExitReason.PortBusy, null);
        }
        catch (Exception ex)
        {
            _sink.Record(EngineFault.From(_time.GetUtcNow(), ex));
            return (CheckerExitReason.LaunchFailed, null);
        }

        _process = process;
        try
        {
            var started = _time.GetTimestamp();
            if (await WaitUntilHealthyAsync(process, started, stop).ConfigureAwait(false) is { } failure)
            {
                return Ended(failure, process);
            }

            _sink.Record(new CheckerStarted(_time.GetUtcNow(), (int)_time.GetElapsedTime(started).TotalMilliseconds));
            Set(CheckerState.Ready);
            _ = NotifyWhenUsedAsync(process);
            return Ended(await WatchAsync(process, stop).ConfigureAwait(false), process);
        }
        finally
        {
            _process = null;
            process.Kill();
            try
            {
                await process.Exited.WaitAsync(KillTimeout, CancellationToken.None).ConfigureAwait(false); // the next one needs the port
            }
            catch (TimeoutException ex)
            {
                _sink.Record(EngineFault.From(_time.GetUtcNow(), ex)); // the job object ends it with TextFlow
            }

            process.Dispose();
        }
    }

    /// <summary>Only the log tells a Windows shutdown from a crash: if it is cancelled, the server must come back the same way.</summary>
    private static (CheckerExitReason Reason, int? ExitCode) Ended(CheckerExitReason reason, ICheckerProcess process)
    {
        if (reason != CheckerExitReason.Crashed)
        {
            return (reason, null); // still running: TextFlow is about to kill it
        }

        var exitCode = process.ExitCode;
        return (exitCode is CheckerExited.EndedByWindowsCode or CheckerExited.ConsoleClosedCode ? CheckerExitReason.EndedByWindows : reason, exitCode);
    }

    private async Task<CheckerExitReason?> WaitUntilHealthyAsync(ICheckerProcess process, long started, CancellationToken stop)
    {
        while (_time.GetElapsedTime(started) < _options.StartTimeout)
        {
            if (await process.IsHealthyAsync(stop).ConfigureAwait(false))
            {
                return null;
            }

            if (await EndedWithinAsync(process, _options.StartPoll, stop).ConfigureAwait(false))
            {
                return CheckerExitReason.Crashed;
            }
        }

        return CheckerExitReason.StartTimeout;
    }

    private async Task<CheckerExitReason> WatchAsync(ICheckerProcess process, CancellationToken stop)
    {
        var missed = 0;
        while (!await EndedWithinAsync(process, _options.HealthInterval, stop).ConfigureAwait(false))
        {
            missed = await process.IsHealthyAsync(stop).ConfigureAwait(false) ? 0 : missed + 1;
            if (missed >= _options.MaxMissedChecks)
            {
                return CheckerExitReason.Hung;
            }
        }

        return CheckerExitReason.Crashed;
    }

    private async Task<bool> EndedWithinAsync(ICheckerProcess process, TimeSpan wait, CancellationToken stop)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var first = await Task.WhenAny(process.Exited, Task.Delay(wait, _time, timer.Token)).ConfigureAwait(false);
        await timer.CancelAsync().ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        return first == process.Exited;
    }

    private int CountFailure()
    {
        var now = _time.GetUtcNow();
        while (_failures.TryPeek(out var oldest) && now - oldest > _options.FailureWindow)
        {
            _failures.Dequeue();
        }

        _failures.Enqueue(now);
        return _failures.Count;
    }

    private void Set(CheckerState state)
    {
        if (Interlocked.Exchange(ref _state, (int)state) == (int)state)
        {
            return;
        }

        Notify(state);
    }

    private async Task NotifyWhenUsedAsync(ICheckerProcess process)
    {
        await process.Used.ConfigureAwait(false);
        if (_process == process)
        {
            Notify(State);
        }
    }

    private void Notify(CheckerState state)
    {
        try
        {
            StateChanged?.Invoke(state);
        }
        catch (Exception ex)
        {
            _sink.Record(EngineFault.From(_time.GetUtcNow(), ex)); // a listener must not end the supervision
        }
    }
}
