using System.Diagnostics;
using TextFlow.Contracts.Privacy;

namespace TextFlow.Infrastructure.Tests.Windows;

public class CrashDumpsTests
{
    private const uint FailCriticalErrors = 0x0001;

    [Fact]
    public async Task KeepDisabled_TurnsDumpsOffKeepsOtherFlagsAndRecoversWhenALibraryResetsTheMode()
    {
        var before = CrashDumps.GetErrorMode();
        try
        {
            _ = CrashDumps.SetErrorMode(FailCriticalErrors);
            CrashDumps.KeepDisabled();
            Assert.Equal(FailCriticalErrors | CrashDumps.NoGpFaultErrorBox, CrashDumps.GetErrorMode());

            _ = CrashDumps.SetErrorMode(FailCriticalErrors); // what a graphics driver leaves behind

            var waited = Stopwatch.StartNew();
            while (!IsDisabled() && waited.Elapsed < CrashDumps.Period * 5)
            {
                await Task.Delay(50);
            }

            Assert.True(IsDisabled());
        }
        finally
        {
            _ = CrashDumps.SetErrorMode(before);
        }
    }

    private static bool IsDisabled() => (CrashDumps.GetErrorMode() & CrashDumps.NoGpFaultErrorBox) != 0;
}
