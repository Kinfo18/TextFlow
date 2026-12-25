using System.Collections.Concurrent;
using TextFlow.Contracts.Insertion;
using TextFlow.Contracts.Targeting;
using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Core.Tests.Engine;
using TextFlow.Core.Tests.Voice;
using TextFlow.Core.Voice;

namespace TextFlow.Core.Tests.Dictation;

/// <summary>V0.2 H2.1: the dictation state machine, from key down to text in the captured field.</summary>
public sealed class DictationSessionTests
{
    private static readonly ActiveTarget Chrome = FakeResolver.Notepad with
    {
        WindowHandle = 0x9999, ProcessName = "chrome.exe", ProcessId = 300,
    };

    /// <summary>A field UI Automation named at once: no second, patient capture while speaking.</summary>
    private static readonly ActiveTarget NamedNotepad = FakeResolver.Notepad with
    {
        Control = FakeResolver.Notepad.Control with { ElementId = "7" },
    };

    private readonly FakeDictationVoice _voice = new();
    private readonly FakeResolver _resolver = new();
    private readonly FakeInsertion _insertion = new();
    private readonly ListSink _sink = new();
    private readonly List<DictationOutcome> _finished = [];
    private readonly List<DictationState> _states = [];
    private readonly DictationSession _session;
    private int _finishedCount;

    public DictationSessionTests()
    {
        // No release tail here: these tests are about the order of things, the tail has its own below.
        _session = new DictationSession(_voice, _resolver, _insertion, _sink, releaseTail: TimeSpan.Zero);
        _session.Finished += outcome => Interlocked.Increment(ref _finishedCount);
        _session.Finished += outcome =>
        {
            lock (_finished)
            {
                _finished.Add(outcome);
            }
        };
        _session.StateChanged += state =>
        {
            lock (_states)
            {
                _states.Add(state);
            }
        };
    }

    [Fact]
    public async Task Phrase_IsTranscribed_AndInsertedTrimmed_IntoTheCapturedField()
    {
        _voice.Text = "  hola mundo ";

        Assert.True(await _session.BeginAsync());
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationStatus.Inserted, outcome!.Status);
        var request = Assert.Single(_insertion.Requests);
        Assert.Equal("hola mundo", request.Text);
        Assert.Same(FakeResolver.Notepad, request.Target);
        Assert.True(request.CheckElement); // seconds passed since the capture
        Assert.Equal(["prepare", "start", "stop keep", "transcribe"], _voice.Calls);
        Assert.Equal([DictationState.Listening, DictationState.Processing, DictationState.Idle], _states);
        Assert.Equal(DictationState.Idle, _session.State);
    }

    [Fact]
    public async Task Target_IsCapturedOnKeyDown_WithoutTheCaretLookup()
    {
        _resolver.Target = NamedNotepad;
        await _session.BeginAsync();
        _resolver.Target = Chrome; // the user clicked elsewhere while speaking

        await _session.EndAsync();

        Assert.Same(NamedNotepad, Assert.Single(_insertion.Requests).Target);
        Assert.Equal([false], _resolver.CaretLookups);
    }

    [Fact]
    public async Task TargetChanged_InsertsNowhereElse_AndOffersTheText()
    {
        _insertion.NextStatus = InsertionStatus.TargetChanged;

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationStatus.TargetLost, outcome!.Status);
        Assert.Equal("hola", outcome.OfferedText);
        Assert.Same(FakeResolver.Notepad, Assert.Single(_insertion.Requests).Target);
    }

    [Fact]
    public async Task InsertionFailure_BeforeAnyKey_OffersTheText()
    {
        _insertion.NextStatus = InsertionStatus.ClipboardConflict;

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal((DictationStatus.Failed, DictationFailure.Insertion), (outcome!.Status, outcome.Failure));
        Assert.Equal(InsertionStatus.ClipboardConflict, outcome.Insertion);
        Assert.Equal("hola", outcome.OfferedText);
    }

    /// <summary>The hook allowed the hold, but the field captured afterwards is a password field or excluded.</summary>
    [Fact]
    public async Task TargetThePolicyRefuses_RecordsNothing()
    {
        var session = new DictationSession(_voice, _resolver, _insertion, _sink, allows: _ => false);
        var finished = new List<DictationOutcome>();
        session.Finished += finished.Add;

        Assert.False(await session.BeginAsync());
        Assert.Null(await session.EndAsync());

        var outcome = Assert.Single(finished);
        Assert.Equal(DictationStatus.NotAllowed, outcome.Status);
        Assert.Null(outcome.Target);
        Assert.Empty(_voice.Calls);
        Assert.Empty(_insertion.Requests);
    }

    /// <summary>The quick key-down capture had no UI Automation element: a patient one while speaking fills it in.</summary>
    [Fact]
    public async Task TargetWithoutElement_IsRefinedWhileSpeaking()
    {
        SecondCaptureFinds(NamedNotepad);

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationStatus.Inserted, outcome!.Status);
        Assert.Same(NamedNotepad, Assert.Single(_insertion.Requests).Target);
    }

    private void SecondCaptureFinds(ActiveTarget target) => _resolver.DuringCapture = () =>
    {
        if (_resolver.Captures == 2)
        {
            _resolver.Target = target;
        }
    };

    [Fact]
    public async Task RefinedCaptureOfAnotherWindow_KeepsTheOriginalTarget()
    {
        SecondCaptureFinds(Chrome with { Control = Chrome.Control with { ElementId = "7" } });

        await _session.BeginAsync();
        await _session.EndAsync();

        Assert.Same(FakeResolver.Notepad, Assert.Single(_insertion.Requests).Target);
    }

    [Fact]
    public async Task NothingFocused_RecordsNothing()
    {
        _resolver.Target = null;

        Assert.False(await _session.BeginAsync());
        var end = await _session.EndAsync();

        Assert.Null(end);
        Assert.Equal(DictationStatus.NoTarget, Assert.Single(_finished).Status);
        Assert.Empty(_voice.Calls);
        Assert.Equal(DictationState.Idle, _session.State);
    }

    [Fact]
    public async Task Silence_InsertsNothing()
    {
        _voice.Text = "   ";

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationStatus.Empty, outcome!.Status);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Cancel_WhileListening_ClosesTheMicWithoutKeepingTheAudio()
    {
        await _session.BeginAsync();

        await _session.CancelAsync();
        var end = await _session.EndAsync();

        Assert.Null(end);
        Assert.Equal(DictationStatus.Cancelled, Assert.Single(_finished).Status);
        Assert.Equal(["prepare", "start", "stop drop"], _voice.Calls);
        Assert.Empty(_insertion.Requests);
        Assert.Equal(DictationState.Idle, _session.State);
    }

    [Fact]
    public async Task Discard_ATap_InsertsNothing()
    {
        await _session.BeginAsync();

        await _session.DiscardAsync();

        Assert.Equal(DictationStatus.Discarded, Assert.Single(_finished).Status);
        Assert.Equal("stop drop", _voice.Calls[^1]);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Cancel_BeforeTheMicOpened_StillClosesItOnceOpen()
    {
        var opening = _voice.HoldStart();
        var begin = _session.BeginAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Contains("start"), "the microphone is opening");

        var cancel = _session.CancelAsync();
        opening.SetResult();
        await begin;
        await cancel;

        Assert.Equal(["prepare", "start", "stop drop"], _voice.Calls);
        Assert.Equal(DictationStatus.Cancelled, Assert.Single(_finished).Status);
    }

    [Fact]
    public async Task Cancel_BeforeTheMicIsAskedFor_NeverOpensIt()
    {
        var opening = _voice.HoldStart();
        var begin1 = _session.BeginAsync(); // the first phrase holds the microphone queue…
        await Eventually.TrueAsync(() => _voice.Calls.Contains("start"), "the first microphone is opening");
        var cancel1 = _session.CancelAsync();
        var begin2 = _session.BeginAsync(); // …so this one is still waiting when it is cancelled

        var cancel2 = _session.CancelAsync();
        opening.SetResult();
        await Task.WhenAll(begin1, begin2, cancel1, cancel2).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(await begin2);
        Assert.Equal(2, _finishedCount);
        Assert.Equal(1, _voice.Calls.Count(c => c == "start"));
    }

    [Fact]
    public async Task Cancel_WhileTranscribing_InsertsNothing()
    {
        var transcribing = _voice.HoldTranscribe();
        await _session.BeginAsync();
        var end = _session.EndAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Contains("transcribe"), "the transcription was sent");

        await _session.CancelAsync();
        transcribing.SetResult(new TranscriptionReply(0, "hola", 1000, 400));
        var outcome = await end;

        Assert.Equal(DictationStatus.Cancelled, outcome!.Status);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Cancel_WhileTyping_LetsTheInsertionFinish()
    {
        _insertion.HoldAfterDelivery = new TaskCompletionSource();
        await _session.BeginAsync();
        var end = _session.EndAsync();
        await _insertion.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await _session.CancelAsync();
        _insertion.HoldAfterDelivery.SetResult();
        var outcome = await end;

        Assert.Equal(DictationStatus.Inserted, outcome!.Status);
    }

    [Fact]
    public async Task CancelThenPressAgain_WhileTheOldMicIsStillOpening_ClosesItBeforeTheNewOneOpens()
    {
        var opening = _voice.HoldStart();
        var begin1 = _session.BeginAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Contains("start"), "the first microphone is opening");
        var end1 = _session.EndAsync(); // released before the microphone finished opening
        await _session.CancelAsync();
        var begin2 = _session.BeginAsync();

        opening.SetResult();
        await Task.WhenAll(begin1, begin2);
        var outcome1 = await end1;
        var outcome2 = await _session.EndAsync();

        Assert.Equal(["prepare", "start", "stop drop", "prepare", "start", "stop keep", "transcribe"], _voice.Calls);
        Assert.Equal(DictationStatus.Cancelled, outcome1!.Status);
        Assert.Equal(DictationStatus.Inserted, outcome2!.Status);
    }

    [Fact]
    public async Task CancelAfterTheStop_StillTranscribesThatAudio_SoTheWorkerZeroesIt()
    {
        var transcribing = _voice.HoldTranscribe();
        await _session.BeginAsync();
        var end = _session.EndAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Contains("transcribe"), "the transcription was sent");

        await _session.CancelAsync();
        var outcome = await end;

        Assert.Equal(DictationStatus.Cancelled, outcome!.Status);
        Assert.Equal(_voice.StopIds, _voice.TranscribedIds); // the kept audio was named and consumed
        transcribing.SetResult(new TranscriptionReply(0, "hola", 1000, 400));
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Silence_IsNotSentToTheField_EvenIfWhisperInventsText()
    {
        _voice.PeakLevel = 0.002;
        _voice.Text = "Subtítulos realizados por la comunidad";

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationStatus.Empty, outcome!.Status);
        Assert.Empty(_insertion.Requests);
        Assert.Single(_voice.TranscribedIds); // still transcribed, so the worker forgets it
    }

    [Fact]
    public async Task DoubtfulText_IsOffered_NotTyped_AndTheReasonIsLogged()
    {
        _voice.Text = "Sous-titrage Société Radio-Canada";

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal((DictationStatus.Doubtful, DictationDoubt.KnownInvention), (outcome!.Status, outcome.Doubt));
        Assert.Equal("Sous-titrage Société Radio-Canada", outcome.OfferedText);
        Assert.Empty(_insertion.Requests);
        var finished = Assert.Single(_sink.Events.OfType<DictationFinished>());
        Assert.Equal((DictationStatus.Doubtful, DictationDoubt.KnownInvention), (finished.Status, finished.Doubt));
        Assert.DoesNotContain("Radio", finished.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLogSaysWhichEngineHeardThePhrase()
    {
        _voice.Runtime = VoiceRuntimes.ParakeetCpu;

        await _session.BeginAsync();
        await _session.EndAsync();

        Assert.Equal(VoiceRuntimes.ParakeetCpu, Assert.Single(_sink.Events.OfType<DictationFinished>()).Runtime);
    }

    [Fact]
    public async Task LowConfidence_IsOffered_NotTyped()
    {
        _voice.Quality = new TranscriptionQuality(0.5, 900);

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal((DictationStatus.Doubtful, DictationDoubt.LowConfidence), (outcome!.Status, outcome.Doubt));
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task HeldPastTheLongestPhrase_IsInserted_AndSaysItWasCut()
    {
        _voice.Truncated = true;

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal((DictationStatus.Inserted, true), (outcome!.Status, outcome.Truncated));
        Assert.True(Assert.Single(_sink.Events.OfType<DictationFinished>()).Truncated);
    }

    [Fact]
    public async Task EndedWithTheKeyDown_InsertsOnlyOnceItIsReleased()
    {
        var released = new TaskCompletionSource();

        await _session.BeginAsync();
        var ending = _session.EndAsync(released.Task);
        await Task.Delay(100);
        Assert.False(ending.IsCompleted);
        Assert.Empty(_insertion.Requests);

        released.SetResult();
        Assert.Equal(DictationStatus.Inserted, (await ending)!.Status);
        Assert.Single(_insertion.Requests);
    }

    [Fact]
    public async Task EndedWithTheKeyDown_CanStillBeCancelled()
    {
        await _session.BeginAsync();
        var ending = _session.EndAsync(new TaskCompletionSource().Task);
        await _session.CancelAsync();

        Assert.Equal(DictationStatus.Cancelled, (await ending)!.Status);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task KeyReleaseNeverSeen_InsertsAnyway()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var session = new DictationSession(_voice, _resolver, _insertion, _sink, time);

        await session.BeginAsync();
        var ending = session.EndAsync(new TaskCompletionSource().Task);
        for (var i = 0; i < 100 && !ending.IsCompleted; i++)
        {
            time.Advance(DictationSession.KeyReleaseTimeout); // the wait may not have started yet
            await Task.Delay(20);
        }

        Assert.Equal(DictationStatus.Inserted, (await ending)!.Status);
    }

    [Fact]
    public async Task Release_KeepsRecordingTheTail_BeforeStopping()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var session = new DictationSession(_voice, _resolver, _insertion, _sink, time);

        await session.BeginAsync();
        var ending = session.EndAsync();
        await Task.Delay(100);
        Assert.DoesNotContain("stop keep", _voice.Calls); // the last syllable may still be coming in

        time.Advance(DictationSession.DefaultReleaseTail);

        Assert.Equal(DictationStatus.Inserted, (await ending)!.Status);
        Assert.Contains("stop keep", _voice.Calls);
    }

    [Fact]
    public async Task CancelDuringTheTail_ClosesTheMicrophone_WithoutKeepingTheAudio()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var session = new DictationSession(_voice, _resolver, _insertion, _sink, time);

        await session.BeginAsync();
        var ending = session.EndAsync();
        await Task.Delay(50);
        await session.CancelAsync();

        Assert.Equal(DictationStatus.Cancelled, (await ending.WaitAsync(TimeSpan.FromSeconds(5)))!.Status);
        Assert.Contains("stop drop", _voice.Calls);
        Assert.DoesNotContain("stop keep", _voice.Calls);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Diagnostics_SayHowWellItWasHeard()
    {
        _voice.Text = "dos palabras";
        _voice.Quality = new TranscriptionQuality(0.9, 800);

        await _session.BeginAsync();
        await _session.EndAsync();

        var finished = Assert.Single(_sink.Events.OfType<DictationFinished>());
        Assert.Equal((0.5, 2, 0.9, 800.0),
            (finished.PeakLevel, finished.Words, finished.Confidence, finished.SpeechMs));
    }

    [Fact]
    public async Task MicrophoneLostMidPhrase_OffersThePartialText_WithoutTypingIt()
    {
        _voice.MicrophoneLost = true;

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal((DictationStatus.Failed, VoiceErrorCode.MicrophoneLost), (outcome!.Status, outcome.VoiceError));
        Assert.Equal("hola", outcome.OfferedText);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Polish_ChangesWhatIsTyped_AndWhatIsOffered()
    {
        var session = new DictationSession(_voice, _resolver, _insertion, _sink, polish: text => text + " pulido");

        await session.BeginAsync();
        await session.EndAsync();
        _insertion.NextStatus = InsertionStatus.TargetChanged;
        await session.BeginAsync();
        var lost = await session.EndAsync();

        Assert.All(_insertion.Requests, r => Assert.Equal("hola pulido", r.Text));
        Assert.Equal("hola pulido", lost!.OfferedText);
    }

    [Fact]
    public async Task PolishThatFails_OrLeavesNothing_TypesTheTextAsHeard()
    {
        var failing = new DictationSession(_voice, _resolver, _insertion, _sink, polish: _ => throw new InvalidOperationException("x"));
        var blank = new DictationSession(_voice, _resolver, _insertion, _sink, polish: _ => " ");

        foreach (var session in new[] { failing, blank })
        {
            await session.BeginAsync();
            Assert.Equal(DictationStatus.Inserted, (await session.EndAsync())!.Status);
        }

        Assert.Equal(["hola", "hola"], _insertion.Requests.Select(r => r.Text));
        Assert.Equal(nameof(InvalidOperationException), Assert.Single(_sink.Events.OfType<EngineFault>()).ExceptionType);
    }

    [Fact]
    public async Task BrokenDiagnosticsSink_DoesNotBlockTheNextPhrase()
    {
        var session = new DictationSession(_voice, _resolver, _insertion, new ThrowingSink());

        await session.BeginAsync();
        var first = await session.EndAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await session.BeginAsync();
        var second = await session.EndAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([DictationStatus.Inserted, DictationStatus.Inserted], new[] { first!.Status, second!.Status });
    }

    [Fact]
    public async Task ReleaseAndCancelRacing_FinishEachPhraseOnce_AndNeverLeaveTheMicOpen()
    {
        for (var i = 0; i < 200; i++)
        {
            await _session.BeginAsync();
            var end = Task.Run(() => _session.EndAsync());
            var cancel = Task.Run(_session.CancelAsync);
            await Task.WhenAll(end, cancel).WaitAsync(TimeSpan.FromSeconds(5));
        }

        await Eventually.TrueAsync(() => Volatile.Read(ref _finishedCount) == 200, "every phrase finished");
        var calls = _voice.Calls;
        Assert.Equal(calls.Count(c => c == "start"), calls.Count(c => c.StartsWith("stop", StringComparison.Ordinal)));
        Assert.Equal(calls.Count(c => c == "stop keep"), calls.Count(c => c == "transcribe"));
        Assert.Equal(DictationState.Idle, _session.State);
    }

    [Fact]
    public async Task SecondBegin_WhileListening_IsRefused()
    {
        _resolver.Target = NamedNotepad;
        await _session.BeginAsync();

        Assert.False(await _session.BeginAsync());
        Assert.Equal(1, _resolver.Captures);
    }

    [Fact]
    public async Task OverlappingPhrases_InsertInTheOrderTheyWereSpoken()
    {
        var first = _voice.HoldTranscribe();
        var second = _voice.HoldTranscribe();

        await _session.BeginAsync();
        var end1 = _session.EndAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Count(c => c == "transcribe") == 1, "phrase 1 is transcribing");
        Assert.True(await _session.BeginAsync()); // pressed again while the first is still processing
        Assert.Equal(DictationState.Listening, _session.State);
        var end2 = _session.EndAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Count(c => c == "transcribe") == 2, "phrase 2 is transcribing");

        second.SetResult(new TranscriptionReply(0, "dos", 500, 300)); // the later phrase decodes first…
        await Task.Delay(50);
        Assert.Empty(_insertion.Requests); // …but waits for the earlier one
        first.SetResult(new TranscriptionReply(0, "uno", 500, 300));
        await Task.WhenAll(end1, end2);

        Assert.Equal(["uno", "dos"], _insertion.Requests.Select(r => r.Text));
        Assert.Equal(DictationState.Idle, _session.State);
    }

    [Fact]
    public async Task FailedEarlierPhrase_DoesNotBlockTheNextOne()
    {
        var first = _voice.HoldTranscribe();
        await _session.BeginAsync();
        var end1 = _session.EndAsync();
        await Eventually.TrueAsync(() => _voice.Calls.Contains("transcribe"), "phrase 1 is transcribing");
        await _session.BeginAsync();
        var end2 = _session.EndAsync();

        first.SetException(new VoiceWorkerUnavailableException());
        var outcomes = await Task.WhenAll(end1, end2);

        Assert.Equal([DictationStatus.Failed, DictationStatus.Inserted], outcomes.Select(o => o!.Status));
    }

    [Fact]
    public async Task WorkerDown_OnKeyDown_FailsWithoutInserting()
    {
        _voice.StartError = new VoiceWorkerUnavailableException();

        Assert.False(await _session.BeginAsync());

        var outcome = Assert.Single(_finished);
        Assert.Equal((DictationStatus.Failed, DictationFailure.WorkerUnavailable), (outcome.Status, outcome.Failure));
        Assert.Null(await _session.EndAsync());
        Assert.Equal(DictationState.Idle, _session.State);
    }

    [Fact]
    public async Task WorkerCrash_WhileTranscribing_FailsWithoutInserting()
    {
        _voice.TranscribeError = new VoiceWorkerUnavailableException();

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal((DictationStatus.Failed, DictationFailure.WorkerUnavailable), (outcome!.Status, outcome.Failure));
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task HungWorker_IsATimeout()
    {
        _voice.TranscribeError = new TimeoutException();

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationFailure.TimedOut, outcome!.Failure);
    }

    [Theory]
    [InlineData(VoiceErrorCode.MicrophoneAccessDenied)]
    [InlineData(VoiceErrorCode.NoMicrophone)]
    public async Task MicrophoneRefused_SaysWhy(VoiceErrorCode code)
    {
        _voice.StartError = new VoiceRequestException(code);

        await _session.BeginAsync();

        var outcome = Assert.Single(_finished);
        Assert.Equal((DictationFailure.Voice, code), (outcome.Failure, outcome.VoiceError));
    }

    [Fact]
    public async Task ModelThatCannotLoad_SaysWhy_RatherThanNoModel()
    {
        _voice.PrepareError = new VoiceRequestException(VoiceErrorCode.NoGpu);
        _voice.TranscribeError = new VoiceRequestException(VoiceErrorCode.ModelNotLoaded);

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(VoiceErrorCode.NoGpu, outcome!.VoiceError);
        Assert.Empty(_insertion.Requests);
    }

    [Fact]
    public async Task Diagnostics_AreContentFree_AndCarryTheTimings()
    {
        _voice.Text = "algo privado";

        await _session.BeginAsync();
        await _session.EndAsync();

        var finished = Assert.Single(_sink.Events.OfType<DictationFinished>());
        Assert.Equal(("notepad.exe", DictationStatus.Inserted, 1000.0, 400.0),
            (finished.TargetProcess, finished.Status, finished.AudioMs, finished.DecodeMs));
        Assert.DoesNotContain("privado", finished.ToString(), StringComparison.Ordinal);
    }

    /// <summary>V0.2 H2.5: whatever the end of a phrase, nothing that reaches the log file quotes it.</summary>
    [Theory]
    [InlineData(DictationStatus.Inserted)]
    [InlineData(DictationStatus.Empty)]
    [InlineData(DictationStatus.Doubtful)]
    [InlineData(DictationStatus.TargetLost)]
    [InlineData(DictationStatus.Failed)]
    public async Task TheLogNeverQuotesThePhrase_HoweverItEnds(DictationStatus end)
    {
        _voice.Text = "algo privado";
        switch (end)
        {
            case DictationStatus.Empty:
                _voice.PeakLevel = 0;
                break;
            case DictationStatus.Doubtful:
                _voice.Quality = new TranscriptionQuality(0.5, 900);
                break;
            case DictationStatus.TargetLost:
                _insertion.NextStatus = InsertionStatus.TargetChanged;
                break;
            case DictationStatus.Failed:
                _voice.TranscribeError = new InvalidOperationException("algo privado");
                break;
        }

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(end, outcome!.Status);
        Assert.Equal(end, Assert.Single(_sink.Events.OfType<DictationFinished>()).Status);
        Assert.All(_sink.Events, e => Assert.DoesNotContain(
            "privado", System.Text.Json.JsonSerializer.Serialize(e, e.GetType()), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Diagnostics_SayHowLongTheInsertionTook()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var session = new DictationSession(_voice, _resolver, _insertion, _sink, time, releaseTail: TimeSpan.Zero);
        _insertion.HoldAfterDelivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await session.BeginAsync();
        var ending = session.EndAsync();
        await _insertion.Delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromMilliseconds(120));
        _insertion.HoldAfterDelivery.SetResult();
        await ending;

        Assert.Equal(120, Assert.Single(_sink.Events.OfType<DictationFinished>()).InsertMs);
    }

    [Fact]
    public async Task Diagnostics_HaveNoInsertionTime_WhenNothingWasTyped()
    {
        _voice.Text = string.Empty;

        await _session.BeginAsync();
        await _session.EndAsync();

        Assert.Null(Assert.Single(_sink.Events.OfType<DictationFinished>()).InsertMs);
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotStopTheDictation()
    {
        _session.StateChanged += _ => throw new InvalidOperationException("bad ORB");

        await _session.BeginAsync();
        var outcome = await _session.EndAsync();

        Assert.Equal(DictationStatus.Inserted, outcome!.Status);
        Assert.NotEmpty(_sink.Events.OfType<EngineFault>());
    }

    private sealed class ThrowingSink : IDiagnosticSink
    {
        public void Record(DiagnosticEvent diagnostic) => throw new IOException("log disk full");
    }

    /// <summary>A scripted voice worker; each call is logged in order.</summary>
    private sealed class FakeDictationVoice : IDictationVoice
    {
        private readonly ConcurrentQueue<TaskCompletionSource<TranscriptionReply>> _transcriptions = new();
        private readonly List<string> _calls = [];
        private readonly List<long> _stopIds = [];
        private readonly List<long> _transcribedIds = [];
        private TaskCompletionSource? _start;
        private long _nextId;

        public string Text { get; set; } = "hola";

        public double PeakLevel { get; set; } = 0.5;

        public TranscriptionQuality? Quality { get; set; }

        public bool MicrophoneLost { get; set; }

        public bool Truncated { get; set; }

        /// <summary>Ids of the stops that kept their audio.</summary>
        public IReadOnlyList<long> StopIds
        {
            get
            {
                lock (_calls)
                {
                    return _stopIds.ToArray();
                }
            }
        }

        public IReadOnlyList<long> TranscribedIds
        {
            get
            {
                lock (_calls)
                {
                    return _transcribedIds.ToArray();
                }
            }
        }

        public Exception? StartError { get; set; }

        public Exception? PrepareError { get; set; }

        public string Runtime { get; set; } = VoiceRuntimes.Cuda12;

        public Exception? TranscribeError { get; set; }

        public IReadOnlyList<string> Calls
        {
            get
            {
                lock (_calls)
                {
                    return _calls.ToArray();
                }
            }
        }

        /// <summary>The next start (only that one) waits until the returned source is completed.</summary>
        public TaskCompletionSource HoldStart() => _start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The next transcription (in order) answers when the returned source is completed.</summary>
        public TaskCompletionSource<TranscriptionReply> HoldTranscribe()
        {
            var hold = new TaskCompletionSource<TranscriptionReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            _transcriptions.Enqueue(hold);
            return hold;
        }

        public Task<string> PrepareAsync(CancellationToken cancellationToken)
        {
            Log("prepare");
            return PrepareError is { } error ? Task.FromException<string>(error) : Task.FromResult(Runtime);
        }

        public async Task StartListeningAsync(CancellationToken cancellationToken)
        {
            Log("start");
            if (Interlocked.Exchange(ref _start, null) is { } hold)
            {
                await hold.Task;
            }

            if (StartError is { } error)
            {
                throw error;
            }
        }

        public Task<CaptureStoppedReply> StopListeningAsync(bool keepAudio, CancellationToken cancellationToken)
        {
            Log(keepAudio ? "stop keep" : "stop drop");
            var id = Interlocked.Increment(ref _nextId);
            if (keepAudio)
            {
                lock (_calls)
                {
                    _stopIds.Add(id);
                }
            }

            return Task.FromResult(new CaptureStoppedReply(id, 1000, PeakLevel, Truncated, MicrophoneLost));
        }

        public async Task<TranscriptionReply> TranscribeAsync(long audioId, CancellationToken cancellationToken)
        {
            Log("transcribe");
            lock (_calls)
            {
                _transcribedIds.Add(audioId);
            }

            if (TranscribeError is { } error)
            {
                throw error;
            }

            if (_transcriptions.TryDequeue(out var hold))
            {
                return await hold.Task.WaitAsync(cancellationToken);
            }

            return new TranscriptionReply(0, Text, 1000, 400, Quality);
        }

        private void Log(string call)
        {
            lock (_calls)
            {
                _calls.Add(call);
            }
        }
    }
}
