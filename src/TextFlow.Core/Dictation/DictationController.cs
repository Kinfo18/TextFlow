using System.Threading.Channels;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Input;

namespace TextFlow.Core.Dictation;

/// <summary>What <see cref="DictationController"/> drives: <see cref="DictationSession"/>, a fake in tests.</summary>
public interface IDictationPhrases
{
    DictationState State { get; }

    Task<bool> BeginAsync();

    Task<DictationOutcome?> EndAsync();

    Task CancelAsync();

    Task DiscardAsync();
}

/// <summary>
/// Turns the dictation key, as the hook reports it (<see cref="DictationKeyEvent"/>), into dictation (V0.2 H2.2,
/// ADR-0003): hold to begin, release to transcribe and insert, a tap is discarded, another key cancels, and Esc also
/// cancels a phrase still transcribing. Where capture is off (paused, excluded app, password field) the microphone never
/// opens. Session calls are not awaited, so a new phrase can start while the previous one transcribes; their order is
/// kept because each call queues its microphone work before returning.
/// </summary>
public sealed class DictationController(IDictationPhrases phrases, IDiagnosticSink sink, TimeProvider? time = null) : IDisposable
{
    /// <summary>
    /// A phrase still held after this is ended as if released: the worker keeps 60 s at most, and a key-up the hook
    /// missed (it was reinstalled meanwhile) must not leave the microphone open.
    /// </summary>
    public static readonly TimeSpan MaxListening = TimeSpan.FromSeconds(VoiceProtocol.MaxCaptureSeconds + 5);

    private readonly IDictationPhrases _phrases = phrases ?? throw new ArgumentNullException(nameof(phrases));
    private readonly IDiagnosticSink _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private bool _holding;
    private long _holdVersion;
    private ITimer? _limit;

    /// <summary>Handles the hook's dictation keys in order until <paramref name="stop"/> or the end of the channel.</summary>
    public async Task RunAsync(ChannelReader<DictationKeyEvent> keys, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(keys);
        try
        {
            await foreach (var key in keys.ReadAllAsync(stop).ConfigureAwait(false))
            {
                Handle(key);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    public void Handle(DictationKeyEvent key)
    {
        ArgumentNullException.ThrowIfNull(key);
        switch (key.Edge)
        {
            case DictationKeyEdge.Started when key.CaptureAllowed:
                StartHolding();
                Observe(_phrases.BeginAsync());
                break;
            case DictationKeyEdge.Stopped when StopHolding():
                Observe(_phrases.EndAsync());
                break;
            case DictationKeyEdge.Discarded when StopHolding():
                Observe(_phrases.DiscardAsync());
                break;
            case DictationKeyEdge.Cancelled or DictationKeyEdge.Reset when StopHolding():
                Observe(_phrases.CancelAsync());
                break;
            case DictationKeyEdge.Escape when _phrases.State != DictationState.Idle:
                StopHolding();
                Observe(_phrases.CancelAsync());
                break;
        }
    }

    private void StartHolding()
    {
        lock (_gate)
        {
            _holding = true;
            var version = ++_holdVersion;
            _limit?.Dispose();
            _limit = _time.CreateTimer(_ => OnLimit(version), null, MaxListening, Timeout.InfiniteTimeSpan);
        }
    }

    /// <returns>True if a phrase was being held (it no longer is).</returns>
    private bool StopHolding()
    {
        lock (_gate)
        {
            var was = _holding;
            _holding = false;
            _limit?.Dispose();
            _limit = null;
            return was;
        }
    }

    private void OnLimit(long version)
    {
        lock (_gate)
        {
            if (!_holding || version != _holdVersion)
            {
                return;
            }

            _holding = false;

            // Inside the lock: EndAsync only queues its microphone work before returning, and a new press arriving
            // now must not open the microphone before this phrase closes it.
            Observe(_phrases.EndAsync());
        }
    }

    /// <summary>
    /// Pause or shutdown: drops the phrase being held and every phrase not inserting yet, and waits (up to
    /// <paramref name="timeout"/>) for the microphone to close.
    /// </summary>
    public async Task CancelAllAsync(TimeSpan timeout)
    {
        StopHolding();
        try
        {
            await _phrases.CancelAsync().WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The worker did not answer: the supervisor kills it on shutdown, which closes the microphone.
        }
        catch (Exception ex)
        {
            _sink.Record(new EngineFault(DateTimeOffset.UtcNow, ex.GetType().Name));
        }
    }

    /// <summary>The session reports how phrases end; anything escaping it is logged by type only, never its message.</summary>
    private void Observe(Task task)
    {
        if (task.IsCompletedSuccessfully)
        {
            return;
        }

        task.ContinueWith(
            t => _sink.Record(new EngineFault(DateTimeOffset.UtcNow, t.Exception!.GetBaseException().GetType().Name)),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public void Dispose()
    {
        StopHolding();
    }
}
