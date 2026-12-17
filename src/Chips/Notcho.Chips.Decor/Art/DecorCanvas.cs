using Notcho.Platform;

namespace Notcho.Decor;

/// <summary>
/// A shape as a signed distance: how far a point (in points) is outside it, negative inside. Shapes made this way
/// combine with a min or a max, and antialias for nothing: a pixel's coverage is how far inside its middle is.
/// </summary>
delegate double Shape(double x, double y);

/// <summary>The shapes the decorations are painted from, all in points.</summary>
static class Shapes
{
    public static Shape Circle(double cx, double cy, double r) => (x, y) => Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;

    /// <summary>An ellipse, near enough: exact on its axes, a little off between them, which no one sees at this size.</summary>
    public static Shape Ellipse(double cx, double cy, double rx, double ry) => (x, y) =>
    {
        var dx = (x - cx) / rx;
        var dy = (y - cy) / ry;
        return (Math.Sqrt(dx * dx + dy * dy) - 1) * Math.Min(rx, ry);
    };

    /// <summary>A box with rounded corners, by its middle and half its size.</summary>
    public static Shape Box(double cx, double cy, double halfWidth, double halfHeight, double radius = 0) => (x, y) =>
    {
        var qx = Math.Abs(x - cx) - halfWidth + radius;
        var qy = Math.Abs(y - cy) - halfHeight + radius;
        var outside = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0));
        return outside + Math.Min(Math.Max(qx, qy), 0) - radius;
    };

    /// <summary>A line from one point to another, <paramref name="r"/> either side of it, with round ends.</summary>
    public static Shape Line(double ax, double ay, double bx, double by, double r) => (x, y) =>
    {
        var (px, py, dx, dy) = (x - ax, y - ay, bx - ax, by - ay);
        var length = dx * dx + dy * dy;
        var t = length == 0 ? 0 : Math.Clamp((px * dx + py * dy) / length, 0, 1);
        var (ex, ey) = (px - dx * t, py - dy * t);
        return Math.Sqrt(ex * ex + ey * ey) - r;
    };

    /// <summary>A triangle by its corners.</summary>
    public static Shape Triangle(double ax, double ay, double bx, double by, double cx, double cy) => (x, y) =>
    {
        double Edge(double x0, double y0, double x1, double y1, out double side)
        {
            var (ex, ey, wx, wy) = (x1 - x0, y1 - y0, x - x0, y - y0);
            var t = Math.Clamp((wx * ex + wy * ey) / (ex * ex + ey * ey), 0, 1);
            var (qx, qy) = (wx - ex * t, wy - ey * t);
            side = ex * wy - ey * wx;
            return qx * qx + qy * qy;
        }
        var d = Math.Min(Edge(ax, ay, bx, by, out var s0), Math.Min(Edge(bx, by, cx, cy, out var s1), Edge(cx, cy, ax, ay, out var s2)));
        var inside = (s0 >= 0 && s1 >= 0 && s2 >= 0) || (s0 <= 0 && s1 <= 0 && s2 <= 0);
        return inside ? -Math.Sqrt(d) : Math.Sqrt(d);
    };

    /// <summary>A heart, its middle at <paramref name="cx"/>, <paramref name="cy"/> and <paramref name="size"/> across.</summary>
    public static Shape Heart(double cx, double cy, double size)
    {
        var r = size * 0.27;
        return Union(
            Circle(cx - r * 0.95, cy - size * 0.12, r),
            Circle(cx + r * 0.95, cy - size * 0.12, r),
            Triangle(cx - size * 0.5, cy - size * 0.04, cx + size * 0.5, cy - size * 0.04, cx, cy + size * 0.46));
    }

    /// <summary>
    /// A line along a curve <c>y = f(x)</c>, <paramref name="r"/> either side of it: near enough a distance for a curve
    /// that doesn't bend sharply (a wire's sag), by its slope.
    /// </summary>
    public static Shape Curve(Func<double, double> f, Func<double, double> slope, double r) => (x, y) =>
    {
        var s = slope(x);
        return Math.Abs(y - f(x)) / Math.Sqrt(1 + s * s) - r;
    };

    /// <summary>
    /// A line along a quadratic curve from one point to another, bent towards a control point, <paramref name="r"/>
    /// either side of it with round ends: as near as a few straight pieces get it, which no one sees at this size.
    /// </summary>
    public static Shape Quadratic(double ax, double ay, double cx, double cy, double bx, double by, double r, int pieces = 8)
    {
        (double X, double Y) At(double t) => ((1 - t) * (1 - t) * ax + 2 * (1 - t) * t * cx + t * t * bx, (1 - t) * (1 - t) * ay + 2 * (1 - t) * t * cy + t * t * by);
        var lines = Enumerable.Range(0, pieces).Select(i =>
        {
            var (from, to) = (At(i / (double)pieces), At((i + 1) / (double)pieces));
            return Line(from.X, from.Y, to.X, to.Y, r);
        }).ToArray();
        return Union(lines);
    }

    /// <summary>A ring round a point: the band <paramref name="width"/> wide along a circle of radius <paramref name="r"/>.</summary>
    public static Shape Ring(double cx, double cy, double r, double width) => (x, y) => Math.Abs(Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r) - width / 2;

    /// <summary>Everything below a curve <c>y = f(x)</c> (towards the edge it hangs from: smaller y).</summary>
    public static Shape Above(Func<double, double> f) => (x, y) => y - f(x);

    public static Shape Union(params Shape[] shapes) => (x, y) =>
    {
        var d = double.MaxValue;
        foreach (var shape in shapes)
            d = Math.Min(d, shape(x, y));
        return d;
    };

    /// <summary>Two shapes run together, as melting cheese does where a drip leaves the band (a smooth minimum).</summary>
    public static Shape Melt(Shape a, Shape b, double k) => (x, y) =>
    {
        var (da, db) = (a(x, y), b(x, y));
        var h = Math.Clamp(0.5 + 0.5 * (db - da) / k, 0, 1);
        return db + (da - db) * h - k * h * (1 - h);
    };

    public static Shape Minus(Shape a, Shape b) => (x, y) => Math.Max(a(x, y), -b(x, y));

    public static Shape Within(Shape a, Shape b) => (x, y) => Math.Max(a(x, y), b(x, y));

    /// <summary>A shape turned <paramref name="degrees"/> clockwise round a point.</summary>
    public static Shape Turned(Shape shape, double cx, double cy, double degrees)
    {
        var a = -degrees * Math.PI / 180;
        var (cos, sin) = (Math.Cos(a), Math.Sin(a));
        return (x, y) =>
        {
            var (dx, dy) = (x - cx, y - cy);
            return shape(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        };
    }
}

/// <summary>
/// Where a decoration is painted, once, in plain C#: shapes filled in colours, soft glows, and the result handed over
/// as a <see cref="DecorImage"/> at the display's scale. Painted in 8-bit, it's painted small with hard edges and blown
/// up a block per pixel, so every theme has an 8-bit look for nothing more.
/// </summary>
sealed class DecorCanvas
{
    /// <summary>In 8-bit, the art's pixels to a point: a pixel of art is two points across.</summary>
    public const double ArtScale = 0.5;

    readonly double width;
    readonly double height;
    readonly double scale;
    readonly bool hard;
    readonly int columns;
    readonly int rows;
    // Premultiplied red, green, blue and alpha, 0 to 1, four to a pixel.
    readonly float[] paint;

    DecorCanvas(double width, double height, double scale, bool hard)
    {
        this.width = width;
        this.height = height;
        this.scale = scale;
        this.hard = hard;
        this.columns = Math.Max(1, (int)Math.Ceiling(width * scale));
        this.rows = Math.Max(1, (int)Math.Ceiling(height * scale));
        this.paint = new float[this.columns * this.rows * 4];
    }

    /// <summary>
    /// A sprite <paramref name="width"/> by <paramref name="height"/> points, painted by <paramref name="draw"/> when a head
    /// first asks for it at a scale.
    /// </summary>
    public static DecorSprite Sprite(string id, double width, double height, bool eightBit, Action<DecorCanvas> draw)
        => new(id, width, height, scale =>
        {
            var canvas = new DecorCanvas(width, height, eightBit ? ArtScale : scale, eightBit);
            draw(canvas);
            return eightBit ? canvas.Blown(scale) : canvas.Image();
        });

    /// <summary>Fills a shape in a colour (0xAARRGGBB, not premultiplied), over what's there.</summary>
    public void Fill(Shape shape, uint colour, double opacity = 1)
    {
        for (var row = 0; row < this.rows; row++)
        {
            var y = (row + 0.5) / this.scale;
            for (var column = 0; column < this.columns; column++)
            {
                var d = shape((column + 0.5) / this.scale, y);
                var cover = this.hard ? (d <= 0 ? 1 : 0) : Math.Clamp(0.5 - d * this.scale, 0, 1);
                if (cover > 0)
                    this.Blend(row * this.columns + column, colour, cover * opacity);
            }
        }
    }

    /// <summary>
    /// A soft glow round a point, strongest in the middle and gone at <paramref name="radius"/>: a bulb's light. In 8-bit,
    /// stepped into rings.
    /// </summary>
    public void Glow(double cx, double cy, double radius, uint colour, double strength)
    {
        for (var row = 0; row < this.rows; row++)
        {
            var y = (row + 0.5) / this.scale;
            for (var column = 0; column < this.columns; column++)
            {
                var x = (column + 0.5) / this.scale;
                var t = 1 - Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius;
                if (t > 0)
                {
                    var amount = t * t * strength;
                    if (this.hard)
                        amount = Math.Floor(amount * 4) / 4;
                    this.Blend(row * this.columns + column, colour, amount);
                }
            }
        }
    }

    /// <summary>The paint as it is, at the scale it was painted at.</summary>
    DecorImage Image()
    {
        var pixels = new uint[this.columns * this.rows];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = this.Packed(i);
        return new DecorImage(this.columns, this.rows, pixels);
    }

    /// <summary>The 8-bit paint blown up to <paramref name="scale"/>, each pixel of art a block of pixels.</summary>
    DecorImage Blown(double scale)
    {
        var w = Math.Max(1, (int)Math.Ceiling(this.width * scale));
        var h = Math.Max(1, (int)Math.Ceiling(this.height * scale));
        var pixels = new uint[w * h];
        var step = this.scale / scale;
        for (var y = 0; y < h; y++)
        {
            var row = Math.Min(this.rows - 1, (int)((y + 0.5) * step));
            for (var x = 0; x < w; x++)
                pixels[y * w + x] = this.Packed(row * this.columns + Math.Min(this.columns - 1, (int)((x + 0.5) * step)));
        }
        return new DecorImage(w, h, pixels);
    }

    uint Packed(int i)
    {
        var p = i * 4;
        static uint Byte(float v) => (uint)Math.Clamp((int)Math.Round(v * 255), 0, 255);
        return (Byte(this.paint[p + 3]) << 24) | (Byte(this.paint[p]) << 16) | (Byte(this.paint[p + 1]) << 8) | Byte(this.paint[p + 2]);
    }

    /// <summary>Source over, premultiplied.</summary>
    void Blend(int pixel, uint colour, double amount)
    {
        var alpha = (float)(((colour >> 24) & 0xFF) / 255.0 * Math.Clamp(amount, 0, 1));
        if (alpha <= 0)
            return;
        var p = pixel * 4;
        var keep = 1 - alpha;
        this.paint[p] = ((colour >> 16) & 0xFF) / 255f * alpha + this.paint[p] * keep;
        this.paint[p + 1] = ((colour >> 8) & 0xFF) / 255f * alpha + this.paint[p + 1] * keep;
        this.paint[p + 2] = (colour & 0xFF) / 255f * alpha + this.paint[p + 2] * keep;
        this.paint[p + 3] = alpha + this.paint[p + 3] * keep;
    }
}

/// <summary>Colours, 0xAARRGGBB.</summary>
static class Hue
{
    /// <summary>A colour darkened towards black, by <paramref name="amount"/> from 0 (as it is) to 1 (black).</summary>
    public static uint Darker(uint colour, double amount) => Mix(colour, 0xFF000000 | 0, amount);

    /// <summary>A colour lightened towards white.</summary>
    public static uint Lighter(uint colour, double amount) => Mix(colour, 0xFFFFFFFF, amount);

    /// <summary>A colour with another alpha, 0 to 1.</summary>
    public static uint Alpha(uint colour, double alpha) => ((uint)Math.Clamp((int)Math.Round(alpha * 255), 0, 255) << 24) | (colour & 0xFFFFFF);

    static uint Mix(uint a, uint b, double t)
    {
        uint Channel(int shift)
        {
            var ca = (a >> shift) & 0xFF;
            var cb = (b >> shift) & 0xFF;
            return (uint)Math.Clamp((int)Math.Round(ca + (cb - (double)ca) * t), 0, 255);
        }
        return (a & 0xFF000000) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}
