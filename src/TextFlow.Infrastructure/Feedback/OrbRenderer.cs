using System.Runtime.CompilerServices;

namespace TextFlow.Infrastructure.Feedback;

/// <summary>The orb's colour: violet while dictating, then green / amber / red for done / notice / error.</summary>
public readonly record struct OrbTint(byte R, byte G, byte B)
{
    public static OrbTint Violet { get; } = new(0xA7, 0x7B, 0xFA);

    public static OrbTint Green { get; } = new(0x4A, 0xDE, 0x80);

    public static OrbTint Amber { get; } = new(0xFB, 0xBF, 0x24);

    public static OrbTint Red { get; } = new(0xF8, 0x71, 0x71);

    /// <summary>The colour <paramref name="amount"/> (0…1) of the way to <paramref name="other"/>.</summary>
    public OrbTint Toward(OrbTint other, float amount)
    {
        var t = Math.Clamp(amount, 0, 1);
        return new(Step(R, other.R, t), Step(G, other.G, t), Step(B, other.B, t));
    }

    /// <summary>Rounded, and at least one level per step: repeated small steps always arrive.</summary>
    private static byte Step(byte from, byte to, float t)
    {
        var next = (int)MathF.Round(from + ((to - from) * t));
        if (next == from && from != to && t > 0)
        {
            next += Math.Sign(to - from);
        }

        return (byte)next;
    }
}

/// <summary>
/// One frame of the orb. <paramref name="Spin"/> is the turn around the vertical axis in radians (the caller
/// accumulates it: faster while writing); <paramref name="Energy"/> (0…1) swells and ripples it: the voice level;
/// <paramref name="Presence"/> (0…1) grows and fades it in or out; <paramref name="Flash"/> (0…1) brightens and
/// tightens it (done).
/// </summary>
public readonly record struct OrbFrame(float Time, float Spin, float Energy, float Presence, float Flash, OrbTint Tint);

/// <summary>
/// Draws the dictation orb (V0.2 H3 redesign): a sphere of glowing dots, the nearest ones linked like neurons, over
/// a dark halo so it reads on light and dark desktops. Plain arithmetic into a premultiplied BGRA buffer, so a layered
/// window can show it with per-pixel transparency; about 0.1 ms a frame at 110 px. Not thread-safe.
/// </summary>
public sealed class OrbRenderer
{
    public const int DefaultDots = 340;
    private const float SphereRadius = 0.64f; // of half the size; the halo fills the rest

    private static readonly (byte R, byte G, byte B) Core = (0x0E, 0x08, 0x24);

    private readonly float[] _distance; // per pixel, 0 at the centre … 1 at the window's inscribed circle
    private readonly (float X, float Y, float Z, float Phase)[] _points;
    private readonly (int A, int B)[] _links;
    private readonly float _dot; // dot radius in pixels at the front; the back ones are smaller
    private readonly float[] _sx;
    private readonly float[] _sy;
    private readonly float[] _depth;
    private readonly float[] _rim; // 0 facing the viewer … 1 on the silhouette: the edge glows, like a shell

    public OrbRenderer(int size, int dots = DefaultDots)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 16);
        ArgumentOutOfRangeException.ThrowIfLessThan(dots, 8);
        Size = size;

        var centre = size / 2f;
        _distance = new float[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                _distance[(y * size) + x] = MathF.Sqrt(Square(x + 0.5f - centre) + Square(y + 0.5f - centre)) / centre;
            }
        }

        var golden = MathF.PI * (3 - MathF.Sqrt(5));
        _points = new (float, float, float, float)[dots];
        var random = new Random(7); // fixed: the same orb every run
        for (var i = 0; i < dots; i++)
        {
            // A Fibonacci sphere, slightly shaken: a perfect lattice shows moiré stripes at this size.
            var y = Math.Clamp(1 - (2 * (i + 0.5f + ((random.NextSingle() - 0.5f) * 0.8f)) / dots), -1, 1);
            var ring = MathF.Sqrt(1 - (y * y));
            var angle = (golden * i) + ((random.NextSingle() - 0.5f) * 0.35f);
            _points[i] = (MathF.Cos(angle) * ring, y, MathF.Sin(angle) * ring, i * 0.37f);
        }

        _links = NearestPairs(_points);
        _dot = size / 88f * 1.1f;
        _sx = new float[dots];
        _sy = new float[dots];
        _depth = new float[dots];
        _rim = new float[dots];
    }

    /// <summary>Width and height in pixels.</summary>
    public int Size { get; }

    /// <summary>Overwrites <paramref name="pixels"/> (<see cref="Size"/>², row by row) with <paramref name="frame"/>.</summary>
    public void Render(Span<uint> pixels, in OrbFrame frame)
    {
        if (pixels.Length < Size * Size)
        {
            throw new ArgumentException("The buffer is smaller than the orb.", nameof(pixels));
        }

        var presence = Math.Clamp(frame.Presence, 0, 1);
        pixels[..(Size * Size)].Clear();
        if (presence <= 0)
        {
            return;
        }

        var grow = 0.6f + (0.4f * presence);
        DrawHalo(pixels, frame.Tint, presence, grow);
        Project(frame, grow);
        DrawLinks(pixels, frame.Tint, presence);
        DrawDots(pixels, frame, presence);
    }

    /// <summary>Dark core (contrast on white) with a short tinted glow just outside the sphere.</summary>
    private void DrawHalo(Span<uint> pixels, OrbTint tint, float presence, float grow)
    {
        var rim = (R: tint.R * 0.55f, G: tint.G * 0.55f, B: tint.B * 0.55f);
        for (var i = 0; i < _distance.Length; i++)
        {
            var d = _distance[i] / grow;
            if (d >= 0.9f)
            {
                continue;
            }

            var alpha = (d < 0.68f ? 0.74f : 0.74f * Smooth(1 - ((d - 0.68f) / 0.22f))) * presence;
            var mix = Smooth(Math.Clamp((d - 0.44f) / 0.3f, 0, 1));
            var r = (Core.R * (1 - mix)) + (rim.R * mix);
            var g = (Core.G * (1 - mix)) + (rim.G * mix);
            var b = (Core.B * (1 - mix)) + (rim.B * mix);
            pixels[i] = Pack(alpha * 255, r * alpha, g * alpha, b * alpha);
        }
    }

    private void Project(in OrbFrame frame, float grow)
    {
        var centre = Size / 2f;
        var radius = centre * SphereRadius * grow * (1 - (0.1f * Math.Clamp(frame.Flash, 0, 1)));
        var (sin, cos) = MathF.SinCos(frame.Spin);
        var energy = Math.Clamp(frame.Energy, 0, 1);
        radius *= 1 + (0.12f * energy);
        for (var i = 0; i < _points.Length; i++)
        {
            var (px, py, pz, phase) = _points[i];
            var ripple = 1 + (0.035f * MathF.Sin((frame.Time * 2.2f) + phase))
                + (energy * 0.14f * MathF.Sin((frame.Time * 8f) + (phase * 2)));
            var x = (px * cos) + (pz * sin);
            _depth[i] = ((pz * cos) - (px * sin) + 1) / 2; // 0 back … 1 front
            _sx[i] = centre + (radius * ripple * x);
            _sy[i] = centre + (radius * ripple * py);
            _rim[i] = Smooth(Math.Clamp((MathF.Sqrt((x * x) + (py * py)) - 0.55f) / 0.45f, 0, 1));
        }
    }

    /// <summary>Faint lines between neighbours on the front half: the "neurons".</summary>
    private void DrawLinks(Span<uint> pixels, OrbTint tint, float presence)
    {
        foreach (var (a, b) in _links)
        {
            var front = MathF.Min(_depth[a], _depth[b]);
            if (front <= 0.5f)
            {
                continue;
            }

            var alpha = 0.34f * ((front - 0.5f) * 2) * presence;
            var dx = _sx[b] - _sx[a];
            var dy = _sy[b] - _sy[a];
            var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) * 1.5f);
            for (var s = 1; s < steps; s++)
            {
                var t = s / (float)steps;
                Splat(pixels, _sx[a] + (dx * t), _sy[a] + (dy * t), alpha, tint);
            }
        }
    }

    private void DrawDots(Span<uint> pixels, in OrbFrame frame, float presence)
    {
        var flash = Math.Clamp(frame.Flash, 0, 1);
        for (var i = 0; i < _points.Length; i++)
        {
            var depth = _depth[i];
            var rim = _rim[i] * _rim[i];
            var intensity = MathF.Min(1, (0.1f + (0.42f * depth) + (0.75f * rim)) * presence * (1 + (0.6f * flash)));
            Stamp(pixels, _dot * (0.6f + (0.65f * depth)), _sx[i], _sy[i], intensity, frame.Tint, flash);
        }
    }

    /// <summary>
    /// A soft disc centred at the exact sub-pixel point (no snapping: snapped dots shimmer and stripe), whose centre goes
    /// white (more so on a flash), added with saturation.
    /// </summary>
    private void Stamp(Span<uint> pixels, float radius, float cx, float cy, float intensity, OrbTint tint, float flash)
    {
        var reach = radius + 0.5f;
        var left = Math.Max(0, (int)MathF.Floor(cx - reach));
        var right = Math.Min(Size - 1, (int)MathF.Ceiling(cx + reach));
        var top = Math.Max(0, (int)MathF.Floor(cy - reach));
        var bottom = Math.Min(Size - 1, (int)MathF.Ceiling(cy + reach));
        var inverse = 1 / (radius * radius);
        for (var y = top; y <= bottom; y++)
        {
            var dy = y + 0.5f - cy;
            for (var x = left; x <= right; x++)
            {
                var dx = x + 0.5f - cx;
                var a = (1 - (((dx * dx) + (dy * dy)) * inverse)) * intensity;
                if (a <= 0.004f)
                {
                    continue;
                }

                var white = MathF.Min(1, (a * a) + (0.5f * flash));
                var r = (tint.R * (1 - white)) + (250 * white);
                var g = (tint.G * (1 - white)) + (245 * white);
                var b = (tint.B * (1 - white)) + (255 * white);
                ref var p = ref pixels[(y * Size) + x];
                p = Add(p, a * 255, r * a, g * a, b * a);
            }
        }
    }

    /// <summary>Spreads <paramref name="alpha"/> of the tint over the 4 pixels around (x, y): an antialiased point.</summary>
    private void Splat(Span<uint> pixels, float x, float y, float alpha, OrbTint tint)
    {
        var x0 = (int)MathF.Floor(x - 0.5f);
        var y0 = (int)MathF.Floor(y - 0.5f);
        var fx = x - 0.5f - x0;
        var fy = y - 0.5f - y0;
        AddAt(pixels, x0, y0, alpha * (1 - fx) * (1 - fy), tint);
        AddAt(pixels, x0 + 1, y0, alpha * fx * (1 - fy), tint);
        AddAt(pixels, x0, y0 + 1, alpha * (1 - fx) * fy, tint);
        AddAt(pixels, x0 + 1, y0 + 1, alpha * fx * fy, tint);
    }

    private void AddAt(Span<uint> pixels, int x, int y, float a, OrbTint tint)
    {
        if ((uint)x >= (uint)Size || (uint)y >= (uint)Size || a <= 0)
        {
            return;
        }

        ref var p = ref pixels[(y * Size) + x];
        p = Add(p, a * 255, tint.R * a, tint.G * a, tint.B * a);
    }

    /// <summary>Premultiplied, saturating add: a colour channel never exceeds alpha.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Add(uint p, float a, float r, float g, float b)
    {
        var na = Math.Min(255, (int)(p >> 24) + (int)a);
        var nr = Math.Min(na, (int)((p >> 16) & 0xFF) + (int)r);
        var ng = Math.Min(na, (int)((p >> 8) & 0xFF) + (int)g);
        var nb = Math.Min(na, (int)(p & 0xFF) + (int)b);
        return ((uint)na << 24) | ((uint)nr << 16) | ((uint)ng << 8) | (uint)nb;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Pack(float a, float r, float g, float b)
    {
        var na = Math.Clamp((int)a, 0, 255);
        return ((uint)na << 24) | ((uint)Math.Clamp((int)r, 0, na) << 16) | ((uint)Math.Clamp((int)g, 0, na) << 8)
            | (uint)Math.Clamp((int)b, 0, na);
    }

    /// <summary>Each point's two nearest neighbours on the sphere, each pair once (a plain O(n²) scan, no sorting).</summary>
    private static (int, int)[] NearestPairs((float X, float Y, float Z, float Phase)[] points)
    {
        var pairs = new HashSet<(int, int)>();
        for (var i = 0; i < points.Length; i++)
        {
            var (first, second) = (-1, -1);
            var (firstDistance, secondDistance) = (float.MaxValue, float.MaxValue);
            for (var j = 0; j < points.Length; j++)
            {
                if (j == i)
                {
                    continue;
                }

                var d = Square(points[i].X - points[j].X) + Square(points[i].Y - points[j].Y) + Square(points[i].Z - points[j].Z);
                if (d < firstDistance)
                {
                    (second, secondDistance) = (first, firstDistance);
                    (first, firstDistance) = (j, d);
                }
                else if (d < secondDistance)
                {
                    (second, secondDistance) = (j, d);
                }
            }

            foreach (var j in new[] { first, second })
            {
                if (j >= 0)
                {
                    pairs.Add(i < j ? (i, j) : (j, i));
                }
            }
        }

        return [.. pairs];
    }

    private static float Smooth(float t) => t * t * (3 - (2 * t));

    private static float Square(float v) => v * v;
}
