using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TextFlow.Contracts.Privacy;

/// <summary>
/// Keeps Windows from writing a memory dump when the process crashes (ADR-0006): even the small ones carry the stacks,
/// so they can hold what the user was typing or dictating. Drivers such as NVIDIA's turn dumps on for every program.
/// Here because TextFlow.exe and the voice worker, which only share this project, both need it.
/// </summary>
/// <remarks>
/// With this error mode Windows Error Reporting never starts; <c>WerSetFlags(NOHEAP)</c> still wrote the dump, text
/// included. The mode belongs to the whole process and native libraries change it while they load: two at once can
/// leave behind the value of one of them (seen in 1 of 5 starts), so it is set again every <see cref="Period"/>.
/// </remarks>
[SupportedOSPlatform("windows")]
public static partial class CrashDumps
{
    internal const uint NoGpFaultErrorBox = 0x0002; // SEM_NOGPFAULTERRORBOX

    public static readonly TimeSpan Period = TimeSpan.FromSeconds(2);

    private static Timer? _keeper;

    /// <summary>Turns dumps off now and for as long as the process lives. Call it first in Main.</summary>
    public static void KeepDisabled()
    {
        Disable();
        var keeper = new Timer(_ => Disable(), null, Period, Period);
        if (Interlocked.CompareExchange(ref _keeper, keeper, null) is not null)
        {
            keeper.Dispose(); // already running
        }
    }

    internal static void Disable()
    {
        var mode = GetErrorMode();
        if ((mode & NoGpFaultErrorBox) == 0)
        {
            _ = SetErrorMode(mode | NoGpFaultErrorBox);
        }
    }

    [LibraryImport("kernel32.dll")]
    internal static partial uint GetErrorMode();

    [LibraryImport("kernel32.dll")]
    internal static partial uint SetErrorMode(uint mode);
}
