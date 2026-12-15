using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace TextFlow.WinUiSpike;

/// <summary>
/// ORB redesign spike, plan B (2026-12-14): a plain Win32 layered window (UpdateLayeredWindow) drawn from our own
/// premultiplied buffer at a capped frame rate. Per-pixel transparency, click-through (WS_EX_LAYERED|WS_EX_TRANSPARENT)
/// and never activated, with no WinUI composition involved. <c>TextFlow.WinUiSpike ulw [dots=300] [fps=30] [s=40]</c>.
/// Prints the average render time; bounds go to %TEMP%\textflow-orb-spike.txt.
/// </summary>
internal static unsafe partial class LayeredOrbSpike
{
    private const int SizeDip = 112;

    public static bool TryRun(string[] args)
    {
        var at = Array.IndexOf(args, "ulw");
        if (at < 0)
        {
            return false;
        }

        var rest = args.Skip(at + 1).ToArray();
        int Arg(string name, int fallback) => rest.Where(a => a.StartsWith(name + "=", StringComparison.Ordinal))
            .Select(a => int.Parse(a[(name.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault(fallback);
        var dots = rest.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 300);
        var fps = Arg("fps", 30);
        var seconds = Arg("s", 40);

        var orb = new Orb(dots);
        orb.Show();
        Console.WriteLine($"ulw: {dots} puntos, {fps} fps, pid={Environment.ProcessId}");

        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var started = Stopwatch.StartNew();
        var frames = 0;
        var renderTicks = 0L;
        var clock = queue.CreateTimer();
        clock.Interval = TimeSpan.FromMilliseconds(1000.0 / fps);
        clock.Tick += (_, _) =>
        {
            var t = (float)started.Elapsed.TotalSeconds;
            var level = t > seconds / 2.0 ? 0.5f + (0.5f * MathF.Sin(t * 7)) : 0f; // "speaking" in the second half
            var before = Stopwatch.GetTimestamp();
            orb.Render(t, level);
            renderTicks += Stopwatch.GetTimestamp() - before;
            frames++;
            if (started.Elapsed.TotalSeconds > seconds)
            {
                clock.Stop();
                Console.WriteLine($"ulw: {frames} fotogramas, {renderTicks * 1000.0 / Stopwatch.Frequency / frames:N3} ms por fotograma");
                Application.Current.Exit();
            }
        };
        clock.Start();
        return true;
    }

    private sealed class Orb
    {
        private readonly int _size;
        private readonly nint _hwnd;
        private readonly nint _memDc;
        private readonly uint* _bits;
        private readonly uint[] _halo;
        private readonly (float X, float Y, float Z, float Phase)[] _points;
        private readonly float[][] _sprites; // soft discs, radius 1..4 px in steps of 0.5

        public Orb(int dots)
        {
            _hwnd = CreateWindow();
            var scale = GetDpiForWindow(_hwnd) / 96f;
            _size = (int)MathF.Round(SizeDip * (scale > 0 ? scale : 1));

            var info = new BitmapInfoHeader { Size = sizeof(BitmapInfoHeader), Width = _size, Height = -_size, Planes = 1, BitCount = 32 };
            var screen = GetDC(0);
            _memDc = CreateCompatibleDC(screen);
            var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
            _bits = (uint*)bits;
            _ = SelectObject(_memDc, bitmap);
            _ = ReleaseDC(0, screen);

            _halo = BuildHalo(_size);
            _sprites = Enumerable.Range(0, 7).Select(i => BuildSprite(1f + (i * 0.5f))).ToArray();
            var golden = MathF.PI * (3 - MathF.Sqrt(5));
            _points = Enumerable.Range(0, dots).Select(i =>
            {
                var y = 1 - (2 * (i + 0.5f) / dots);
                var ring = MathF.Sqrt(1 - (y * y));
                return (MathF.Cos(golden * i) * ring, y, MathF.Sin(golden * i) * ring, i * 0.37f);
            }).ToArray();
        }

        public void Show()
        {
            var screenWidth = GetSystemMetrics(0);
            var work = default(Rect);
            _ = SystemParametersInfoW(0x30, 0, &work, 0); // SPI_GETWORKAREA, primary monitor (spike)
            var x = work.Left + ((work.Right - work.Left - _size) / 2);
            var y = work.Bottom - _size - 16;
            _ = SetWindowPos(_hwnd, -1, x, y, _size, _size, 0x0010 | 0x0040); // HWND_TOPMOST, NOACTIVATE | SHOWWINDOW
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "textflow-orb-spike.txt"), FormattableString.Invariant($"{x},{y},{_size},{_size}"));
            _ = screenWidth;
        }

        public void Render(float t, float level)
        {
            var pixels = new Span<uint>(_bits, _size * _size);
            _halo.CopyTo(pixels);
            var centre = _size / 2f;
            var radius = centre * 0.62f;
            var spin = t * MathF.Tau / 9f;
            var (sin, cos) = MathF.SinCos(spin);
            foreach (var (px, py, pz, phase) in _points)
            {
                var wobble = 1 + (0.04f * MathF.Sin((spin * 4) + phase)) + (level * 0.16f * MathF.Sin((t * 9) + (phase * 2)));
                var x = (px * cos) + (pz * sin);
                var depth = ((pz * cos) - (px * sin) + 1) / 2; // 0 back … 1 front
                var sx = centre + (radius * wobble * x);
                var sy = centre + (radius * wobble * py);
                var sprite = _sprites[Math.Clamp((int)(depth * 6.99f), 0, 6)];
                Stamp(pixels, sprite, sx, sy, 0.15f + (0.85f * depth));
            }

            var position = default(Point);
            _ = GetWindowRect(_hwnd, out var rect);
            position.X = rect.Left;
            position.Y = rect.Top;
            var size = new Size { Cx = _size, Cy = _size };
            var source = default(Point);
            var blend = new BlendFunction { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            _ = UpdateLayeredWindow(_hwnd, 0, &position, &size, _memDc, &source, 0, &blend, 2);
        }

        /// <summary>Adds a soft violet-white disc (premultiplied, additive, saturating).</summary>
        private void Stamp(Span<uint> pixels, float[] sprite, float cx, float cy, float intensity)
        {
            var side = (int)MathF.Sqrt(sprite.Length);
            var left = (int)(cx - (side / 2f));
            var top = (int)(cy - (side / 2f));
            for (var j = 0; j < side; j++)
            {
                var y = top + j;
                if ((uint)y >= (uint)_size)
                {
                    continue;
                }

                for (var i = 0; i < side; i++)
                {
                    var x = left + i;
                    var a = sprite[(j * side) + i] * intensity;
                    if ((uint)x >= (uint)_size || a <= 0.01f)
                    {
                        continue;
                    }

                    // Core is near white, rim violet (167,123,250).
                    var white = a * a;
                    ref var p = ref pixels[(y * _size) + x];
                    p = AddSaturate(p, a * 255, ((167 * (1 - white)) + (245 * white)) * a, ((123 * (1 - white)) + (235 * white)) * a, ((250 * (1 - white)) + (255 * white)) * a);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint AddSaturate(uint p, float a, float r, float g, float b)
        {
            var na = Math.Min(255, (int)(p >> 24) + (int)a);
            var nr = Math.Min(na, (int)((p >> 16) & 0xFF) + (int)r);
            var ng = Math.Min(na, (int)((p >> 8) & 0xFF) + (int)g);
            var nb = Math.Min(na, (int)(p & 0xFF) + (int)b);
            return ((uint)na << 24) | ((uint)nr << 16) | ((uint)ng << 8) | (uint)nb;
        }

        private static float[] BuildSprite(float radius)
        {
            var side = (int)MathF.Ceiling(radius * 2) + 2;
            var sprite = new float[side * side];
            var c = side / 2f;
            for (var j = 0; j < side; j++)
            {
                for (var i = 0; i < side; i++)
                {
                    var d = MathF.Sqrt(MathF.Pow(i + 0.5f - c, 2) + MathF.Pow(j + 0.5f - c, 2)) / radius;
                    sprite[(j * side) + i] = Math.Clamp(1 - (d * d), 0, 1);
                }
            }

            return sprite;
        }

        /// <summary>Soft violet glow with a faint dark core (premultiplied BGRA).</summary>
        private static uint[] BuildHalo(int size)
        {
            var halo = new uint[size * size];
            var c = size / 2f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var d = MathF.Sqrt(MathF.Pow(x + 0.5f - c, 2) + MathF.Pow(y + 0.5f - c, 2)) / c; // 0 centre … 1 edge
                    if (d >= 1)
                    {
                        continue;
                    }

                    var t = d / 1f;
                    var a = d < 0.62f ? 0.44f + (0.0f * t) : 0.44f * (1 - ((d - 0.62f) / 0.38f));
                    a = MathF.Max(0, a);
                    var mix = Math.Clamp(d / 0.62f, 0, 1); // dark navy core → violet rim
                    var r = (0x12 * (1 - mix)) + (0x5B * mix);
                    var g = (0x08 * (1 - mix)) + (0x2E * mix);
                    var b = (0x2E * (1 - mix)) + (0xC8 * mix);
                    halo[(y * size) + x] = ((uint)(a * 255) << 24) | ((uint)(r * a) << 16) | ((uint)(g * a) << 8) | (uint)(b * a);
                }
            }

            return halo;
        }

        private static nint CreateWindow()
        {
            var name = (char*)Marshal.StringToHGlobalUni("TextFlowOrbSpike");
            var wc = new WndClassEx { Size = (uint)sizeof(WndClassEx), WndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"), Instance = GetModuleHandleW(null), ClassName = name };
            _ = RegisterClassExW(ref wc);
            const uint exStyle = 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080 | 0x00000008; // LAYERED|TRANSPARENT|NOACTIVATE|TOOLWINDOW|TOPMOST
            return CreateWindowExW(exStyle, name, name, 0x80000000, 0, 0, 1, 1, 0, 0, wc.Instance, 0); // WS_POPUP
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size
    {
        public int Cx;
        public int Cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public nint WndProc;
        public int ClsExtra;
        public int WndExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* MenuName;
        public char* ClassName;
        public nint IconSm;
    }

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(ref WndClassEx wc);

    [LibraryImport("user32.dll")]
    private static partial nint CreateWindowExW(uint exStyle, char* className, char* name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfoW(uint action, uint param, void* value, uint winIni);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hwnd, out Rect rect);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hwnd, nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint dc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint obj);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindow(nint hwnd, nint dstDc, Point* dst, Size* size, nint srcDc, Point* src, uint key, BlendFunction* blend, uint flags);
}
