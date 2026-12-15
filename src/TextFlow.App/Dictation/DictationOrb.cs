using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using TextFlow.App.Menu;
using TextFlow.Core.Dictation;
using TextFlow.Infrastructure.Windows;
using Windows.Graphics;
using WinRT;

namespace TextFlow.App.Dictation;

/// <summary>
/// The dictation indicator (V0.2 H3): a small pill at the bottom centre of the monitor the user works on. Never takes
/// the focus and lets clicks through (ADR-0008 approach, plus WS_EX_TRANSPARENT), so the caret never moves. Each state has
/// its own icon and text, not only a colour; while listening a ring pulses and the seconds count. UI thread only.
/// </summary>
internal sealed partial class DictationOrb : Window
{
    public const double WidthDip = 272;
    public const double HeightDip = 48;
    public const double BottomGapDip = 28;
    private const double DotDip = 30;

    private static readonly Windows.UI.Color Blue = ColorHelper.FromArgb(0xFF, 0x3B, 0x82, 0xF6);
    private static readonly Windows.UI.Color Violet = ColorHelper.FromArgb(0xFF, 0x8B, 0x5C, 0xF6);
    private static readonly SolidColorBrush DoneBrush = new(ColorHelper.FromArgb(0xFF, 0x16, 0xA3, 0x4A));
    private static readonly SolidColorBrush NoticeBrush = new(ColorHelper.FromArgb(0xFF, 0xD9, 0x77, 0x06));
    private static readonly SolidColorBrush ErrorBrush = new(ColorHelper.FromArgb(0xFF, 0xDC, 0x26, 0x26));
    private static readonly LinearGradientBrush BrandBrush = new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = new Windows.Foundation.Point(1, 1),
        GradientStops = { new GradientStop { Color = Blue, Offset = 0 }, new GradientStop { Color = Violet, Offset = 1 } },
    };

    // Segoe Fluent Icons.
    private const string MicGlyph = "";
    private const string CheckGlyph = "";
    private const string InfoGlyph = "";
    private const string WarningGlyph = "";

    private readonly Grid _layout;
    private readonly Ellipse _pulse;
    private readonly Border _dot;
    private readonly FontIcon _icon;
    private readonly ProgressRing _spinner;
    private readonly TextBlock _text;
    private readonly TextBlock _seconds;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _clock;
    private readonly SystemBackdropConfiguration _backdrop = new() { IsInputActive = true };
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _autoHide;
    private long _listeningSince;

    public DictationOrb()
    {
        _pulse = new Ellipse { Width = DotDip, Height = DotDip, Fill = BrandBrush, Opacity = 0 };
        _icon = new FontIcon { FontSize = 14, Foreground = new SolidColorBrush(Colors.White) };
        _spinner = new ProgressRing { Width = 18, Height = 18, IsActive = false, Visibility = Visibility.Collapsed };
        _dot = new Border
        {
            Width = DotDip,
            Height = DotDip,
            CornerRadius = new CornerRadius(DotDip / 2),
            Background = BrandBrush,
            Child = _icon,
        };

        var badge = new Grid { Width = DotDip, Height = DotDip, VerticalAlignment = VerticalAlignment.Center };
        badge.Children.Add(_pulse);
        badge.Children.Add(_dot);
        badge.Children.Add(_spinner);

        _text = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _seconds = new TextBlock
        {
            FontSize = 12,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _layout = new Grid
        {
            Padding = new Thickness(10, 0, 16, 0),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition(),
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        Grid.SetColumn(_text, 1);
        Grid.SetColumn(_seconds, 2);
        _layout.Children.Add(badge);
        _layout.Children.Add(_text);
        _layout.Children.Add(_seconds);
        Content = _layout;

        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        PopupInterop.MakeNonActivating(Hwnd);
        PopupInterop.MakeClickThrough(Hwnd);
        WindowStyling.TryRoundCorners(Hwnd);
        TryEnableAcrylic();

        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromMilliseconds(250);
        _clock.IsRepeating = true;
        _clock.Tick += (_, _) => UpdateSeconds();

        // One timer, restarted by every state: a late auto-hide can never hide a newer state.
        _autoHide = DispatcherQueue.CreateTimer();
        _autoHide.IsRepeating = false;
        _autoHide.Tick += (_, _) => Hide();
    }

    public nint Hwnd { get; }

    public bool IsVisible => AppWindow.IsVisible;

    /// <summary>A WinUI window renders nothing until activated once: do it off-screen at startup, like the menu.</summary>
    public void Prime()
    {
        AppWindow.MoveAndResize(new RectInt32(-32000, -32000, 10, 10));
        Activate();
        AppWindow.Hide();
    }

    /// <summary>Text and acrylic tint follow the theme chosen in Configuración.</summary>
    public void ApplyTheme(AppTheme theme)
    {
        _layout.RequestedTheme = theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        _backdrop.Theme = theme switch
        {
            AppTheme.Light => SystemBackdropTheme.Light,
            AppTheme.Dark => SystemBackdropTheme.Dark,
            _ => SystemBackdropTheme.Default,
        };
    }

    public void Show(DictationOrbMessage message, OrbPlacement placement)
    {
        _text.Text = message.Text;
        var listening = message.Kind == DictationOrbKind.Listening;
        var processing = message.Kind == DictationOrbKind.Processing;

        _spinner.IsActive = processing;
        _spinner.Visibility = processing ? Visibility.Visible : Visibility.Collapsed;
        _dot.Visibility = processing ? Visibility.Collapsed : Visibility.Visible;
        (_icon.Glyph, _dot.Background) = message.Kind switch
        {
            DictationOrbKind.Done => (CheckGlyph, (Brush)DoneBrush),
            DictationOrbKind.Notice => (InfoGlyph, NoticeBrush),
            DictationOrbKind.Error => (WarningGlyph, ErrorBrush),
            _ => (MicGlyph, BrandBrush),
        };

        if (listening)
        {
            _listeningSince = Environment.TickCount64;
            UpdateSeconds();
            _clock.Start();
            Pulse(on: true);
        }
        else
        {
            _clock.Stop();
            _seconds.Text = string.Empty;
            Pulse(on: false);
        }

        ShowAt(placement.Bounds(WidthDip, HeightDip, BottomGapDip));
        _autoHide.Stop();
        if (message.Visible != Timeout.InfiniteTimeSpan)
        {
            _autoHide.Interval = message.Visible;
            _autoHide.Start();
        }
    }

    public void Hide()
    {
        _autoHide.Stop();
        _clock.Stop();
        _spinner.IsActive = false;
        Pulse(on: false);
        AppWindow.Hide();
    }

    private void UpdateSeconds()
    {
        var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - _listeningSince);
        _seconds.Text = elapsed.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    private void ShowAt(RectInt32 bounds)
    {
        AppWindow.MoveAndResize(bounds);
        if (AppWindow.Size.Width != bounds.Width || AppWindow.Size.Height != bounds.Height)
        {
            AppWindow.MoveAndResize(bounds); // a DPI change on the way rescaled it (see MenuPopup.ShowAt)
        }

        AppWindow.Show(activateWindow: false);
        PopupInterop.BringToTopmost(Hwnd);
    }

    /// <summary>A ring that grows and fades behind the microphone; still when Windows animations are off.</summary>
    private void Pulse(bool on)
    {
        var visual = ElementCompositionPreview.GetElementVisual(_pulse);
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        if (!on || !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            visual.Opacity = 0;
            return;
        }

        var compositor = visual.Compositor;
        visual.CenterPoint = new System.Numerics.Vector3((float)(DotDip / 2), (float)(DotDip / 2), 0);
        var grow = compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(0, System.Numerics.Vector3.One);
        grow.InsertKeyFrame(1, new System.Numerics.Vector3(1.6f, 1.6f, 1));
        grow.Duration = TimeSpan.FromMilliseconds(1100);
        grow.IterationBehavior = AnimationIterationBehavior.Forever;

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0.45f);
        fade.InsertKeyFrame(1, 0);
        fade.Duration = grow.Duration;
        fade.IterationBehavior = AnimationIterationBehavior.Forever;

        visual.StartAnimation("Scale", grow);
        visual.StartAnimation("Opacity", fade);
    }

    private void TryEnableAcrylic()
    {
        if (!DesktopAcrylicController.IsSupported())
        {
            return;
        }

        var acrylic = new DesktopAcrylicController();
        acrylic.AddSystemBackdropTarget(this.As<ICompositionSupportsSystemBackdrop>());
        acrylic.SetSystemBackdropConfiguration(_backdrop);
        Closed += (_, _) => acrylic.Dispose();
    }
}
