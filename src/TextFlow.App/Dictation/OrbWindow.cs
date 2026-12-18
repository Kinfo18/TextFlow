using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using TextFlow.Core.Dictation;
using TextFlow.Infrastructure.Feedback;
using Windows.Graphics;

namespace TextFlow.App.Dictation;

/// <summary>
/// The orb itself (V0.2 H3 redesign): a plain Win32 layered window fed by <see cref="OrbRenderer"/> through
/// UpdateLayeredWindow at <see cref="FramesPerSecond"/>, only while visible. Per-pixel transparency, never activated,
/// clicks go through (WS_EX_LAYERED | WS_EX_TRANSPARENT). WinUI composition was dropped after the spike: any running
/// animation redrew at the display rate (~25 % of a core) and a click-through WinUI window did not paint otherwise.
/// Its motion tells the state: listening moves with the voice, writing spins fast, done flashes green and shrinks. UI thread only.
/// </summary>
internal sealed unsafe partial class OrbWindow : IDisposable
{
    public const double SizeDip = 88;
    private const int FramesPerSecond = 30;
    private const float FadeSeconds = 0.18f;
    private const string ClassName = "TextFlowDictationOrb";

    private static ushort s_class;

    private readonly DispatcherQueueTimer _clock;
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly nint _hwnd;
    private nint _memDc;
    private nint _bitmap;
    private uint* _bits;
    private OrbRenderer? _renderer;
    private RectInt32 _bounds;
    private bool _animate = true;

    // Animation state.
    private DictationOrbKind _kind;
    private bool _showing; // wanted on screen (false while fading out)
    private bool _windowShown; // the window is on screen, fading or not
    private float _presence;
    private float _spin;
    private float _speed;
    private float _energy;
    private float _flash;
    private float? _level; // the voice, 0…1; null until the first one comes
    private OrbTint _tint = OrbTint.Violet;
    private double _last;

    public OrbWindow(DispatcherQueue ui)
    {
        _hwnd = CreateOrbWindow();
        _clock = ui.CreateTimer();
        _clock.Interval = TimeSpan.FromMilliseconds(1000.0 / FramesPerSecond);
        _clock.IsRepeating = true;
        _clock.Tick += (_, _) => Tick();
    }

    /// <summary>Animates even with Windows' animation effects off (the design preview, to measure the cost).</summary>
    public static bool ForceAnimation { get; set; }

    public bool IsVisible => _showing;

    /// <summary>Where the orb is, in physical pixels (the island opens beside it).</summary>
    public RectInt32 Bounds => _bounds;

    /// <summary>Shows the orb at <paramref name="placement"/> if hidden (a visible orb stays put) in the look of <paramref name="kind"/>.</summary>
    public void Show(OrbPlacement placement, DictationOrbKind kind)
    {
        if (!_windowShown)
        {
            // Hidden: place it where the user works now. While it fades out it stays put and simply comes back.
            Place(placement);
            _presence = 0;
            _spin = 0;
            _tint = TintOf(kind);
            Draw(); // presence 0: the last frame of the previous phrase must not flash at the new place
        }

        if (kind == DictationOrbKind.Done && _kind != DictationOrbKind.Done)
        {
            _flash = 1;
        }

        if (kind != DictationOrbKind.Listening || _kind != DictationOrbKind.Listening || !_showing)
        {
            _level = null;
        }

        _kind = kind;
        _showing = true;
        _animate = ForceAnimation || new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        _ = SetWindowPos(_hwnd, -1, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, SwpNoActivate | SwpShowWindow);
        _windowShown = true;
        if (_bits == null)
        {
            _clock.Stop(); // no buffer: nothing to draw; the island and the sound still tell what happens
        }
        else if (_animate)
        {
            _last = _time.Elapsed.TotalSeconds;
            _clock.Start();
        }
        else
        {
            // Windows' "animation effects" are off: one still frame per state.
            _clock.Stop();
            _presence = 1;
            _tint = TintOf(kind);
            Draw();
        }
    }

    /// <summary>How loud the voice is, 0…1 (V0.2 H3.2): moves the orb while listening. Null: unknown, it breathes.</summary>
    public void SetLevel(float? level) => _level = _kind == DictationOrbKind.Listening ? level : null;

    /// <summary>Fades out (at once when animations are off).</summary>
    public void Hide()
    {
        _showing = false;
        if (!_animate || _presence <= 0)
        {
            HideNow();
        }
    }

    public void Dispose()
    {
        _clock.Stop();
        ReleaseBuffer();
        _ = DestroyWindow(_hwnd);
    }

    private void HideNow()
    {
        _clock.Stop();
        _presence = 0;
        _showing = false;
        _windowShown = false;
        _ = ShowWindow(_hwnd, SwHide);
    }

    private void Place(OrbPlacement placement)
    {
        _bounds = placement.Bounds(SizeDip, SizeDip, bottomGapDip: 20);
        if (_renderer?.Size != _bounds.Width)
        {
            ReleaseBuffer();
            _renderer = CreateBuffer(_bounds.Width) ? new OrbRenderer(_bounds.Width) : null;
        }
    }

    private void Tick()
    {
        var now = _time.Elapsed.TotalSeconds;
        var dt = (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;

        _presence = Math.Clamp(_presence + ((_showing ? dt : -dt) / FadeSeconds), 0, 1);
        if (!_showing && _presence <= 0)
        {
            HideNow();
            return;
        }

        var (speed, energy) = _kind switch
        {
            DictationOrbKind.Listening when _level is { } level => (0.7f + (0.8f * level), 0.05f + (0.95f * level)),
            DictationOrbKind.Listening => (0.7f, 0.22f + (0.12f * (float)Math.Sin(now * 3))), // breathing: no level yet
            DictationOrbKind.Processing => (3.2f, 0.12f),
            _ => (0.35f, 0.03f),
        };
        var follow = 1 - MathF.Exp(-dt * 6); // ~0.15 s to settle
        _speed += (speed - _speed) * follow;
        _energy += (energy - _energy) * (energy > _energy ? 1 - MathF.Exp(-dt * 18) : follow); // up with the syllable, down gently
        _spin = (_spin + (_speed * dt)) % MathF.Tau;
        _flash = MathF.Max(0, _flash - (dt / 0.6f));
        _tint = _tint.Toward(TintOf(_kind), follow);
        Draw((float)(now % (20 * Math.PI))); // a common period of the ripples: float keeps its precision for ever
    }

    private void Draw(float time = 0)
    {
        if (_renderer is null || _bits == null)
        {
            return;
        }

        var size = _renderer.Size;
        _renderer.Render(new Span<uint>(_bits, size * size), new OrbFrame(time, _spin, _energy, _presence, _flash, _tint));
        var position = new Point { X = _bounds.X, Y = _bounds.Y };
        var extent = new Size { Cx = size, Cy = size };
        var source = default(Point);
        var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
        _ = UpdateLayeredWindow(_hwnd, 0, &position, &extent, _memDc, &source, 0, &blend, UlwAlpha);
    }

    private static OrbTint TintOf(DictationOrbKind kind) => kind switch
    {
        DictationOrbKind.Done => OrbTint.Green,
        DictationOrbKind.Notice => OrbTint.Amber,
        DictationOrbKind.Error => OrbTint.Red,
        _ => OrbTint.Violet,
    };

    private bool CreateBuffer(int size)
    {
        var header = new BitmapInfoHeader { Size = sizeof(BitmapInfoHeader), Width = size, Height = -size, Planes = 1, BitCount = 32 };
        var screen = GetDC(0);
        _memDc = CreateCompatibleDC(screen);
        _bitmap = CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
        _ = ReleaseDC(0, screen);
        if (_memDc == 0 || _bitmap == 0)
        {
            ReleaseBuffer();
            return false;
        }

        _bits = (uint*)bits;
        _ = SelectObject(_memDc, _bitmap);
        return true;
    }

    private void ReleaseBuffer()
    {
        _bits = null;
        if (_memDc != 0)
        {
            _ = DeleteDC(_memDc);
            _memDc = 0;
        }

        if (_bitmap != 0)
        {
            _ = DeleteObject(_bitmap);
            _bitmap = 0;
        }
    }

    private static nint CreateOrbWindow()
    {
        var instance = GetModuleHandleW(null);
        fixed (char* name = ClassName)
        {
            if (s_class == 0)
            {
                var wc = new WndClassEx
                {
                    Size = (uint)sizeof(WndClassEx),
                    WndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
                    Instance = instance,
                    ClassName = name,
                };
                s_class = RegisterClassExW(ref wc);
            }

            // LAYERED | TRANSPARENT (clicks go through) | NOACTIVATE | TOOLWINDOW (no taskbar, no Alt+Tab) | TOPMOST.
            const uint exStyle = 0x00080000 | 0x00000020 | 0x08000000 | 0x00000080 | 0x00000008;
            return CreateWindowExW(exStyle, name, name, WsPopup, 0, 0, 1, 1, 0, 0, instance, 0);
        }
    }

    private const uint WsPopup = 0x80000000;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int SwHide = 0;
    private const byte AcSrcAlpha = 1;
    private const uint UlwAlpha = 2;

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
    private static partial nint CreateWindowExW(
        uint exStyle, char* className, char* name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int command);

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

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint obj);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindow(
        nint hwnd, nint dstDc, Point* dst, Size* size, nint srcDc, Point* src, uint key, BlendFunction* blend, uint flags);
}
