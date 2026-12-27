using TextFlow.Core.Diagnostics;

namespace TextFlow.Core.Checker;

public enum CheckerState
{
    Stopped,
    Starting,

    /// <summary>Answering: the browser extension can use it.</summary>
    Ready,

    /// <summary>It ended or hung; another one starts after a short wait.</summary>
    Restarting,

    /// <summary>Another program has the port. It is tried again now and then.</summary>
    PortBusy,

    /// <summary>Too many failures in a row. Nothing is tried again until it is turned on again.</summary>
    Faulted,
}

public enum CheckerExitReason
{
    Crashed,
    Hung,
    StartTimeout,
    LaunchFailed,
    PortBusy,

    /// <summary>Windows ended it because the PC is shutting down or the user signs out.</summary>
    EndedByWindows,
}

public sealed record CheckerStarted(DateTimeOffset At, int StartMs) : DiagnosticEvent(At);

/// <summary>The server ended without being asked to.</summary>
/// <param name="ExitCode">Only when it ended by itself: 3 is Java out of memory (<c>ExitOnOutOfMemoryError</c>).</param>
public sealed record CheckerExited(DateTimeOffset At, CheckerExitReason Reason, int Failures, int? ExitCode = null) : DiagnosticEvent(At)
{
    /// <summary>The exit code Windows gives a process it ends at shutdown or sign-out (DBG_TERMINATE_PROCESS).</summary>
    public const int EndedByWindowsCode = 0x40010004;

    /// <summary>What Java ends with when Windows closes its console (0xC000013A, measured 2026-12-27).</summary>
    public const int ConsoleClosedCode = unchecked((int)0xC000013A);
}

/// <param name="FirstRestartDelay">Doubles with each failure in <paramref name="FailureWindow"/>.</param>
/// <param name="MaxMissedChecks">Health checks in a row without an answer before it counts as hung.</param>
public sealed record CheckerOptions(
    TimeSpan StartTimeout,
    TimeSpan StartPoll,
    TimeSpan HealthInterval,
    int MaxMissedChecks,
    TimeSpan FirstRestartDelay,
    TimeSpan PortRetryDelay,
    int MaxFailures,
    TimeSpan FailureWindow)
{
    public static CheckerOptions Default { get; } = new(
        StartTimeout: TimeSpan.FromSeconds(60),
        StartPoll: TimeSpan.FromMilliseconds(250),
        HealthInterval: TimeSpan.FromSeconds(30),
        MaxMissedChecks: 3,
        FirstRestartDelay: TimeSpan.FromSeconds(1),
        PortRetryDelay: TimeSpan.FromSeconds(10),
        MaxFailures: 5,
        FailureWindow: TimeSpan.FromMinutes(10));
}
