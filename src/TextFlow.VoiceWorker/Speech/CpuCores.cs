using System.Runtime.InteropServices;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>
/// How many threads the CPU engine gets. One per fast core: a slow core makes the others wait for it. Measured on an
/// i5-12450H (4 fast + 4 slow), median per phrase: 4 threads 437 ms, 6 threads 726; with only 2 fast + 4 slow enabled,
/// 2 threads 568 ms, 6 threads 1257. Without slow cores one is left for everything else: 3 of 4, 561 ms against 694.
/// </summary>
internal static partial class CpuCores
{
    private const int MaxThreads = 6;
    private const int MinCoresToLeaveOne = 4;
    private const int RelationProcessorCore = 0;

    // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX: Relationship (4 bytes), Size (4), then PROCESSOR_RELATIONSHIP's Flags (1)
    // and EfficiencyClass (1; higher is faster).
    private const int SizeOffset = 4;
    private const int EfficiencyOffset = 9;

    public static int SpeechThreads()
    {
        var classes = EfficiencyClasses();
        return classes.Count > 0 ? ThreadsFor(classes) : Math.Clamp(Environment.ProcessorCount / 2, 1, MaxThreads);
    }

    /// <param name="efficiencyClasses">One per physical core.</param>
    internal static int ThreadsFor(IReadOnlyCollection<byte> efficiencyClasses)
    {
        var fastest = efficiencyClasses.Max();
        var fast = efficiencyClasses.Count(c => c == fastest);
        var leavesOne = fast == efficiencyClasses.Count && fast >= MinCoresToLeaveOne;
        return Math.Clamp(leavesOne ? fast - 1 : fast, 1, MaxThreads);
    }

    /// <summary>One per physical core; empty when Windows does not say.</summary>
    internal static IReadOnlyList<byte> EfficiencyClasses()
    {
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, null, ref length); // fails, and gives the size
        var data = new byte[length];
        if (length == 0 || !GetLogicalProcessorInformationEx(RelationProcessorCore, data, ref length))
        {
            return [];
        }

        var classes = new List<byte>();
        for (var at = 0; at + EfficiencyOffset < length;)
        {
            classes.Add(data[at + EfficiencyOffset]);
            var size = BitConverter.ToInt32(data, at + SizeOffset);
            if (size <= 0)
            {
                return [];
            }

            at += size;
        }

        return classes;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLogicalProcessorInformationEx(int relationship, [Out] byte[]? buffer, ref uint length);
}
