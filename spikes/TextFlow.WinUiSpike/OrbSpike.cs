using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics;

namespace TextFlow.WinUiSpike;

/// <summary>
/// ORB redesign spike (V0.2 H3, 2026-12-14): can a WinUI 3 window be truly transparent (round orb, no pill), stay
/// non-activating and click-through, and animate a particle sphere cheaply? The sphere is animated by the compositor
/// alone (expression animations over one time property): our code does no per-frame work.
/// <c>TextFlow.WinUiSpike orb [dots=300] [nolayered] [seconds=40]</c>. Bounds go to %TEMP%\textflow-orb-spike.txt.
/// </summary>
internal static partial class OrbSpike
{
    private const double SizeDip = 112;
    private static bool s_extendFrame;

    public static bool TryRun(string[] args)
    {
        var at = Array.IndexOf(args, "orb");
        if (at < 0)
        {
            return false;
        }

        var rest = args.Skip(at + 1).ToArray();
        var dots = rest.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0 && n < 5000, 300);
        var layered = !rest.Contains("nolayered");
        s_extendFrame = rest.Contains("dwm");
        var seconds = rest.Where(a => a.StartsWith("s=", StringComparison.Ordinal)).Select(a => int.Parse(a[2..], System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault(40);

        var window = new OrbWindow(dots, layered);
        window.ShowBottomCentre();
        Console.WriteLine($"orb: {dots} puntos, layered={layered}, pid={Environment.ProcessId}, {seconds} s");

        var timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => Application.Current.Exit();
        timer.Start();

        // Halfway: "speaking" (louder wobble), to see the level reaction.
        var talk = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        talk.Interval = TimeSpan.FromSeconds(seconds / 2.0);
        talk.IsRepeating = false;
        talk.Tick += (_, _) => window.SetLevel(1f);
        talk.Start();
        return true;
    }

    private sealed partial class OrbWindow : Window
    {
        private readonly CompositionPropertySet _props;
        private readonly nint _hwnd;
        private readonly bool _layered;
        private static readonly bool LateLayer = Environment.GetCommandLineArgs().Contains("late");
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _clock;

        public OrbWindow(int dots, bool layered)
        {
            SystemBackdrop = new TransparentBackdrop();
            var root = new Grid { Width = SizeDip, Height = SizeDip };
            Content = root;

            _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var presenter = OverlappedPresenter.CreateForContextMenu();
            presenter.IsAlwaysOnTop = true;
            AppWindow.SetPresenter(presenter);
            AppWindow.IsShownInSwitchers = false;
            _layered = layered;
            MakeNonActivating(_hwnd, layered && !LateLayer);
            if (s_extendFrame)
            {
                var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                Marshal.ThrowExceptionForHR(DwmExtendFrameIntoClientArea(_hwnd, ref margins));
            }

            var compositor = ElementCompositionPreview.GetElementVisual(root).Compositor;
            _props = compositor.CreatePropertySet();
            _props.InsertScalar("T", 0f);
            _props.InsertScalar("L", 0f);

            var container = compositor.CreateContainerVisual();
            container.Size = new Vector2((float)SizeDip);
            container.Children.InsertAtBottom(Halo(compositor));
            AddDots(compositor, container, dots);
            ElementCompositionPreview.SetElementChildVisual(root, container);

            var spin = compositor.CreateScalarKeyFrameAnimation();
            spin.InsertKeyFrame(0, 0f);
            spin.InsertKeyFrame(1, MathF.Tau, compositor.CreateLinearEasingFunction());
            spin.Duration = TimeSpan.FromSeconds(9);
            spin.IterationBehavior = AnimationIterationBehavior.Forever;
            var args = Environment.GetCommandLineArgs();
            var fps = args.Where(a => a.StartsWith("fps=", StringComparison.Ordinal))
                .Select(a => int.Parse(a[4..], System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault(0);
            if (fps > 0)
            {
                // Our own clock at a capped rate: the compositor only draws when T changes.
                var started = Environment.TickCount64;
                _clock = DispatcherQueue.CreateTimer();
                _clock.Interval = TimeSpan.FromMilliseconds(1000.0 / fps);
                _clock.Tick += (_, _) => _props.InsertScalar("T", (Environment.TickCount64 - started) / 9000f * MathF.Tau % MathF.Tau);
                _clock.Start();
            }
            else if (!args.Contains("still"))
            {
                _props.StartAnimation("T", spin);
            }
        }

        public void SetLevel(float level)
        {
            var compositor = _props.Compositor;
            var ease = compositor.CreateScalarKeyFrameAnimation();
            ease.InsertKeyFrame(1, level);
            ease.Duration = TimeSpan.FromMilliseconds(300);
            _props.StartAnimation("L", ease);
        }

        public void ShowBottomCentre()
        {
            // Activate once off-screen (a WinUI window renders nothing before), then show without activation.
            AppWindow.MoveAndResize(new RectInt32(-32000, -32000, 10, 10));
            Activate();
            AppWindow.Hide();

            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            var scale = Native.DpiScale(_hwnd);
            var size = (int)Math.Round(SizeDip * scale);
            var bounds = new RectInt32(area.X + ((area.Width - size) / 2), area.Y + area.Height - size - (int)(16 * scale), size, size);
            AppWindow.MoveAndResize(bounds);
            AppWindow.Show(activateWindow: false);
            if (_layered && LateLayer)
            {
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => MakeNonActivating(_hwnd, layered: true));
            }
            File.WriteAllText(
                Path.Combine(Path.GetTempPath(), "textflow-orb-spike.txt"),
                FormattableString.Invariant($"{bounds.X},{bounds.Y},{bounds.Width},{bounds.Height}"));
        }

        /// <summary>Soft violet glow plus a faint dark core, so the dots read on light and dark desktops.</summary>
        private static SpriteVisual Halo(Compositor compositor)
        {
            var brush = compositor.CreateRadialGradientBrush();
            brush.ColorStops.Add(compositor.CreateColorGradientStop(0f, ColorHelper.FromArgb(0x70, 0x12, 0x08, 0x2E)));
            brush.ColorStops.Add(compositor.CreateColorGradientStop(0.62f, ColorHelper.FromArgb(0x55, 0x3B, 0x1A, 0x8C)));
            brush.ColorStops.Add(compositor.CreateColorGradientStop(1f, ColorHelper.FromArgb(0x00, 0x8B, 0x5C, 0xF6)));
            var halo = compositor.CreateSpriteVisual();
            halo.Size = new Vector2((float)SizeDip);
            halo.Brush = brush;
            return halo;
        }

        /// <summary>
        /// Fibonacci sphere; each dot's offset, opacity and scale are one expression of T (spin) and L (voice level),
        /// evaluated by the compositor every frame.
        /// </summary>
        private void AddDots(Compositor compositor, ContainerVisual container, int count)
        {
            var dotBrush = compositor.CreateRadialGradientBrush();
            dotBrush.ColorStops.Add(compositor.CreateColorGradientStop(0f, ColorHelper.FromArgb(0xFF, 0xF1, 0xE8, 0xFF)));
            dotBrush.ColorStops.Add(compositor.CreateColorGradientStop(0.45f, ColorHelper.FromArgb(0xFF, 0xA7, 0x7B, 0xFA)));
            dotBrush.ColorStops.Add(compositor.CreateColorGradientStop(1f, ColorHelper.FromArgb(0x00, 0x8B, 0x5C, 0xF6)));

            const float dot = 4f;
            var centre = (float)SizeDip / 2;
            var radius = centre * 0.62f;
            var golden = MathF.PI * (3 - MathF.Sqrt(5));
            var rotateX = "(x*Cos(p.T) + z*Sin(p.T))";
            var depth = "(z*Cos(p.T) - x*Sin(p.T))";
            var wobble = "(1 + 0.04*Sin(p.T*4 + ph) + p.L*0.16*Sin(p.T*11 + ph*2))";

            var offset = compositor.CreateExpressionAnimation(
                $"Vector3(c + r*{wobble}*{rotateX} - h, c + r*{wobble}*y - h, 0)");
            var opacity = compositor.CreateExpressionAnimation($"0.12 + 0.88*({depth} + 1)/2");
            var scale = compositor.CreateExpressionAnimation($"Vector3(0.55 + 0.6*({depth} + 1)/2, 0.55 + 0.6*({depth} + 1)/2, 1)");
            foreach (var animation in new[] { offset, opacity, scale })
            {
                animation.SetReferenceParameter("p", _props);
                animation.SetScalarParameter("c", centre);
                animation.SetScalarParameter("r", radius);
                animation.SetScalarParameter("h", dot / 2);
            }

            for (var i = 0; i < count; i++)
            {
                var y = 1 - (2 * (i + 0.5f) / count);
                var ring = MathF.Sqrt(1 - (y * y));
                var x = MathF.Cos(golden * i) * ring;
                var z = MathF.Sin(golden * i) * ring;
                var visual = compositor.CreateSpriteVisual();
                visual.Size = new Vector2(dot);
                visual.CenterPoint = new Vector3(dot / 2, dot / 2, 0);
                visual.Brush = dotBrush;
                foreach (var animation in new[] { offset, opacity, scale })
                {
                    animation.SetScalarParameter("x", x);
                    animation.SetScalarParameter("y", y);
                    animation.SetScalarParameter("z", z);
                    animation.SetScalarParameter("ph", i * 0.37f);
                }

                visual.StartAnimation("Offset", offset);
                visual.StartAnimation("Opacity", opacity);
                visual.StartAnimation("Scale", scale);
                container.Children.InsertAtTop(visual);
            }
        }

        private static void MakeNonActivating(nint hwnd, bool layered)
        {
            const int gwlExStyle = -20;
            const long noActivate = 0x08000000, toolWindow = 0x80, layeredStyle = 0x00080000, transparent = 0x20;
            var style = (long)Native.GetWindowLongPtr(hwnd, gwlExStyle) | noActivate | toolWindow;
            if (layered)
            {
                style |= layeredStyle | transparent;
            }

            Native.SetWindowLongPtr(hwnd, gwlExStyle, (nint)style);
            if (layered)
            {
                SetLayeredWindowAttributes(hwnd, 0, 255, 0x2);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Margins
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [LibraryImport("dwmapi.dll")]
        private static partial int DwmExtendFrameIntoClientArea(nint hwnd, ref Margins margins);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
    }

    /// <summary>
    /// A fully transparent system backdrop: the window shows only what XAML/composition draws (WinUIEx's
    /// TransparentTintBackdrop technique). The brush comes from the system compositor, which needs a
    /// Windows.System.DispatcherQueue on this thread.
    /// </summary>
    private sealed partial class TransparentBackdrop : Microsoft.UI.Xaml.Media.SystemBackdrop
    {
        private static Windows.UI.Composition.Compositor? s_compositor;
        private static nint s_queueController;

        protected override void OnTargetConnected(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
        {
            base.OnTargetConnected(connectedTarget, xamlRoot);
            if (Windows.System.DispatcherQueue.GetForCurrentThread() is null && s_queueController == 0)
            {
                var options = new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2, ApartmentType = 0 };
                Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out s_queueController));
            }

            s_compositor ??= new Windows.UI.Composition.Compositor();
            connectedTarget.SystemBackdrop = s_compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        }

        protected override void OnTargetDisconnected(Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop disconnectedTarget)
        {
            disconnectedTarget.SystemBackdrop = null;
            base.OnTargetDisconnected(disconnectedTarget);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DispatcherQueueOptions
        {
            public int Size;
            public int ThreadType;
            public int ApartmentType;
        }

        [LibraryImport("CoreMessaging.dll")]
        private static partial int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);
    }
}
