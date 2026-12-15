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
        return new OrbPlacement(AboveHiddenTaskbar(area), scale);
    }

    /// <summary>
    /// An auto-hidden taskbar leaves the whole screen as work area but slides over its bottom when the pointer gets
    /// there: keep the orb above where it appears.
    /// </summary>
    private static RectInt32 AboveHiddenTaskbar(RectInt32 area)
    {
        var bar = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
        if (((long)SHAppBarMessage(AbmGetState, ref bar) & AbsAutoHide) == 0 || SHAppBarMessage(AbmGetTaskbarPos, ref bar) == 0)
        {
            return area;
        }

        var r = bar.Rect;
        var onThisScreen = r.Left < area.X + area.Width && r.Right > area.X && r.Bottom >= area.Y + area.Height && r.Top > area.Y;
        var height = r.Bottom - r.Top;
        return onThisScreen && bar.Edge == AbeBottom && height < area.Height / 3
            ? new RectInt32(area.X, area.Y, area.Width, area.Height - height)
            : area;
    }

    private const uint MonitorDefaultToPrimary = 1;
    private const uint AbmGetState = 4;
    private const uint AbmGetTaskbarPos = 5;
    private const long AbsAutoHide = 1;
    private const uint AbeBottom = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public nint Window;
        public uint CallbackMessage;
        public uint Edge;
        public Rect Rect;
        public nint Param;
    }

    [LibraryImport("shell32.dll")]
    private static partial nint SHAppBarMessage(uint message, ref AppBarData data);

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
