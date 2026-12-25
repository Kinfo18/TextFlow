using TextFlow.Contracts.Voice;
using TextFlow.Core.Diagnostics;

namespace TextFlow.Core.Voice;

public enum VoiceWorkerState
{
    Stopped,
    Starting,
    Ready,
    /// <summary>The worker ended unexpectedly; waiting before the next start.</summary>
    Restarting,
    /// <summary>Too many crashes in a row: no more restarts until <see cref="VoiceWorkerSupervisor.Start"/>, a new dictation or a resume.</summary>
    Faulted,
}

public enum VoiceWorkerExitReason
{
    /// <summary>TextFlow asked it to stop.</summary>
    Stopped,
    /// <summary>The process ended or closed its pipe on its own.</summary>
    Crashed,
    /// <summary>It stopped answering pings and was killed.</summary>
    Hung,
    /// <summary>The process could not be started or never connected to the pipe.</summary>
    LaunchFailed,
    /// <summary>It connected but did not answer the hello in time, or speaks another protocol version.</summary>
    HandshakeFailed,
    /// <summary>It sent something that is not a valid message.</summary>
    ProtocolError,
    /// <summary>TextFlow replaced it to free the speech model after <see cref="VoiceWorkerOptions.ModelIdleTimeout"/>.</summary>
    ModelIdle,
    /// <summary>A transcription failed: the GPU or the model may be gone, so TextFlow replaced it (H5.1).</summary>
    ModelFailed,
    /// <summary>The PC came back from sleep with the model loaded: TextFlow replaced it, the GPU may have been reset (H5.1).</summary>
    Resumed,
    /// <summary>Windows ended it because the PC is shutting down or the user signs out.</summary>
    EndedByWindows,
}

/// <summary>The voice worker is up and answered the handshake.</summary>
public sealed record VoiceWorkerStarted(DateTimeOffset At, int ProcessId, double StartMs) : DiagnosticEvent(At);

/// <param name="ExitCode">Null when the process could not be started or its exit code was not known in time.</param>
public sealed record VoiceWorkerExited(DateTimeOffset At, VoiceWorkerExitReason Reason, int? ExitCode, double UptimeSeconds)
    : DiagnosticEvent(At)
{
    /// <summary>The exit code Windows gives a process it ends at shutdown or sign-out (DBG_TERMINATE_PROCESS).</summary>
    public const int EndedByWindowsCode = 0x40010004;
}

/// <summary>The supervisor gave up after <paramref name="Crashes"/> crashes in a short time.</summary>
public sealed record VoiceWorkerFaulted(DateTimeOffset At, int Crashes) : DiagnosticEvent(At);

/// <summary>The worker loaded the speech model (not logged when it was already loaded).</summary>
/// <param name="Runtime">The native runtime name (<c>Cuda12</c>).</param>
public sealed record VoiceModelLoaded(DateTimeOffset At, [property: SafeToLog] string Runtime, double LoadMs, double WarmupMs, VoiceErrorCode? GpuFailure = null)
    : DiagnosticEvent(At);

/// <param name="Code">Why the worker refused (NoGpu, ModelNotFound…); <c>Unknown</c> when <paramref name="TimedOut"/>.</param>
/// <param name="TimedOut">No answer in <see cref="VoiceWorkerOptions.ModelLoadTimeout"/>: the worker was killed.</param>
public sealed record VoiceModelLoadFailed(DateTimeOffset At, VoiceErrorCode Code, bool TimedOut) : DiagnosticEvent(At);

/// <summary>The voice worker is not running or went away while a request was waiting for it.</summary>
public sealed class VoiceWorkerUnavailableException : Exception
{
    public VoiceWorkerUnavailableException()
        : base("The voice worker is not available.")
    {
    }

    public VoiceWorkerUnavailableException(string message)
        : base(message)
    {
    }

    public VoiceWorkerUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
