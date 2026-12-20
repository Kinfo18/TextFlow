using TextFlow.Contracts.Voice;
using TextFlow.VoiceWorker.Audio;
using TextFlow.VoiceWorker.Speech;

namespace TextFlow.VoiceWorker;

/// <summary>
/// The worker side of the protocol: answers the hello, then serves requests in order until told to stop. Loading the
/// model and transcribing are the exceptions: they run on the thread pool and answer when done, so pings and captures
/// go on meanwhile. Audio stays here: the app only gets durations, levels and the transcribed text.
/// </summary>
internal sealed class WorkerLoop : IDisposable
{
    private readonly Stream _pipe;
    private readonly IMicrophones _microphones;
    private readonly ISpeechModels _models;
    private readonly CaptureBuffer _buffer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Lock _modelGate = new();

    /// <summary>Under 0.1 s there is no word to find, and whisper on (almost) nothing invents text.</summary>
    private const int MinTranscribedSamples = VoiceProtocol.SampleRate / 10;

    // whisper's processor is not reentrant, and a model must not be freed while it decodes.
    private readonly SemaphoreSlim _decodeGate = new(1, 1);
    private IMicrophoneCapture? _capture;

    /// <summary>Measured (ADR-0009): every second, 735 → 439 ms per phrase; all the time, 396 ms for twice the energy.</summary>
    private static readonly TimeSpan DefaultKeepAwakeInterval = TimeSpan.FromSeconds(1);

    /// <summary>At the end, for a pass still running (~0.1 s): the model must not be freed under it.</summary>
    private static readonly TimeSpan KeepAwakeStopTimeout = TimeSpan.FromSeconds(1);

    private readonly Func<bool> _isPluggedIn;
    private readonly TimeSpan _keepAwakeInterval;
    private CancellationTokenSource? _keepAwakeStop; // only touched on the pipe loop, and by Dispose after it
    private Task _keepAwake = Task.CompletedTask;

    // Phrases stopped with KeepAudio, by the stop's request id, oldest first, waiting for their TranscribeRequest.
    // Only touched on the pipe loop.
    private readonly List<(long Id, short[] Audio)> _kept = [];
    private Task<ILoadedSpeechModel>? _model;
    private LoadModelRequest? _modelFiles; // the files of _model; its Id is not compared

    /// <param name="isPluggedIn">On battery the GPU is left to sleep while the user speaks.</param>
    public WorkerLoop(
        Stream pipe, IMicrophones microphones, ISpeechModels models, CaptureBuffer? buffer = null,
        Func<bool>? isPluggedIn = null, TimeSpan? keepAwakeInterval = null)
    {
        _isPluggedIn = isPluggedIn ?? MainsPower.IsOn;
        _keepAwakeInterval = keepAwakeInterval ?? DefaultKeepAwakeInterval;
        _pipe = pipe;
        _microphones = microphones;
        _models = models;
        _buffer = buffer ?? new CaptureBuffer();
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await VoiceFrame.ReadAsync(_pipe, cancellationToken).ConfigureAwait(false) is not HelloMessage hello
                || hello.ProtocolVersion != VoiceProtocol.Version)
            {
                return WorkerExitCode.ProtocolError;
            }

            await SendAsync(new ReadyMessage(VoiceProtocol.Version, Environment.ProcessId), cancellationToken).ConfigureAwait(false);

            while (true)
            {
                switch (await VoiceFrame.ReadAsync(_pipe, cancellationToken).ConfigureAwait(false))
                {
                    case null: // TextFlow closed the pipe
                    case ShutdownMessage:
                        return WorkerExitCode.Ok;
                    case LoadModelRequest load:
                        _ = ReplyWhenLoadedAsync(load, cancellationToken);
                        break;
                    case TranscribeRequest transcribe:
                        _ = ReplyWhenTranscribedAsync(transcribe, TakeKept(transcribe.AudioId), cancellationToken);
                        break;
                    case VoiceRequest request:
                        await SendAsync(Handle(request), cancellationToken).ConfigureAwait(false);
                        break;
                    default:
                        return WorkerExitCode.ProtocolError;
                }
            }
        }
        catch (InvalidDataException)
        {
            return WorkerExitCode.ProtocolError;
        }
        catch (IOException)
        {
            return WorkerExitCode.PipeBroken;
        }
        catch (OperationCanceledException)
        {
            return WorkerExitCode.ParentGone;
        }
    }

    public void Dispose()
    {
        StopKeepingAwake();
        var passEnded = _keepAwake.Wait(KeepAwakeStopTimeout); // never faults
        _capture?.Dispose();
        _capture = null;
        _buffer.Clear();
        foreach (var (_, audio) in _kept)
        {
            Array.Clear(audio);
        }

        _kept.Clear();

        // A load still running finishes on its own (native code cannot be interrupted); the process is ending anyway.
        // Nor is the model freed under a pass that got stuck: Windows frees it with the process.
        if (passEnded)
        {
            _model?.ContinueWith(
                load => load.Result.Dispose(),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        _model = null;
    }

    private VoiceReply Handle(VoiceRequest request)
    {
        try
        {
            return request switch
            {
                PingRequest => new PongReply(request.Id),
                ListMicrophonesRequest => new MicrophonesReply(request.Id, _microphones.List()),
                StartCaptureRequest start => StartCapture(start),
                CaptureLevelRequest when _capture is null => new ErrorReply(request.Id, VoiceErrorCode.NotCapturing),
                CaptureLevelRequest => new CaptureLevelReply(request.Id, _buffer.TakeRecentPeak()),
                StopCaptureRequest stop => StopCapture(stop),
                _ => new ErrorReply(request.Id, VoiceErrorCode.UnknownRequest),
            };
        }
        catch (MicrophoneException ex)
        {
            return new ErrorReply(request.Id, ex.Code);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A bug or an unexpected driver error answers this request instead of crashing the worker mid-dictation.
            return new ErrorReply(request.Id, VoiceErrorCode.Unknown);
        }
    }

    private CaptureStartedReply StartCapture(StartCaptureRequest request)
    {
        StopKeepingAwake();

        // The app gave up on an earlier start (timeout): close that one instead of refusing, never leave it open.
        if (_capture is { } stale)
        {
            _capture = null;
            stale.Dispose();
        }

        // Kept phrases stay: the user may press again before their TranscribeRequest arrives.
        _buffer.Clear();
        _capture = _microphones.Start(request.MicrophoneId, _buffer);
        StartKeepingAwake();
        return new CaptureStartedReply(request.Id, _capture.Name);
    }

    private VoiceReply StopCapture(StopCaptureRequest request)
    {
        StopKeepingAwake();
        if (_capture is not { } capture)
        {
            return new ErrorReply(request.Id, VoiceErrorCode.NotCapturing);
        }

        _capture = null;
        try
        {
            var intact = capture.Stop();
            if (request.KeepAudio)
            {
                Keep(request.Id, _buffer.ToArray()); // in memory only, until its TranscribeRequest (ADR-0006)
            }

            return new CaptureStoppedReply(
                request.Id, _buffer.DurationMs, _buffer.PeakLevel, _buffer.Truncated, MicrophoneLost: !intact);
        }
        finally
        {
            capture.Dispose();
            _buffer.Clear();
        }
    }

    private void StartKeepingAwake()
    {
        var stop = new CancellationTokenSource();
        _keepAwakeStop = stop;
        var previous = _keepAwake;
        _keepAwake = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            await KeepAwakeAsync(stop.Token).ConfigureAwait(false);
        });
    }

    private void StopKeepingAwake()
    {
        _keepAwakeStop?.Cancel(); // not disposed: without a timer it holds nothing native
        _keepAwakeStop = null;
    }

    /// <summary>
    /// While the user speaks, keeps the GPU from dropping to its idle clocks, so the phrase is decoded at full speed from
    /// the release on. A pass already running then delays the phrase ~0.1 s at most. Never faults: it is only an aid.
    /// </summary>
    private async Task KeepAwakeAsync(CancellationToken stop)
    {
        try
        {
            // The longest capture bounds it, in case the app never sends the stop.
            for (var left = TimeSpan.FromSeconds(VoiceProtocol.MaxCaptureSeconds); left > TimeSpan.Zero; left -= _keepAwakeInterval)
            {
                if (_isPluggedIn() && !await KeepAwakeOnceAsync(stop).ConfigureAwait(false))
                {
                    return;
                }

                await Task.Delay(_keepAwakeInterval, stop).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Stopped, or the engine failed: the phrase's own transcription says so if it matters.
        }
    }

    /// <returns>False when the engine has nothing to wake.</returns>
    private async Task<bool> KeepAwakeOnceAsync(CancellationToken stop)
    {
        // Busy means a phrase is being decoded (or a model freed): the GPU is awake already.
        if (!await _decodeGate.WaitAsync(TimeSpan.Zero, stop).ConfigureAwait(false))
        {
            return true;
        }

        try
        {
            Task<ILoadedSpeechModel>? load;
            lock (_modelGate)
            {
                load = _model;
            }

            // Still loading: that wakes it too. The gate is held, so this model is not freed meanwhile. A started pass is
            // not cancelled: native code is left to finish its ~0.1 s.
            return load is not { IsCompletedSuccessfully: true }
                || await load.Result.KeepAwakeAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _decodeGate.Release();
        }
    }

    private void Keep(long id, short[] audio)
    {
        // The app always transcribes what it kept, so more than a few waiting means replies were lost: drop the oldest.
        while (_kept.Count >= VoiceProtocol.MaxKeptPhrases)
        {
            Array.Clear(_kept[0].Audio);
            _kept.RemoveAt(0);
        }

        _kept.Add((id, audio));
    }

    /// <summary>Removes and returns the phrase kept by the stop with that id, or null.</summary>
    private short[]? TakeKept(long id)
    {
        var index = _kept.FindIndex(k => k.Id == id);
        if (index < 0)
        {
            return null;
        }

        var audio = _kept[index].Audio;
        _kept.RemoveAt(index);
        return audio;
    }

    private async Task ReplyWhenTranscribedAsync(TranscribeRequest request, short[]? audio, CancellationToken cancellationToken)
    {
        VoiceReply reply;
        try
        {
            reply = await TranscribeAsync(request, audio, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reply = new ErrorReply(request.Id, VoiceErrorCode.Unknown);
        }
        finally
        {
            if (audio is not null)
            {
                Array.Clear(audio);
            }
        }

        try
        {
            await SendAsync(reply, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The pipe is gone: the loop sees it too and ends the worker.
        }
    }

    private async Task<VoiceReply> TranscribeAsync(TranscribeRequest request, short[]? audio, CancellationToken cancellationToken)
    {
        if (audio is null)
        {
            return new ErrorReply(request.Id, VoiceErrorCode.NoAudio);
        }

        if (audio.Length < MinTranscribedSamples)
        {
            return new TranscriptionReply(request.Id, string.Empty, audio.Length * 1000.0 / VoiceProtocol.SampleRate, 0);
        }

        Task<ILoadedSpeechModel>? load;
        lock (_modelGate)
        {
            load = _model;
        }

        if (load is null)
        {
            return new ErrorReply(request.Id, VoiceErrorCode.ModelNotLoaded);
        }

        ILoadedSpeechModel model;
        try
        {
            model = await load.ConfigureAwait(false); // a load still running: the phrase waits for it
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ErrorReply(request.Id, VoiceErrorCode.ModelNotLoaded); // the load's own reply said why
        }

        var samples = new float[audio.Length];
        try
        {
            for (var i = 0; i < audio.Length; i++)
            {
                samples[i] = audio[i] / 32768f;
            }

            await _decodeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                lock (_modelGate)
                {
                    if (_model != load)
                    {
                        return new ErrorReply(request.Id, VoiceErrorCode.ModelNotLoaded); // replaced and freed meanwhile
                    }
                }

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var heard = await model.TranscribeAsync(samples, request.Prompt, cancellationToken).ConfigureAwait(false);
                return new TranscriptionReply(
                    request.Id, heard.Text, audio.Length * 1000.0 / VoiceProtocol.SampleRate, watch.Elapsed.TotalMilliseconds, heard.Quality);
            }
            finally
            {
                _decodeGate.Release();
            }
        }
        finally
        {
            Array.Clear(samples);
        }
    }

    private async Task ReplyWhenLoadedAsync(LoadModelRequest request, CancellationToken cancellationToken)
    {
        VoiceReply reply;
        try
        {
            var (load, joined) = LoadOnce(request);
            var model = await load.ConfigureAwait(false);
            reply = joined
                ? new ModelLoadedReply(request.Id, model.Runtime, 0, 0, WasLoaded: true)
                : new ModelLoadedReply(request.Id, model.Runtime, model.LoadMs, model.WarmupMs, WasLoaded: false, model.GpuFailure);
        }
        catch (SpeechModelException ex)
        {
            reply = new ErrorReply(request.Id, ex.Code);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reply = new ErrorReply(request.Id, VoiceErrorCode.Unknown);
        }

        try
        {
            await SendAsync(reply, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // The pipe is gone: the loop sees it too and ends the worker.
        }
    }

    /// <summary>The load of that model: the one already done or running (<c>joined</c>), or a new one.</summary>
    private (Task<ILoadedSpeechModel> Load, bool Joined) LoadOnce(LoadModelRequest request)
    {
        lock (_modelGate)
        {
            if (_model is { IsFaulted: false, IsCanceled: false } current && SameFiles(_modelFiles, request))
            {
                return (current, true);
            }

            var previous = _model;
            _modelFiles = request;
            _model = Task.Run(async () =>
            {
                if (previous is not null)
                {
                    // Another model file: free the old one first, there is no VRAM for both; never mid-decode.
                    await _decodeGate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        (await previous.ConfigureAwait(false)).Dispose();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // It never loaded: nothing to free.
                    }
                    finally
                    {
                        _decodeGate.Release();
                    }
                }

                return _models.Load(request);
            });
            return (_model, false);
        }
    }

    private static bool SameFiles(LoadModelRequest? loaded, LoadModelRequest request) =>
        loaded is not null && loaded.ModelPath == request.ModelPath && loaded.GpuPackPath == request.GpuPackPath
        && loaded.CpuModelPath == request.CpuModelPath;

    /// <summary>Whole frames only, one at a time: the loop and a finished model load both answer on this pipe.</summary>
    private async Task SendAsync(VoiceMessage message, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await VoiceFrame.WriteAsync(_pipe, message, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
