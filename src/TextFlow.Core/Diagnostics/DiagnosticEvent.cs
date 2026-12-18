using TextFlow.Contracts.Insertion;

namespace TextFlow.Core.Diagnostics;

/// <summary>
/// Marks a string field of a <see cref="DiagnosticEvent"/> as metadata, never user content (process names,
/// strategy names). Allowed names are pinned by a privacy test; do not use it for text, titles or triggers.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class SafeToLogAttribute : Attribute;

/// <summary>
/// Content-free technical events (spec §20). Fields may only be numbers, enums, times or <see cref="SafeToLogAttribute"/>
/// strings: a privacy test rejects anything else, so snippet text, typed buffers and window titles cannot leak.
/// </summary>
public abstract record DiagnosticEvent(DateTimeOffset At);

public sealed record ExpansionCompleted(
    DateTimeOffset At,
    [property: SafeToLog] string TargetProcess,
    InsertionStrategyKind? Strategy,
    InsertionStatus Status,
    double ElapsedMs,
    bool FromMenu,
    bool SoundPlayed) : DiagnosticEvent(At);

public sealed record MenuShown(DateTimeOffset At, [property: SafeToLog] string TargetProcess, bool AnchoredToCaret) : DiagnosticEvent(At);

public sealed record MenuClosed(DateTimeOffset At, MenuCloseReason Reason) : DiagnosticEvent(At);

/// <summary>A template asked for its fields (H5.2). Field names are user content: only their number is kept.</summary>
public sealed record FieldsShown(DateTimeOffset At, [property: SafeToLog] string TargetProcess, int FieldCount, bool AnchoredToCaret)
    : DiagnosticEvent(At);

/// <summary>
/// The values are in but the original field did not get the focus back: the prompt now waits for the user to return.
/// <paramref name="FocusRestored"/>: TextFlow had put the focus back in that field itself (value copied from the same page).
/// <paramref name="Miss"/>: what the last check saw instead of the original field.
/// </summary>
public sealed record FieldsWaiting(DateTimeOffset At, bool FocusRestored, FieldReturnMiss Miss = FieldReturnMiss.None)
    : DiagnosticEvent(At);

/// <summary>While filled-in fields waited, a click did not land back in the original field (<paramref name="Miss"/> says why).</summary>
public sealed record FieldsClickMissed(DateTimeOffset At, FieldReturnMiss Miss) : DiagnosticEvent(At);

public sealed record FieldsClosed(DateTimeOffset At, FieldsCloseReason Reason) : DiagnosticEvent(At);

public sealed record TargetRejected(DateTimeOffset At, [property: SafeToLog] string TargetProcess, RejectionReason Reason) : DiagnosticEvent(At);

/// <param name="MissedInputMs">Input the hook never saw, in ms: large values mean a real removal.</param>
/// <param name="MaxCallbackMs">Slowest hook callback so far: near LowLevelHooksTimeout explains why Windows removed it.</param>
/// <param name="TargetProcess">Foreground app at the time (process name only).</param>
public sealed record HookReinstalled(
    DateTimeOffset At,
    int TimesThisSession,
    int MissedInputMs = 0,
    double MaxCallbackMs = 0,
    [property: SafeToLog] string TargetProcess = "") : DiagnosticEvent(At);

public sealed record EngineStateChanged(DateTimeOffset At, EngineState State) : DiagnosticEvent(At);

/// <summary>The PC came back from sleep or hibernation (V0.2 H5.1).</summary>
public sealed record SystemResumed(DateTimeOffset At) : DiagnosticEvent(At);

/// <summary>A library was installed in the engine (startup, file changed, user picked another backup).</summary>
public sealed record LibraryLoaded(DateTimeOffset At, int Menus, int Commands, int DirectTriggers, int Issues) : DiagnosticEvent(At);

/// <summary>An event failed and was skipped; the engine keeps running. Only the exception type, never its message.</summary>
public sealed record EngineFault(DateTimeOffset At, [property: SafeToLog] string ExceptionType) : DiagnosticEvent(At);

public enum FieldsCloseReason
{
    Inserted,
    Cancelled,
    /// <summary>The original field could not be reached again: the text was offered instead of typed elsewhere.</summary>
    TargetLost,
    /// <summary>Another template took over, or TextFlow was paused or stopped.</summary>
    Replaced,
}

/// <summary>Why a focus check did not find the field a template was typed in.</summary>
public enum FieldReturnMiss
{
    None,
    /// <summary>Nothing captured: no foreground window, or UI Automation did not answer in time at all.</summary>
    NoTarget,
    OtherWindow,
    /// <summary>Same window, another Win32 control has the focus.</summary>
    OtherControl,
    /// <summary>Same window and control, but UI Automation could not say which element has the focus.</summary>
    ElementUnknown,
    /// <summary>Same window and control, another element (another field of the page, or the page itself).</summary>
    OtherElement,
}

public enum MenuCloseReason
{
    Chosen,
    Escape,
    OtherKey,
    ClickOutside,
    FocusChanged,
    LongerTrigger,
}

public enum RejectionReason
{
    NoTarget,
    WindowChanged,
    PolicyDenied,

    /// <summary>The snippet has a <c>{{tf.…}}</c> variable that is off or does not exist (V0.2 H6.4).</summary>
    VariableUnavailable,
}

public enum EngineState
{
    Starting,
    Running,
    Paused,
    Stopped,
}

/// <summary>Where diagnostic events go (file, memory for the Diagnostics page, tests).</summary>
public interface IDiagnosticSink
{
    void Record(DiagnosticEvent diagnostic);
}
