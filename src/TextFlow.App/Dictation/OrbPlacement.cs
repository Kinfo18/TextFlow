using System.Runtime.InteropServices;
using Windows.Graphics;

namespace TextFlow.App.Dictation;

/// <summary>
/// Where the ORB goes: bottom centre of the work area (above the taskbar) of the monitor holding the foreground window,
/// in physical pixels. Plain Win32, no UI Automation: it must be instant when the key is held.
/// </summary>
internal readonly partial record struct OrbPlacement(RectInt32 WorkArea, double Scale)
{
    public RectInt32 Bounds(double widthDip, double heightDip, double bottomGapDip)
    {
        var width = (int)Math.Round(widthDip * Scale);
        var height = (int)Math.Round(heightDip * Scale);
        var x = WorkArea.X + ((WorkArea.Width - width) / 2);
        var y = WorkArea.Y + WorkArea.Height - height - (int)Math.Round(bottomGapDip * Scale);
        return new RectInt32(x, y, width, height);
    }

    public static OrbPlacement ForForeground()
    {
        var monitor = MonitorFromWindow(GetForegroundWindow(), MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var area = GetMonitorInfoW(monitor, ref info)
            ? new RectInt32(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top)
            : new RectInt32(0, 0, 1280, 720);
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1.0;
        return new OrbPlacement(area, scale);
    }

    private const uint MonitorDefaultToPrimary = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
}
