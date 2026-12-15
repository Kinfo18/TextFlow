using System.Numerics;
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
/// The island beside the orb (V0.2 H3 redesign): opens only for a notice or an error, with an icon per kind (never
/// colour alone), a title and what to do. Acrylic, never activated, clicks go through (ADR-0008 approach), so the caret
/// never moves; it slides out of the orb and fades away. UI thread only.
/// </summary>
internal sealed partial class DictationIsland : Window
{
    private const double HeightDip = 64;
    private const double MaxWidthDip = 420;
    private const double GapDip = 6;
    private const double BadgeDip = 32;

    private static readonly SolidColorBrush NoticeBrush = new(ColorHelper.FromArgb(0xFF, 0xD9, 0x77, 0x06));
    private static readonly SolidColorBrush ErrorBrush = new(ColorHelper.FromArgb(0xFF, 0xEF, 0x44, 0x44));

    // Segoe Fluent Icons.
    private const string InfoGlyph = "";
    private const string ErrorGlyph = "";

    private readonly Grid _layout;
    private readonly Border _badge;
    private readonly FontIcon _icon;
    private readonly TextBlock _title;
    private readonly TextBlock _detail;
    private readonly SystemBackdropConfiguration _backdrop = new() { IsInputActive = true };
    private int _shown; // a fade-out finishing late must not hide a newer message

    public DictationIsland()
    {
        _icon = new FontIcon { FontSize = 16, Foreground = new SolidColorBrush(Colors.White) };
        _badge = new Border
        {
            Width = BadgeDip,
            Height = BadgeDip,
            CornerRadius = new CornerRadius(BadgeDip / 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _icon,
        };
        var divider = new Rectangle { Width = 1, Height = 30, Opacity = 0.18, VerticalAlignment = VerticalAlignment.Center };
        divider.SetValue(Shape.FillProperty, Application.Current.Resources["TextFillColorPrimaryBrush"]);

        _title = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _detail = new TextBlock { FontSize = 12.5, Opacity = 0.78, TextTrimming = TextTrimming.CharacterEllipsis };
        var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { _title, _detail } };

        _layout = new Grid
        {
            Padding = new Thickness(14, 0, 22, 0),
            ColumnSpacing = 14,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        Grid.SetColumn(divider, 1);
        Grid.SetColumn(text, 2);
        _layout.Children.Add(_badge);
        _layout.Children.Add(divider);
        _layout.Children.Add(text);
        Content = _layout;
        ElementCompositionPreview.SetIsTranslationEnabled(_layout, true);

        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        PopupInterop.MakeNonActivating(Hwnd);
        PopupInterop.MakeClickThrough(Hwnd);
        WindowStyling.TryRoundCorners(Hwnd);
        TryEnableAcrylic();
    }

    public nint Hwnd { get; }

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

    /// <summary>Opens beside <paramref name="orb"/> (physical pixels), vertically centred on it.</summary>
    public void Show(DictationOrbMessage message, RectInt32 orb, double scale)
    {
        ArgumentNullException.ThrowIfNull(message);
        _shown++;
        _title.Text = message.Text;
        _detail.Text = message.Detail;
        (_icon.Glyph, _badge.Background) = message.Kind == DictationOrbKind.Error ? (ErrorGlyph, ErrorBrush) : (InfoGlyph, NoticeBrush);

        _layout.Measure(new Windows.Foundation.Size(MaxWidthDip, HeightDip));
        var widthDip = Math.Min(MaxWidthDip, Math.Ceiling(_layout.DesiredSize.Width) + 2);
        var width = (int)Math.Round(widthDip * scale);
        var height = (int)Math.Round(HeightDip * scale);
        var bounds = new RectInt32(orb.X + orb.Width + (int)Math.Round(GapDip * scale), orb.Y + ((orb.Height - height) / 2), width, height);

        var wasVisible = AppWindow.IsVisible;
        AppWindow.MoveAndResize(bounds);
        if (AppWindow.Size.Width != bounds.Width || AppWindow.Size.Height != bounds.Height)
        {
            AppWindow.MoveAndResize(bounds); // a DPI change on the way rescaled it (see MenuPopup.ShowAt)
        }

        AppWindow.Show(activateWindow: false);
        PopupInterop.BringToTopmost(Hwnd);
        if (wasVisible)
        {
            Settle(); // it may have been fading out: a newer message must not stay invisible
        }
        else
        {
            SlideIn();
        }
    }

    /// <summary>Fades out, then hides (at once when animations are off).</summary>
    public void Hide()
    {
        if (!AppWindow.IsVisible)
        {
            return;
        }

        var shown = ++_shown;
        if (!AnimationsEnabled())
        {
            AppWindow.Hide();
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(_layout);
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, 0);
        fade.Duration = TimeSpan.FromMilliseconds(150);
        var batch = visual.Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        visual.StartAnimation("Opacity", fade);
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (_shown == shown)
            {
                AppWindow.Hide();
            }
        };
    }

    /// <summary>Slides out of the orb: from a little to the left, fading in (~0.26 s, only while it runs).</summary>
    private void SlideIn()
    {
        var visual = ElementCompositionPreview.GetElementVisual(_layout);
        Settle();
        if (!AnimationsEnabled())
        {
            return;
        }

        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1), new Vector2(0.3f, 1));
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(-18, 0, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, ease);
        slide.Duration = TimeSpan.FromMilliseconds(260);
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, ease);
        fade.Duration = slide.Duration;
        visual.StartAnimation("Translation", slide);
        visual.StartAnimation("Opacity", fade);
    }

    private void Settle()
    {
        var visual = ElementCompositionPreview.GetElementVisual(_layout);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Translation");
        visual.Opacity = 1;
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
    }

    private static bool AnimationsEnabled() => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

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
