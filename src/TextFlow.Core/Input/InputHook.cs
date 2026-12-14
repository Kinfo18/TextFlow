using System.Threading.Channels;
using TextFlow.Core.Expansion;
using TextFlow.Core.Menus;

namespace TextFlow.Core.Input;

public abstract record HookEvent;

/// <summary>A trigger was typed. If <see cref="TriggerMatch.Delimiter"/> is set, that key was swallowed and must be re-emitted if expansion is aborted.</summary>
public sealed record TriggerTyped(TriggerMatch Match, nint ForegroundWindow) : HookEvent;

public sealed record ForegroundChanged(nint Window) : HookEvent;

/// <summary>
/// Keyboard focus moved inside the foreground window (EVENT_OBJECT_FOCUS), e.g. from the user name to the password
/// field of a web login. Capture is already off: the engine re-evaluates the policy (risk R4).
/// </summary>
/// <param name="KnownField">
/// The focus landed back on a field the policy already allowed in this window (<see cref="KnownFields"/>): capture
/// stayed on, and the engine only re-checks it, turning capture off if the field is no longer allowed.
/// </param>
public sealed record FocusChanged(nint Window, bool KnownField = false) : HookEvent;

/// <summary>
/// The left mouse button went up. A click into a field that already has the focus raises no focus event, and
/// filled-in fields waiting for the user to click back into the original field must still notice it.
/// </summary>
public sealed record PointerReleased : HookEvent;

/// <summary>The user is typing (throttled to one every few seconds, no content): time to wake the audio device.</summary>
public sealed record TypingActivity : HookEvent;

/// <summary>
/// An ambiguous trigger ("cp" while "cp1" exists) is waiting. A menu trigger can open its menu right away:
/// in <see cref="IInputHook.MenuMode"/> a key that continues a longer trigger still fires it. Otherwise call
/// <see cref="IInputHook.FlushPendingAsync"/> after a timeout.
/// </summary>
public sealed record TriggerPending(TriggerMatch Match, int Version, nint ForegroundWindow) : HookEvent;

/// <summary>Menu mode only: a navigation key was swallowed and belongs to the open menu.</summary>
public sealed record MenuKeyPressed(MenuInput Input) : HookEvent;

/// <summary>Menu mode only: a key the menu does not handle was typed (and passed through) or the mouse was pressed.</summary>
/// <param name="ClickX">Physical screen coordinates of a mouse press; null for a key.</param>
public sealed record MenuInterrupted(int? ClickX = null, int? ClickY = null) : HookEvent;

/// <summary>Content-free hook health counters.</summary>
public sealed record HookStats(long KeyEvents, double MaxCallbackMs);

/// <summary>Global keyboard/mouse hook as seen by the engine (implemented by Infrastructure's KeyboardHook).</summary>
public interface IInputHook
{
    ChannelReader<HookEvent> Events { get; }

    /// <summary>False while paused or when the foreground app is excluded: nothing is buffered (fail closed).</summary>
    bool CaptureEnabled { get; set; }

    /// <summary>Bumped by every focus or foreground change, which also turns capture off at once.</summary>
    int FocusVersion { get; }

    /// <summary>
    /// Turns capture on only if focus has not moved since <paramref name="focusVersion"/> was read: an evaluation
    /// that raced with a newer focus change (maybe into a password field) must not re-enable capture.
    /// </summary>
    bool TryEnableCapture(int focusVersion);

    /// <summary>While true, navigation keys go to the open menu instead of the target.</summary>
    bool MenuMode { get; set; }

    Task FlushPendingAsync(int version);

    /// <summary>A known field failed its re-check: every field of the window is evaluated afresh from now on.</summary>
    void ForgetKnownFields();

    Task ReplaceTriggersAsync(IEnumerable<TriggerDefinition> triggers);
}

/// <summary>What the dictation key did (V0.2 H2.2), from <see cref="HoldToTalk"/> on the hook thread.</summary>
public enum DictationKeyEdge
{
    /// <summary>Held past the start threshold with nothing else pressed.</summary>
    Started,

    /// <summary>Released after the minimum hold: transcribe and insert.</summary>
    Stopped,

    /// <summary>Released too soon: a tap.</summary>
    Discarded,

    /// <summary>
    /// Another key while held: a shortcut, nothing is inserted. A mouse press before the start makes the hold a shortcut
    /// (no <see cref="Started"/>); after it the press is ignored (ADR-0003).
    /// </summary>
    Cancelled,

    /// <summary>Esc was pressed (held key or not): also cancels a phrase still transcribing.</summary>
    Escape,

    /// <summary>The detector was reset (hook reinstalled, key changed) while dictating: its key-up may never come.</summary>
    Reset,
}

/// <param name="CaptureAllowed">For <see cref="DictationKeyEdge.Started"/>: capture was on (not paused, no excluded app
/// or password field in front), so dictating there is allowed.</param>
public sealed record DictationKeyEvent(DictationKeyEdge Edge, bool CaptureAllowed = false);

/// <summary>The hook side of hold-to-talk (implemented by Infrastructure's KeyboardHook).</summary>
public interface IDictationKeySource
{
    ChannelReader<DictationKeyEvent> DictationKeys { get; }

    /// <summary>Starts watching the key (null stops). The key is never swallowed; injected keys are ignored.</summary>
    Task UseDictationKeyAsync(DictationKeyOptions? options);
}
