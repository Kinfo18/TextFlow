using System.Runtime.CompilerServices;
using System.Threading.Channels;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Input;

namespace TextFlow.Core.Dictation;

/// <summary>What <see cref="DictationController"/> drives: <see cref="DictationSession"/>, a fake in tests.</summary>
public interface IDictationPhrases
{
    DictationState State { get; }

    /// <summary>Null once the microphone is open; otherwise why nothing records.</summary>
    Task<DictationOutcome?> TryBeginAsync();

    /// <param name="keyReleased">Given when the phrase ends with the key still down: the text waits for it, because nothing
    /// can be pasted while Ctrl is held.</param>
    Task<DictationOutcome?> EndAsync(Task? keyReleased = null);

    Task CancelAsync();

    Task DiscardAsync();
}

/// <summary>
/// Turns the dictation key, as the hook reports it (<see cref="DictationKeyEvent"/>), into dictation (V0.2 H2.2,
/// ADR-0003): hold to begin, release to transcribe and insert, a tap is discarded, another key cancels, and Esc also
/// cancels a phrase still transcribing. Where capture is off (paused, excluded app, password field) the microphone never
/// opens. Session calls are not awaited, so a new phrase can start while the previous one transcribes; their order is
/// kept because each call queues its microphone work before returning.
/// <para>
/// <see cref="IDictationFeedback"/> (V0.2 H3) shows only the newest phrase. Nothing at all until the key has been held
/// <see cref="ListeningCueAfterStart"/> (a shortcut such as Right Ctrl + C never shows anything); then "speak now" if the
/// microphone is open, or why it did not open. Processing on release, then how it ended.
/// </para>
/// </summary>
public sealed class DictationController(
    IDictationPhrases phrases, IDiagnosticSink sink, TimeProvider? time = null, IDictationFeedback? feedback = null) : IDisposable
{
    /// <summary>
    /// A phrase still held after this is ended as if released: a key-up the hook missed (it was reinstalled meanwhile)
    /// must not leave the microphone open. Its text is typed once the key is up.
    /// </summary>
    public static readonly TimeSpan MaxListening = TimeSpan.FromSeconds(VoiceProtocol.MaxCaptureSeconds + 10);

    /// <summary>The worker keeps no more audio from here on: said at once, not after the words are lost.</summary>
    public static readonly TimeSpan LimitReachedAt = TimeSpan.FromSeconds(VoiceProtocol.MaxCaptureSeconds);

    /// <summary>Time to finish the sentence (<see cref="DictationOrbMessage.LimitNear"/> says these 10 s).</summary>
    public static readonly TimeSpan LimitNearAt = LimitReachedAt - TimeSpan.FromSeconds(10);

    /// <summary>
    /// After the hold starts (150 ms from the press), so the cue comes ~400 ms after the press: 3 of 4 Right Ctrl
    /// shortcuts measured in H0.4 were cancelled by then (ADR-0003).
    /// </summary>
    public static readonly TimeSpan ListeningCueAfterStart = TimeSpan.FromMilliseconds(250);

    private readonly IDictationPhrases _phrases = phrases ?? throw new ArgumentNullException(nameof(phrases));
    private readonly IDiagnosticSink _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly IDictationFeedback? _feedback = feedback;
    private readonly Lock _gate = new(); // re-entrant

    // All guarded by _gate.
    private bool _holding;
    private long _holdVersion;
    private ITimer? _limit;
    private ITimer? _cueTimer;
    private ITimer? _limitNear;
    private ITimer? _limitReached;
    private bool _cueDue; // the held phrase has been held long enough to show something
    private TaskCompletionSource? _release; // a phrase ended by the limit, its key still down
    private Task<DictationOutcome?>? _begin; // the held phrase's start
    private long _shownVersion; // the phrase the feedback shows; 0 = nothing
    private bool _shownFailedToStart; // it shows why the microphone did not open: the release changes nothing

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
        if (key.Edge != DictationKeyEdge.Escape) // Esc cancels the phrase below; the key is still down
        {
            lock (_gate)
            {
                _release?.TrySetResult();
                _release = null;
            }
        }

        switch (key.Edge)
        {
            case DictationKeyEdge.Started when key.CaptureAllowed:
                Begin();
                break;
            case DictationKeyEdge.Stopped:
                lock (_gate)
                {
                    if (StopHolding() is { } version)
                    {
                        End(version);
                    }
                }

                break;
            case DictationKeyEdge.Discarded:
                lock (_gate)
                {
                    if (StopHolding() is { } version)
                    {
                        HideIfShowing(version); // an earlier phrase still transcribing keeps its feedback
                        Observe(_phrases.DiscardAsync());
                    }
                }

                break;
            case DictationKeyEdge.Cancelled or DictationKeyEdge.Reset:
                lock (_gate)
                {
                    if (StopHolding() is not null)
                    {
                        HideFeedback(); // cancelling also drops phrases not inserting yet
                        Observe(_phrases.CancelAsync());
                    }
                }

                break;
            case DictationKeyEdge.Escape when _phrases.State != DictationState.Idle:
                lock (_gate)
                {
                    StopHolding();
                    HideFeedback();
                    Observe(_phrases.CancelAsync());
                }

                break;
        }
    }

    /// <summary>
    /// Pause or shutdown: drops the phrase being held and every phrase not inserting yet, and waits (up to
    /// <paramref name="timeout"/>) for the microphone to close.
    /// </summary>
    public async Task CancelAllAsync(TimeSpan timeout)
    {
        lock (_gate)
        {
            StopHolding();
            HideFeedback();
        }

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
            _sink.Record(EngineFault.From(DateTimeOffset.UtcNow, ex));
        }
    }

    private void Begin()
    {
        lock (_gate)
        {
            StopHolding(); // a Started without the previous release (never sent by the hook, but stay consistent)
            _holding = true;
            var version = ++_holdVersion;
            _cueDue = false;
            _limit = _time.CreateTimer(_ => OnLimit(version), null, MaxListening, Timeout.InfiniteTimeSpan);
            var begin = _phrases.TryBeginAsync(); // only queues its microphone work before returning
            _begin = begin;
            Observe(begin);
            if (_feedback is null)
            {
                return;
            }

            _cueTimer = _time.CreateTimer(_ => OnCueDue(version), null, ListeningCueAfterStart, Timeout.InfiniteTimeSpan);
            _limitNear = _time.CreateTimer(_ => ShowLimit(version, reached: false), null, LimitNearAt, Timeout.InfiniteTimeSpan);
            _limitReached = _time.CreateTimer(_ => ShowLimit(version, reached: true), null, LimitReachedAt, Timeout.InfiniteTimeSpan);
            begin.ContinueWith(
                _ => ShowStartIfDue(version), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <returns>The version of the phrase that was held, or null if none was.</returns>
    private long? StopHolding()
    {
        var was = _holding;
        _holding = false;
        _limit?.Dispose();
        _limit = null;
        _cueTimer?.Dispose();
        _cueTimer = null;
        _limitNear?.Dispose();
        _limitNear = null;
        _limitReached?.Dispose();
        _limitReached = null;
        return was ? _holdVersion : null;
    }

    private void OnCueDue(long version)
    {
        lock (_gate)
        {
            if (_holding && _holdVersion == version)
            {
                _cueDue = true;
                ShowStartIfDue(version);
            }
        }
    }

    /// <summary>Once the key was held long enough and the start is known: "speak now", or why nothing records.</summary>
    private void ShowStartIfDue(long version)
    {
        lock (_gate)
        {
            if (!_holding || _holdVersion != version || !_cueDue || _begin is not { IsCompleted: true } begin
                || _shownVersion == version)
            {
                return;
            }

            var failure = begin.IsCompletedSuccessfully ? begin.Result : null;
            if (begin.IsCompletedSuccessfully && failure is null)
            {
                _shownVersion = version;
                _shownFailedToStart = false;
                _feedback!.Listening();
                return;
            }

            if (failure is not null && DictationOrbMessage.For(failure) is not null)
            {
                _shownVersion = version;
                _shownFailedToStart = true;
                _feedback!.Finished(failure);
            }
        }
    }

    /// <summary>Released (or held past the limit). Processing shows only for a phrase that is really recording.</summary>
    /// <param name="keyReleased">See <see cref="IDictationPhrases.EndAsync"/>: the limit notice ("let go of the key") then
    /// stays on display instead of Processing.</param>
    private void End(long version, Task? keyReleased = null)
    {
        // Released before the cue was due (150–400 ms after the press): stays silent, like a shortcut.
        var recording = _shownVersion == version || (_cueDue && _begin is { IsCompletedSuccessfully: true, Result: null });
        if (_shownVersion == version && _shownFailedToStart)
        {
            return; // the reason it did not start stays on display and hides by itself
        }

        var ending = _phrases.EndAsync(keyReleased); // only queues its microphone work: cheap, and keeps edge order
        Observe(ending);
        if (_feedback is null || !recording)
        {
            return;
        }

        _shownVersion = version;
        _shownFailedToStart = false;
        if (keyReleased is null)
        {
            _feedback.Processing();
        }

        ending.ContinueWith(
            e => ShowOutcome(e, version), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void ShowOutcome(Task<DictationOutcome?> ending, long version)
    {
        var outcome = ending.IsCompletedSuccessfully ? ending.Result : null; // a fault is logged by Observe
        lock (_gate)
        {
            if (_shownVersion != version)
            {
                return; // a newer phrase is on display, or it was hidden
            }

            _shownVersion = 0;
            if (outcome is null)
            {
                _feedback!.Hide();
            }
            else
            {
                _feedback!.Finished(outcome);
            }
        }
    }

    /// <summary>Only over a phrase shown as recording: one that never started keeps its reason on display.</summary>
    private void ShowLimit(long version, bool reached)
    {
        lock (_gate)
        {
            if (_holding && _holdVersion == version && _shownVersion == version && !_shownFailedToStart)
            {
                _feedback!.Limit(reached);
            }
        }
    }

    private void OnLimit(long version)
    {
        lock (_gate)
        {
            if (_holding && _holdVersion == version)
            {
                StopHolding();
                _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                End(version, _release.Task);
            }
        }
    }

    private void HideIfShowing(long version)
    {
        if (_shownVersion == version)
        {
            HideFeedback();
        }
    }

    private void HideFeedback()
    {
        if (_feedback is null || _shownVersion == 0)
        {
            return;
        }

        _shownVersion = 0;
        _feedback.Hide();
    }

    /// <summary>The session reports how phrases end; anything escaping it is logged by type only, never its message.</summary>
    private void Observe(Task task, [CallerArgumentExpression(nameof(task))] string what = "")
    {
        if (task.IsCompletedSuccessfully)
        {
            return;
        }

        task.ContinueWith(
            t => _sink.Record(EngineFault.From(DateTimeOffset.UtcNow, t.Exception!.GetBaseException(), what)),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            StopHolding();
            HideFeedback();
        }
    }
}
