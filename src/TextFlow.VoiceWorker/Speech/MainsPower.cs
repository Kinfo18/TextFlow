using System.Runtime.InteropServices;

namespace TextFlow.VoiceWorker.Speech;

/// <summary>Whether the PC is plugged in.</summary>
internal static partial class MainsPower
{
    private const byte OnBattery = 0;

    /// <summary>True also when Windows does not know, as on some desktops: only a battery in use counts as unplugged.</summary>
    public static bool IsOn() => !GetSystemPowerStatus(out var status) || status.AcLineStatus != OnBattery;

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);

    /// <summary>SYSTEM_POWER_STATUS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }
}
