using TextFlow.App.Plugins;
using TextFlow.Contracts.Targeting;
using TextFlow.Core.Diagnostics;
using TextFlow.Core.Dictation;
using TextFlow.Core.Engine;
using TextFlow.Core.Expansion;
using TextFlow.Core.Input;
using TextFlow.Core.Library;
using TextFlow.Core.Menus;
using TextFlow.Core.Operations;
using TextFlow.Core.Security;
using TextFlow.Core.Voice;
using TextFlow.Infrastructure.Clipboard;
using TextFlow.Infrastructure.Feedback;
using TextFlow.Infrastructure.Hooks;
using TextFlow.Infrastructure.Input;
using TextFlow.Infrastructure.Targeting;

namespace TextFlow.App.Engine;

/// <summary>
/// Owns the real expansion pipeline (hook, resolver, insertion, chime, hook watchdog) around
/// <see cref="ExpansionEngine"/> and runs it in the background. The library comes from <see cref="LibraryHost"/>.
/// Pause/resume may be called from any thread.
/// </summary>
public sealed class EngineHost : IAsyncDisposable
{
    private readonly KeyboardHook _hook;
    private readonly ClipboardStrategy _clipboard;
    private readonly ExpansionEngine _engine;
    private readonly IDiagnosticSink _sink;
    private readonly CancellationTokenSource _stop = new();
    private readonly HookWatchdog _watchdog;
    private readonly ExpansionSound _sound;
    private readonly Win32TargetResolver _resolver;
    private readonly SerialInsertionService _insertion;
    private readonly CursorPointerLocator _pointer = new();
    private DictationController? _dictation;
    private SecurityPolicy _policy;
    private Task? _dictationRun;
    private CancellationTokenSource? _dictationStop;
    private readonly SemaphoreSlim _dictationTurn = new(1, 1); // start, stop and dispose of dictation, one at a time
    private Task? _run;
    private bool _disposed;

    private static readonly string SelfProcess = Path.GetFileName(Environment.ProcessPath) ?? "TextFlow.exe";

    private static readonly TimeSpan FieldInspectorTimeout = TimeSpan.FromMilliseconds(800);

    private static readonly TimeSpan DictationStopTimeout = TimeSpan.FromSeconds(2);

    private string? _dictationPrompt;
    private string? _dictationMicrophone;
    private DictationPolish? _dictationPolish;

    public EngineHost(AppSettings settings, IMenuPresenter menu, IFieldPrompt fieldPrompt, IDiagnosticSink sink, IUsageRecorder? usage = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var soundEnabled = settings.SoundEnabled;
        var chimeVolume = settings.ChimeVolume;
        _sink = sink;
        _sound = new ExpansionSound(chimeVolume) { Enabled = soundEnabled };
        // Template fields get a patient inspector: a busy web page may take longer than a typing-time check allows to
        // say which element has the focus, and the user waits on that answer to get the text (2026-10-11).
        var resolver = _resolver = new Win32TargetResolver(
            new UiaFocusedControlInspector(), fieldInspector: new UiaFocusedControlInspector(FieldInspectorTimeout));
        _clipboard = new ClipboardStrategy();
        _hook = new KeyboardHook(new TriggerMatcher([], TriggerOptions.Default));
        _policy = Policy(settings.ExcludedProcesses ?? []);
        _engine = new ExpansionEngine(
            _hook,
            resolver,
            _policy,
            // Expansions and dictation insert one at a time (V0.2 H2.3).
            _insertion = new SerialInsertionService(
                new InsertionCoordinator(resolver, [_clipboard, new SendInputStrategy()], new InsertionOptions())),
            menu,
            _sound,
            _pointer,
            sink,
            TimeProvider.System,
            ExpansionEngineOptions.Default with { PendingTimeout = PendingTimeout(settings.PrefixTimeoutMs) },
            fieldPrompt,
            new ClipboardVariables(_clipboard, TimeProvider.System),
            usage);
        SetExtraVariables(ExtraVariablesPlugin.IsEnabled(settings));
        _watchdog = new HookWatchdog(_hook, InputProbe.LastInputTick, InputProbe.ForegroundBlocksHooks, TimeProvider.System, HookWatchdogOptions.Default);
        _watchdog.Reinstalled += info =>
        {
            HookReinstalls = info.TimesThisSession;
            _sink.Record(new HookReinstalled(
                DateTimeOffset.UtcNow, info.TimesThisSession, info.MissedInputMs, _hook.Stats.MaxCallbackMs, InputProbe.ForegroundProcessName()));
        };
        _watchdog.ReinstallFailed += ex => _sink.Record(EngineFault.From(DateTimeOffset.UtcNow, ex, "HookReinstall"));
    }

    /// <summary>Raised (any thread) with the new paused state.</summary>
    public event Action<bool>? PausedChanged;

    public bool IsPaused => _engine.IsPaused;

    /// <summary>Times the watchdog had to install the hook again this session (R3).</summary>
    public int HookReinstalls { get; private set; }

    public async Task StartAsync(LibraryGroup library)
    {
        await UseLibraryAsync(library).ConfigureAwait(false);
        _run = _engine.RunAsync(_stop.Token);
    }

    /// <summary>Installs a new library at once (startup, import, edit): its triggers replace the previous ones.</summary>
    public Task UseLibraryAsync(LibraryGroup library) => _engine.LoadAsync(LibraryIndex.Build(library));

    /// <summary>Clamps a stored value into the range the engine accepts (settings.json may be edited by hand).</summary>
    public static TimeSpan PendingTimeout(int milliseconds) =>
        TimeSpan.FromMilliseconds(Math.Clamp(
            milliseconds, ExpansionEngine.MinPendingTimeout.TotalMilliseconds, ExpansionEngine.MaxPendingTimeout.TotalMilliseconds));

    public void SetPendingTimeout(int milliseconds) => _engine.SetPendingTimeout(PendingTimeout(milliseconds));

    /// <summary>The <c>{{tf.…}}</c> variables (V0.2 H6.4), from the next expansion on.</summary>
    public void SetExtraVariables(bool enabled) => _engine.UseExtraVariables(enabled);

    /// <summary>Built-in exclusions and TextFlow itself always apply; <paramref name="processes"/> come from Configuración.</summary>
    public void SetExclusions(IEnumerable<string> processes)
    {
        var policy = Policy(processes);
        Volatile.Write(ref _policy, policy);
        _engine.UsePolicy(policy);
    }

    private static SecurityPolicy Policy(IEnumerable<string> processes) =>
        new([.. BuiltinExclusions.For(SelfProcess), .. UserExclusions.Rules(processes)]);

    /// <summary>The user's words for dictation (H2.4), from the next phrase on; null uses the default ones.</summary>
    public void SetDictationWords(IReadOnlyList<string>? words) =>
        Volatile.Write(ref _dictationPrompt, DictationVocabulary.Prompt(words));

    /// <summary>The microphone to dictate with (H4.4), from the next phrase on; null is Windows' default.</summary>
    public void SetDictationMicrophone(string? id) => Volatile.Write(ref _dictationMicrophone, id);

    /// <summary>
    /// Another key to hold (H4.4), at once; a phrase being spoken with the old one is dropped. Does nothing while
    /// dictation is off: <see cref="StartDictationAsync"/> brings the key.
    /// </summary>
    public async Task SetDictationKeyAsync(DictationKeyOptions key)
    {
        ArgumentNullException.ThrowIfNull(key);
        await _dictationTurn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_disposed && _dictation is not null)
            {
                await _hook.UseDictationKeyAsync(key).ConfigureAwait(false);
            }
        }
        finally
        {
            _dictationTurn.Release();
        }
    }

    /// <summary>The last touch on dictated text (H6.1), from the next phrase on; null types it as heard.</summary>
    public void SetDictationPolish(DictationPolish? polish) => Volatile.Write(ref _dictationPolish, polish);

    /// <summary>Applies the Configuración sound choices at once (any thread).</summary>
    public void ConfigureSound(bool enabled, double volume)
    {
        _sound.Enabled = enabled;
        if (_sound.Volume != volume)
        {
            _sound.Volume = volume;
        }
    }

    /// <summary>The chime player, shared by the dictation cue (same switch and volume from Configuración).</summary>
    public ExpansionSound Sound => _sound;

    /// <summary>"Probar" in Configuración: the same chime an expansion plays. False if off or no audio device.</summary>
    public bool PlayChime() => _sound.Play();

    /// <summary>Wakes a sleeping audio device (inaudible) before the user presses "Probar".</summary>
    public void WarmSound() => _sound.Warm();

    /// <summary>Command palette (D11): the field to come back to, captured before the palette takes the focus.</summary>
    public Task<ActiveTarget?> CapturePaletteTargetAsync() => _engine.CapturePaletteTargetAsync();

    /// <summary>Command palette: insert this snippet into the captured field.</summary>
    public void InsertFromPalette(string snippetId, ActiveTarget target) => _engine.InsertFromPalette(snippetId, target);

    /// <summary>
    /// V0.2 H2.2: holding the dictation key dictates into the field in front, through the same target resolver and
    /// insertion pipeline as expansions. A phrase that could not go in is handed to <paramref name="offer"/> (H2.3).
    /// Call once, after <see cref="StartAsync"/>.
    /// </summary>
    /// <param name="feedback">The ORB and the "speak now" cue (H3); built from <see cref="Sound"/>.</param>
    public async Task StartDictationAsync(
        VoiceWorkerSupervisor voice, VoiceModelFiles files, DictationKeyOptions key, IDictationOffer offer, IDictationFeedback? feedback = null)
    {
        ArgumentNullException.ThrowIfNull(offer);
        await _dictationTurn.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_dictation is not null)
            {
                throw new InvalidOperationException("Dictation already started.");
            }

            await StartDictationCoreAsync(voice, files, key, offer, feedback).ConfigureAwait(false);
        }
        finally
        {
            _dictationTurn.Release();
        }
    }

    private async Task StartDictationCoreAsync(
        VoiceWorkerSupervisor voice, VoiceModelFiles files, DictationKeyOptions key, IDictationOffer offer, IDictationFeedback? feedback)
    {
        var session = new DictationSession(
            new SupervisorDictationVoice(voice, files, new DictationVoiceOptions(
                () => Volatile.Read(ref _dictationPrompt), () => Volatile.Read(ref _dictationMicrophone))),
            _resolver,
            _insertion,
            _sink,
            allows: target => Volatile.Read(ref _policy).Evaluate(target, TextFlowFeature.Dictation).IsAllowed,
            polish: text => Volatile.Read(ref _dictationPolish)?.Apply(text) ?? text);
        session.Finished += outcome =>
        {
            if (outcome is { OfferedText: { } text, Target: { } target })
            {
                offer.Offer(text, target, isDoubtful: outcome.Status == DictationStatus.Doubtful);
            }
        };
        _dictationStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _dictation = new DictationController(session, _sink, feedback: feedback);
        _dictationRun = _dictation.RunAsync(_hook.DictationKeys, _dictationStop.Token);
        await _hook.UseDictationKeyAsync(key).ConfigureAwait(false);
    }

    /// <summary>
    /// V0.2 H4.4: dictation turned off in Configuración. The key does nothing any more and a phrase being spoken is
    /// dropped (the microphone closes); <see cref="StartDictationAsync"/> may be called again afterwards.
    /// </summary>
    public async Task StopDictationAsync()
    {
        await _dictationTurn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_disposed)
            {
                await StopDictationCoreAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _dictationTurn.Release();
        }
    }

    /// <summary>Within the dictation turn: the key does nothing, phrases are dropped, the controller goes away.</summary>
    private async Task StopDictationCoreAsync()
    {
        if (_dictation is null)
        {
            return;
        }

        await _hook.UseDictationKeyAsync(null).ConfigureAwait(false);
        await _dictation.CancelAllAsync(DictationStopTimeout).ConfigureAwait(false);
        await _dictationStop!.CancelAsync().ConfigureAwait(false);
        if (_dictationRun is not null)
        {
            await _dictationRun.ConfigureAwait(false);
        }

        _dictation.Dispose();
        _dictationStop.Dispose();
        _dictation = null;
        _dictationRun = null;
        _dictationStop = null;
    }

    public void TogglePause()
    {
        if (_engine.IsPaused)
        {
            _engine.Resume();
        }
        else
        {
            _engine.Pause();
            _ = _dictation?.CancelAllAsync(DictationStopTimeout); // pausing stops a phrase being spoken too
        }

        PausedChanged?.Invoke(_engine.IsPaused);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        // Before the voice worker goes away: close the microphone and drop phrases not inserted yet.
        await _dictationTurn.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            await StopDictationCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _dictationTurn.Release();
        }

        _watchdog.Dispose();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_run is not null)
        {
            await _run.ConfigureAwait(false);
        }

        _hook.Dispose();
        _clipboard.Dispose();
        _insertion.Dispose();
        _stop.Dispose();
        _dictationTurn.Dispose();
    }
}
