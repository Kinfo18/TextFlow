using TextFlow.Contracts.Insertion;
using TextFlow.Contracts.Targeting;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Dictation;

/// <summary>
/// One hold-to-talk dictation from key down to text in the field (V0.2 H2.1, spec §8). <see cref="BeginAsync"/> on
/// key down captures and locks the target, opens the microphone and starts loading the model meanwhile;
/// <see cref="EndAsync"/> on release transcribes and inserts into that target only, never into whatever has the focus
/// by then: a target that changed yields <see cref="DictationStatus.TargetLost"/> with the text to offer.
/// <see cref="CancelAsync"/> (another key, Esc) and <see cref="DiscardAsync"/> (a tap) insert nothing.
/// <para>
/// One phrase listens at a time, but a new one may start while the previous is still transcribing: insertions keep the
/// order the phrases were spoken in. Microphone operations (open, stop, close) run one at a time in the order the key
/// edges came, and only the phrase that opened the microphone may close it, so a late close never cuts the next phrase.
/// Every phrase stopped with its audio kept is transcribed, even if cancelled meanwhile: that is what zeroes the audio
/// in the worker (the result is then dropped). Any thread may call it.
/// </para>
/// </summary>
public sealed class DictationSession : IDictationPhrases
{
    /// <summary>
    /// Loudest sample below this (−40 dBFS) means the microphone heard nothing: nothing is inserted, because whisper on
    /// silence invents phrases ("Subtítulos por…").
    /// </summary>
    public const double SilencePeakLevel = 0.01;

    /// <summary>Longest wait for an expansion or an earlier phrase to finish inserting.</summary>
    public static readonly TimeSpan InsertTurnTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Longest wait for the key of a phrase that ended by itself. Then it is inserted anyway: if the hook missed the key-up
    /// the key is not really down, and if it is, the insertion fails and the text is offered.
    /// </summary>
    public static readonly TimeSpan KeyReleaseTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The microphone keeps recording this long after the release: the key often goes up with the last syllable, and
    /// the capture buffer still holds a fraction of a second. Measured on the 55 recordings cut where the voice ends:
    /// word errors 5.7 % without it, 4.5 % with it (4.3 % for the whole recording).
    /// </summary>
    public static readonly TimeSpan DefaultReleaseTail = TimeSpan.FromMilliseconds(300);

    private readonly IDictationVoice _voice;
    private readonly ITargetResolver _resolver;
    private readonly ITextInsertionService _insertion;
    private readonly IDiagnosticSink _sink;
    private readonly TimeProvider _time;
    private readonly Func<ActiveTarget, bool> _allows;
    private readonly Func<string, string>? _polish;
    private readonly TimeSpan _releaseTail;
    private readonly Lock _gate = new();
    private readonly Lock _raiseGate = new();
    private readonly List<Phrase> _processing = [];
    private Phrase? _listening;
    private DictationState _state = DictationState.Idle;
    private long _stateVersion;
    private long _raisedVersion;

    // Completes when the last released phrase is done: the next one inserts after it.
    private Task _turn = Task.CompletedTask;

    // Microphone operations, chained in key-edge order (appended under _gate).
    private Task _micQueue = Task.CompletedTask;

    // The phrase whose microphone is open; only touched by the operations on _micQueue, which never overlap.
    private Phrase? _micOwner;

    /// <param name="polish">Last touch on a trusted text before it is typed (H6.1); if it fails, the text goes as heard.</param>
    /// <param name="releaseTail">How long the microphone keeps recording after the release (<see cref="DefaultReleaseTail"/>).</param>
    public DictationSession(
        IDictationVoice voice,
        ITargetResolver resolver,
        ITextInsertionService insertion,
        IDiagnosticSink sink,
        TimeProvider? time = null,
        Func<ActiveTarget, bool>? allows = null,
        Func<string, string>? polish = null,
        TimeSpan? releaseTail = null)
    {
        _voice = voice ?? throw new ArgumentNullException(nameof(voice));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _insertion = insertion ?? throw new ArgumentNullException(nameof(insertion));
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _time = time ?? TimeProvider.System;
        _allows = allows ?? (_ => true);
        _polish = polish;
        _releaseTail = releaseTail ?? DefaultReleaseTail;
        ArgumentOutOfRangeException.ThrowIfLessThan(_releaseTail, TimeSpan.Zero, nameof(releaseTail));
    }

    /// <summary>Raised when <see cref="State"/> changes (the ORB, H3), in order; a quick flip may be coalesced.</summary>
    public event Action<DictationState>? StateChanged;

    /// <summary>Raised once per phrase, however it ended.</summary>
    public event Action<DictationOutcome>? Finished;

    public DictationState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Key down: captures the target and opens the microphone.</summary>
    /// <returns>False when nothing is recording: another phrase is still listening, nothing usable has the focus, the
    /// phrase was cancelled meanwhile, or the microphone did not open (<see cref="Finished"/> says why).</returns>
    public async Task<bool> BeginAsync() => await TryBeginAsync().ConfigureAwait(false) is null;

    /// <summary><see cref="BeginAsync"/> that also says why nothing records (V0.2 H3: the ORB shows it).</summary>
    /// <returns>Null when the microphone is open; otherwise how the phrase ended (<see cref="DictationStatus.NoTarget"/>,
    /// <see cref="DictationStatus.NotAllowed"/>, a failure…), or <see cref="DictationStatus.Cancelled"/> when another
    /// phrase is still listening or it was cancelled meanwhile.</returns>
    public async Task<DictationOutcome?> TryBeginAsync()
    {
        var phrase = new Phrase();
        lock (_gate)
        {
            if (_listening is not null)
            {
                return new DictationOutcome(DictationStatus.Cancelled, Target: null);
            }

            _listening = phrase;
            EnqueueMic(() => OpenAsync(phrase));
        }

        RaiseStateIfChanged();
        if (await phrase.Opened.Task.ConfigureAwait(false))
        {
            return null;
        }

        // Finish ran before Opened became false, unless a cancel is still finishing the phrase.
        return phrase.Done.Task.IsCompleted ? phrase.Done.Task.Result : new DictationOutcome(DictationStatus.Cancelled, phrase.Target);
    }

    /// <summary>Key released: transcribes the phrase and inserts it into the target captured by <see cref="BeginAsync"/>.</summary>
    /// <param name="keyReleased">See <see cref="IDictationPhrases.EndAsync"/>.</param>
    /// <returns>How it ended; null when nothing was listening.</returns>
    public async Task<DictationOutcome?> EndAsync(Task? keyReleased = null)
    {
        Phrase? phrase;
        Task previous;
        Task stopping;
        lock (_gate)
        {
            phrase = _listening;
            if (phrase is null)
            {
                return null;
            }

            _listening = null;
            _processing.Add(phrase);
            previous = _turn;
            _turn = phrase.Done.Task;
            phrase.KeyReleased = keyReleased;
            phrase.ReleasedAt = _time.GetTimestamp();
            stopping = EnqueueMic(() => StopKeepingAsync(phrase));
        }

        RaiseStateIfChanged();
        return await ProcessAsync(phrase, previous, stopping).ConfigureAwait(false);
    }

    /// <summary>
    /// Another key or Esc: drops the phrase being recorded and every released one not inserting yet. A phrase already
    /// typing its text finishes: half a text would be worse. Returns once the microphone is closed.
    /// </summary>
    public Task CancelAsync() => StopAsync(DictationStatus.Cancelled, includeReleased: true);

    /// <summary>A tap, too short to be speech: drops the phrase being recorded only.</summary>
    public Task DiscardAsync() => StopAsync(DictationStatus.Discarded, includeReleased: false);

    private async Task StopAsync(DictationStatus status, bool includeReleased)
    {
        Phrase? listening;
        Phrase[] released;
        Task closing = Task.CompletedTask;
        lock (_gate)
        {
            listening = _listening;
            _listening = null;
            released = includeReleased ? _processing.Where(p => !p.Inserting).ToArray() : [];
            foreach (var phrase in released)
            {
                phrase.IsCancelled = true;
            }

            if (listening is not null)
            {
                listening.IsCancelled = true;
                closing = EnqueueMic(() => CloseMicrophoneAsync(listening));
            }
        }

        // Outside the lock: cancelling runs the waiting continuations inline.
        foreach (var phrase in released)
        {
            await phrase.Cts.CancelAsync().ConfigureAwait(false); // ProcessAsync finishes them as cancelled
        }

        if (listening is null)
        {
            return;
        }

        RaiseStateIfChanged();
        await listening.Cts.CancelAsync().ConfigureAwait(false);
        await closing.ConfigureAwait(false);
        Finish(listening, new DictationOutcome(status, listening.Target)); // no-op if it already failed to open
    }

    /// <summary>On the microphone queue: captures the target and opens the microphone.</summary>
    private async Task OpenAsync(Phrase phrase)
    {
        try
        {
            if (IsCancelled(phrase))
            {
                return; // StopAsync finishes it
            }

            phrase.Target = _resolver.CaptureTarget(locateCaret: false);
            if (phrase.Target is null)
            {
                Finish(phrase, new DictationOutcome(DictationStatus.NoTarget, Target: null));
                return;
            }

            // The hook checked capture when the hold started; the focus may have moved since (spec §8 policy).
            if (!_allows(phrase.Target))
            {
                Finish(phrase, new DictationOutcome(DictationStatus.NotAllowed, Target: null));
                return;
            }

            // The model loads while the user speaks (1–3 s cold): by the release it is usually ready.
            phrase.Prepare = Observed(_voice.PrepareAsync(CancellationToken.None));

            // Never cancelled: a start the worker carried out but whose reply was abandoned would leave the mic open.
            await _voice.StartListeningAsync(CancellationToken.None).ConfigureAwait(false);
            _micOwner = phrase;
            phrase.Opened.TrySetResult(true);

            if (phrase.Target.Control.ElementId is null)
            {
                // UI Automation did not name the field in the quick key-down capture; while the user speaks, ask again
                // with more time, or the insertion cannot tell this field from another of the same page (H2.3).
                var captured = phrase.Target;
                phrase.Refined = Observed(Task.Run(() => Refine(captured)));
            }
        }
        catch (Exception ex)
        {
            Finish(phrase, Failed(phrase, ex));
        }
        finally
        {
            phrase.Opened.TrySetResult(false);
        }
    }

    /// <summary>
    /// On the microphone queue, at the release: records the tail (<see cref="DefaultReleaseTail"/>), then stops keeping
    /// the audio and sends its transcription right away. A phrase cancelled before this point, the tail included, gets its
    /// microphone closed without keeping anything.
    /// </summary>
    private async Task StopKeepingAsync(Phrase phrase)
    {
        if (_micOwner != phrase)
        {
            return; // never opened, or already closed by a cancel
        }

        if (_releaseTail > TimeSpan.Zero && !IsCancelled(phrase))
        {
            try
            {
                await Task.Delay(_releaseTail, _time, phrase.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Esc or another key during the tail: closed below.
            }
        }

        if (IsCancelled(phrase))
        {
            await CloseMicrophoneAsync(phrase).ConfigureAwait(false);
            return;
        }

        _micOwner = null;
        try
        {
            phrase.Stopped = await _voice.StopListeningAsync(keepAudio: true, CancellationToken.None).ConfigureAwait(false);

            // Not cancellable: the worker zeroes a kept phrase only by transcribing it.
            phrase.Transcription = Observed(_voice.TranscribeAsync(phrase.Stopped.Id, CancellationToken.None));
        }
        catch (Exception ex)
        {
            phrase.StopError = ex;
        }
    }

    /// <summary>On the microphone queue: closes the phrase's microphone, if it still holds it, zeroing its audio.</summary>
    private async Task CloseMicrophoneAsync(Phrase phrase)
    {
        if (_micOwner != phrase)
        {
            return;
        }

        _micOwner = null;
        try
        {
            await _voice.StopListeningAsync(keepAudio: false, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsVoiceFailure(ex))
        {
            // A worker that is gone or refuses has no microphone open for us.
        }
    }

    private async Task<DictationOutcome> ProcessAsync(Phrase phrase, Task previous, Task stopping)
    {
        try
        {
            await stopping.ConfigureAwait(false);
            if (phrase.StopError is { } stopError)
            {
                return Finish(phrase, Failed(phrase, stopError));
            }

            if (phrase.Transcription is not { } transcription || phrase.Stopped is not { } stopped)
            {
                // Never opened (Begin already finished it) or cancelled before the release was handled.
                return Finish(phrase, Outcome(phrase, DictationStatus.Cancelled));
            }

            // A failed load explains a missing transcription better than the worker's "no model".
            phrase.Runtime = await phrase.Prepare!.WaitAsync(phrase.Token).ConfigureAwait(false);
            var reply = await transcription.WaitAsync(phrase.Token).ConfigureAwait(false);
            phrase.AudioMs = reply.AudioMs;
            phrase.DecodeMs = reply.DecodeMs;

            await previous.WaitAsync(phrase.Token).ConfigureAwait(false);
            var text = reply.Text.Trim();
            phrase.Hearing = new DictationHearing(
                stopped.PeakLevel, DictationTextCheck.CountWords(text), reply.Quality?.Confidence, reply.Quality?.SpeechMs);
            if (text.Length == 0 || stopped.PeakLevel < SilencePeakLevel)
            {
                return Finish(phrase, Outcome(phrase, DictationStatus.Empty));
            }

            if (stopped.MicrophoneLost)
            {
                // Only the start of the phrase was heard: offered, never typed as if it were all of it.
                return Finish(phrase, Outcome(phrase, DictationStatus.Failed) with
                {
                    Failure = DictationFailure.Voice,
                    VoiceError = VoiceErrorCode.MicrophoneLost,
                    OfferedText = text,
                });
            }

            var doubt = DictationTextCheck.Evaluate(text, reply.Quality);
            if (doubt != DictationDoubt.None)
            {
                // Probably not what was said: the user looks at it before it goes anywhere (H4.1).
                return Finish(phrase, Outcome(phrase, DictationStatus.Doubtful) with { Doubt = doubt, OfferedText = text });
            }

            text = Polish(text);
            await WaitForKeyReleaseAsync(phrase).ConfigureAwait(false);
            if (!TryStartInserting(phrase))
            {
                return Finish(phrase, Outcome(phrase, DictationStatus.Cancelled));
            }

            if (phrase.Refined is { } refining && await refining.ConfigureAwait(false) is { } refined)
            {
                phrase.Target = refined;
            }

            // Seconds passed since the key went down: the user may have clicked another field of the same page.
            // Waiting behind a stuck insertion ends in a cancel, and the text is offered instead of typed late.
            using var turn = new CancellationTokenSource(InsertTurnTimeout, _time);
            var request = new InsertionRequest(phrase.Target!, text, CheckElement: true);
            var insertingSince = _time.GetTimestamp();
            var result = await _insertion.InsertAsync(request, turn.Token).ConfigureAwait(false);
            phrase.InsertMs = _time.GetElapsedTime(insertingSince).TotalMilliseconds;
            return Finish(phrase, Inserted(phrase, result, text));
        }
        catch (OperationCanceledException) when (phrase.Token.IsCancellationRequested)
        {
            return Finish(phrase, Outcome(phrase, DictationStatus.Cancelled));
        }
        catch (Exception ex)
        {
            return Finish(phrase, Failed(phrase, ex));
        }
    }

    private string Polish(string text)
    {
        if (_polish is null)
        {
            return text;
        }

        try
        {
            var polished = _polish(text);
            return string.IsNullOrWhiteSpace(polished) ? text : polished;
        }
        catch (Exception ex)
        {
            Record(EngineFault.From(_time.GetUtcNow(), ex));
            return text;
        }
    }

    private async Task WaitForKeyReleaseAsync(Phrase phrase)
    {
        if (phrase.KeyReleased is not { } released)
        {
            return;
        }

        try
        {
            await released.WaitAsync(KeyReleaseTimeout, _time, phrase.Token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // See KeyReleaseTimeout: insert anyway.
        }
    }

    /// <summary>The same field, now with its UI Automation element; null if it cannot be confirmed as the same one.</summary>
    private ActiveTarget? Refine(ActiveTarget captured)
    {
        ActiveTarget? again;
        try
        {
            again = _resolver.CaptureTargetPatiently();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null; // the insertion then cannot confirm the field and offers the text
        }

        return again is { Control.ElementId: not null } && Operations.FieldMatch.IsSameField(captured, again) ? again : null;
    }

    private static DictationOutcome Inserted(Phrase phrase, InsertionResult result, string text) => result.Status switch
    {
        InsertionStatus.Success => Outcome(phrase, DictationStatus.Inserted) with { Insertion = result.Status },
        InsertionStatus.TargetChanged => Outcome(phrase, DictationStatus.TargetLost) with
        {
            Insertion = result.Status,
            OfferedText = text,
        },
        _ => Outcome(phrase, DictationStatus.Failed) with
        {
            Failure = DictationFailure.Insertion,
            Insertion = result.Status,

            // Offered unless keys already reached the field: then part of it may be there.
            OfferedText = result.InputSent ? null : text,
        },
    };

    /// <summary>Appends a microphone operation; call inside <see cref="_gate"/> so the order is the key-edge order.</summary>
    private Task EnqueueMic(Func<Task> operation)
    {
        var run = _micQueue
            .ContinueWith(_ => operation(), CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default)
            .Unwrap();
        _micQueue = run.ContinueWith(
            static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return run;
    }

    private bool IsCancelled(Phrase phrase)
    {
        lock (_gate)
        {
            return phrase.IsCancelled;
        }
    }

    private bool TryStartInserting(Phrase phrase)
    {
        lock (_gate)
        {
            if (phrase.IsCancelled)
            {
                return false;
            }

            phrase.Inserting = true;
            return true;
        }
    }

    private DictationOutcome Finish(Phrase phrase, DictationOutcome outcome)
    {
        lock (_gate)
        {
            if (phrase.Outcome is { } first)
            {
                return first;
            }

            if (phrase.ReleasedAt != 0)
            {
                outcome = outcome with { TotalMs = _time.GetElapsedTime(phrase.ReleasedAt).TotalMilliseconds };
            }

            phrase.Outcome = outcome;
            if (_listening == phrase)
            {
                _listening = null;
            }

            _processing.Remove(phrase);
        }

        try
        {
            Record(new DictationFinished(
                _time.GetUtcNow(), outcome.Target?.ProcessName ?? string.Empty, outcome.Status, outcome.Failure,
                outcome.VoiceError, outcome.Insertion, outcome.AudioMs, outcome.DecodeMs, outcome.TotalMs,
                outcome.Doubt, outcome.Hearing?.PeakLevel, outcome.Hearing?.Words, outcome.Hearing?.Confidence,
                outcome.Hearing?.SpeechMs, outcome.Truncated, phrase.Runtime, outcome.InsertMs));
            Raise(Finished, outcome);
            RaiseStateIfChanged();
        }
        finally
        {
            phrase.Done.TrySetResult(outcome); // the next phrase inserts once this one is done, whatever happened above
        }

        return outcome;
    }

    private static DictationOutcome Outcome(Phrase phrase, DictationStatus status) =>
        new(status, phrase.Target, AudioMs: phrase.AudioMs, DecodeMs: phrase.DecodeMs, Hearing: phrase.Hearing,
            Truncated: phrase.Stopped?.Truncated ?? false, InsertMs: phrase.InsertMs);

    private DictationOutcome Failed(Phrase phrase, Exception ex)
    {
        var outcome = Outcome(phrase, DictationStatus.Failed);
        switch (ex)
        {
            case VoiceWorkerUnavailableException or IOException:
                return outcome with { Failure = DictationFailure.WorkerUnavailable };
            case TimeoutException:
                return outcome with { Failure = DictationFailure.TimedOut };
            case VoiceRequestException request:
                return outcome with { Failure = DictationFailure.Voice, VoiceError = request.Code };
            default:
                // A bug, not a worker problem: reported, and this phrase ends without inserting anything.
                Record(EngineFault.From(_time.GetUtcNow(), ex));
                return outcome with { Failure = DictationFailure.Unknown };
        }
    }

    private static bool IsVoiceFailure(Exception ex) =>
        ex is VoiceWorkerUnavailableException or VoiceRequestException or TimeoutException or IOException or InvalidDataException;

    /// <summary>Marks a fire-and-forget task's failure as observed; the caller still awaits it when it matters.</summary>
    private static TTask Observed<TTask>(TTask task)
        where TTask : Task
    {
        _ = task.ContinueWith(t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return task;
    }

    /// <summary>
    /// Raises the current state if it is newer than the last one raised. Serialized, and always the latest state: two
    /// threads can never deliver Listening and Idle in reverse order.
    /// </summary>
    private void RaiseStateIfChanged()
    {
        lock (_gate)
        {
            var state = _listening is not null ? DictationState.Listening
                : _processing.Count > 0 ? DictationState.Processing
                : DictationState.Idle;
            if (state != _state)
            {
                _state = state;
                _stateVersion++;
            }
        }

        lock (_raiseGate)
        {
            DictationState latest;
            long version;
            lock (_gate)
            {
                latest = _state;
                version = _stateVersion;
            }

            if (version == _raisedVersion)
            {
                return;
            }

            _raisedVersion = version;
            Raise(StateChanged, latest);
        }
    }

    private void Raise<T>(Action<T>? handler, T value)
    {
        try
        {
            handler?.Invoke(value);
        }
        catch (Exception ex)
        {
            // A faulty subscriber (the ORB) must not stop a dictation.
            Record(EngineFault.From(_time.GetUtcNow(), ex));
        }
    }

    private void Record(DiagnosticEvent diagnostic)
    {
        try
        {
            _sink.Record(diagnostic);
        }
        catch (Exception)
        {
            // A broken diagnostics sink has nowhere to report itself; the dictation must go on without it.
        }
    }

    private sealed class Phrase
    {
        public CancellationTokenSource Cts { get; } = new();

        public CancellationToken Token => Cts.Token;

        /// <summary>True once the microphone is open; false when it never will be for this phrase.</summary>
        public TaskCompletionSource<bool> Opened { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<DictationOutcome> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Written by the microphone operations, read by ProcessAsync after awaiting them.
        public ActiveTarget? Target { get; set; }

        public Task<string>? Prepare { get; set; }

        /// <summary>The engine that heard the phrase (V0.2 H4.2); null until the model answered.</summary>
        public string? Runtime { get; set; }

        /// <summary>A second, patient capture of the target when the first had no UI Automation element.</summary>
        public Task<ActiveTarget?>? Refined { get; set; }

        public CaptureStoppedReply? Stopped { get; set; }

        public Task<TranscriptionReply>? Transcription { get; set; }

        public Exception? StopError { get; set; }

        public Task? KeyReleased { get; set; }

        public long ReleasedAt { get; set; }

        public double AudioMs { get; set; }

        public double DecodeMs { get; set; }

        public DictationHearing? Hearing { get; set; }

        public double? InsertMs { get; set; }

        // Guarded by the session's lock.
        public bool IsCancelled { get; set; }

        public bool Inserting { get; set; }

        public DictationOutcome? Outcome { get; set; }
    }
}
