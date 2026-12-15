using TextFlow.Infrastructure.Feedback;

namespace TextFlow.Infrastructure.Tests.Feedback;

/// <summary>V0.2 H3 redesign: the orb drawn into a premultiplied buffer for a layered window.</summary>
public sealed class OrbRendererTests
{
    private const int Size = 88;
    private static readonly OrbFrame Calm = new(Time: 1.3f, Spin: 0.8f, Energy: 0.2f, Presence: 1, Flash: 0, OrbTint.Violet);

    [Fact]
    public void Corners_StayFullyTransparent_SoOnlyTheOrbShows()
    {
        var pixels = Render(Calm);

        Assert.All(new[] { 0, Size - 1, (Size - 1) * Size, (Size * Size) - 1 }, i => Assert.Equal(0u, pixels[i]));
    }

    [Fact]
    public void Centre_IsDrawn()
    {
        var pixels = Render(Calm);

        Assert.True(Alpha(pixels[((Size / 2) * Size) + (Size / 2)]) > 100);
    }

    [Fact]
    public void Pixels_ArePremultiplied()
    {
        var pixels = Render(Calm with { Flash = 1, Energy = 1 });

        Assert.All(pixels, p =>
        {
            var a = Alpha(p);
            Assert.True(((p >> 16) & 0xFF) <= a && ((p >> 8) & 0xFF) <= a && (p & 0xFF) <= a);
        });
    }

    [Fact]
    public void NoPresence_DrawsNothing()
    {
        Assert.All(Render(Calm with { Presence = 0 }), p => Assert.Equal(0u, p));
    }

    [Fact]
    public void SameFrame_SameImage()
    {
        Assert.Equal(Render(Calm), Render(Calm));
    }

    [Fact]
    public void SpinAndEnergy_MoveTheSurface()
    {
        Assert.NotEqual(Render(Calm), Render(Calm with { Spin = 1.6f }));
        Assert.NotEqual(Render(Calm), Render(Calm with { Energy = 1 }));
    }

    [Fact]
    public void Tint_ChangesTheColour()
    {
        static long Channel(uint[] pixels, int shift) => pixels.Sum(p => (long)((p >> shift) & 0xFF));

        var violet = Render(Calm);
        var red = Render(Calm with { Tint = OrbTint.Red });

        Assert.True(Channel(red, 16) > Channel(violet, 16));
        Assert.True(Channel(red, 0) < Channel(violet, 0));
    }

    [Fact]
    public void FadingIn_GrowsTheOrb()
    {
        static int Covered(uint[] pixels) => pixels.Count(p => p != 0);

        Assert.True(Covered(Render(Calm with { Presence = 0.3f })) < Covered(Render(Calm)));
    }

    /// <summary>The window eases the tint a little every frame: small steps must still arrive exactly.</summary>
    [Fact]
    public void Tint_EasedInSmallSteps_ReachesItsTarget()
    {
        var tint = OrbTint.Violet;
        for (var i = 0; i < 400; i++)
        {
            tint = tint.Toward(OrbTint.Green, 0.02f);
        }

        Assert.Equal(OrbTint.Green, tint);
    }

    [Fact]
    public void SmallBuffer_IsRefused()
    {
        var renderer = new OrbRenderer(Size);

        Assert.Throws<ArgumentException>(() => renderer.Render(new uint[10], Calm));
    }

    private static uint[] Render(OrbFrame frame)
    {
        var pixels = new uint[Size * Size];
        new OrbRenderer(Size).Render(pixels, frame);
        return pixels;
    }

    private static uint Alpha(uint p) => p >> 24;
}
