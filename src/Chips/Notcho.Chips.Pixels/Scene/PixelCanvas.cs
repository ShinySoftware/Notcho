namespace Notcho.Pixels;

/// <summary>
/// The one palette every sprite is written in: a letter per colour, so a sprite reads as a picture in the code. Colours
/// are 0xAARRGGBB; a dot is clear.
/// </summary>
static class Ink
{
    public const uint Clear = 0;

    static readonly Dictionary<char, uint> Colours = new()
    {
        ['k'] = 0xFF1B1B2A, // outlines, eyes, shoes
        ['w'] = 0xFFF4F1E8, // white
        ['m'] = 0xFFE9DCC3, // cream
        ['s'] = 0xFFF2C29B, // skin
        ['S'] = 0xFFC98B62, // skin, in shadow
        ['h'] = 0xFF5A3A24, // brown hair
        ['a'] = 0xFFE3B24A, // fair hair
        ['r'] = 0xFFD6454B, // red
        ['R'] = 0xFF8E2C3A, // dark red
        ['b'] = 0xFF3F6FC9, // blue
        ['B'] = 0xFF2B3F73, // navy
        ['g'] = 0xFF5BB25B, // green
        ['G'] = 0xFF2F7A43, // dark green
        ['y'] = 0xFFF5D04A, // yellow
        ['o'] = 0xFFEE8A3A, // orange
        ['O'] = 0xFFB0582A, // rust
        ['n'] = 0xFF8A5A36, // wood
        ['N'] = 0xFF5E3B22, // dark wood
        ['l'] = 0xFFC9925A, // light wood
        ['c'] = 0xFF9AA0AD, // grey
        ['C'] = 0xFF5A5F6B, // dark grey
        ['p'] = 0xFFF29AB8, // pink
        ['u'] = 0xFF7B5BB5, // purple
        ['t'] = 0xFF4FB3C4, // water
        ['T'] = 0xFF2A6F8E, // deep water
        ['D'] = 0xFF2C2D36, // charcoal: a uniform's yoke and trousers
        ['e'] = 0xFF2FA39A, // teal
        ['f'] = 0xFFDCC79E, // sand
        ['F'] = 0xFFA88F62, // sand, in shadow
        ['j'] = 0xFF6B4A2E, // leather
        ['i'] = 0xFFE4E4E4, // a white beard
        ['q'] = 0xFF7FB0E0, // blue skin
        ['d'] = 0xFF5A1622, // crimson, in shadow
        ['v'] = 0xFFB26BFF, // violet
        ['x'] = 0xFF6EE7FF, // cyan
        ['z'] = 0xFF0B0D14, // a console's black
    };

    /// <summary>The colour a sprite's letter stands for; a dot is clear.</summary>
    public static uint Of(char letter)
    {
        if (letter == '.')
            return Clear;
        return Colours.TryGetValue(letter, out var colour) ? colour : throw new ArgumentException($"No colour for '{letter}'", nameof(letter));
    }

    /// <summary>Whether a letter is in the palette (or a dot), for checking sprites as they're made.</summary>
    public static bool Knows(char letter) => letter == '.' || Colours.ContainsKey(letter);

    /// <summary>A colour between two, <paramref name="t"/> of the way from the first to the second.</summary>
    public static uint Mix(uint a, uint b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        static uint Channel(uint from, uint to, int shift, double t)
        {
            var x = (from >> shift) & 0xFF;
            var y = (to >> shift) & 0xFF;
            return (uint)Math.Round(x + (y - (double)x) * t) << shift;
        }
        return 0xFF000000 | Channel(a, b, 16, t) | Channel(a, b, 8, t) | Channel(a, b, 0, t);
    }
}

/// <summary>
/// A little picture written as rows of palette letters (see <see cref="Ink"/>), facing right; drawn flipped to face
/// left. Every row has to be the same length, and every letter in the palette: a mistake fails as the sprite is made.
/// </summary>
sealed class Sprite
{
    readonly string[] rows;

    public Sprite(params string[] rows)
    {
        if (rows.Length == 0 || rows[0].Length == 0)
            throw new ArgumentException("A sprite needs at least one pixel", nameof(rows));
        var width = rows[0].Length;
        var uneven = rows.FirstOrDefault(r => r.Length != width);
        if (uneven != null)
            throw new ArgumentException($"Row \"{uneven}\" isn't {width} wide", nameof(rows));
        var unknown = rows.SelectMany(r => r).FirstOrDefault(c => !Ink.Knows(c));
        if (unknown != default)
            throw new ArgumentException($"No colour for '{unknown}'", nameof(rows));
        this.rows = rows;
        this.Width = width;
        this.Height = rows.Length;
    }

    public int Width { get; }

    public int Height { get; }

    public char this[int x, int y] => this.rows[y][x];

    /// <summary>The same picture with one colour swapped for another: a shirt of another colour, fair hair.</summary>
    public Sprite Recolour(char from, char to) => new(this.rows.Select(r => r.Replace(from, to)).ToArray());
}

/// <summary>A frame being drawn: the scene's pixels, one colour each, cleared and drawn again every frame.</summary>
sealed class PixelCanvas
{
    public int Width { get; private set; }

    public int Height { get; private set; }

    public uint[] Pixels { get; private set; } = [];

    /// <summary>Makes the frame this size, clear.</summary>
    public void Reset(int width, int height)
    {
        if (width != this.Width || height != this.Height)
        {
            this.Width = width;
            this.Height = height;
            this.Pixels = new uint[width * height];
            return;
        }
        Array.Clear(this.Pixels);
    }

    public uint Get(int x, int y) => x < 0 || y < 0 || x >= this.Width || y >= this.Height ? Ink.Clear : this.Pixels[y * this.Width + x];

    public void Set(int x, int y, uint colour)
    {
        if (x < 0 || y < 0 || x >= this.Width || y >= this.Height || colour == Ink.Clear)
            return;
        this.Pixels[y * this.Width + x] = colour;
    }

    public void Set(int x, int y, char letter) => this.Set(x, y, Ink.Of(letter));

    /// <summary>A rectangle of one colour, cut to the frame.</summary>
    public void Fill(int x, int y, int width, int height, uint colour)
    {
        var left = Math.Max(0, x);
        var top = Math.Max(0, y);
        var right = Math.Min(this.Width, x + width);
        var bottom = Math.Min(this.Height, y + height);
        if (right <= left)
            return;
        for (var row = top; row < bottom; row++)
            Array.Fill(this.Pixels, colour, row * this.Width + left, right - left);
    }

    public void Fill(int x, int y, int width, int height, char letter) => this.Fill(x, y, width, height, Ink.Of(letter));

    /// <summary>A sprite with its top left at (x, y), mirrored when it faces left.</summary>
    public void Draw(Sprite sprite, int x, int y, bool facesLeft = false)
    {
        for (var row = 0; row < sprite.Height; row++)
        {
            for (var column = 0; column < sprite.Width; column++)
            {
                var letter = sprite[facesLeft ? sprite.Width - 1 - column : column, row];
                if (letter != '.')
                    this.Set(x + column, y + row, Ink.Of(letter));
            }
        }
    }

    /// <summary>A line of pixels from one point to another (a fishing line, a lamp post's arm).</summary>
    public void Line(int x0, int y0, int x1, int y1, uint colour)
    {
        var steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        for (var i = 0; i <= steps; i++)
        {
            var t = steps == 0 ? 0 : i / (double)steps;
            this.Set((int)Math.Round(x0 + (x1 - x0) * t), (int)Math.Round(y0 + (y1 - y0) * t), colour);
        }
    }

    /// <summary>Everything drawn so far pulled towards one colour: the night falling over the scene.</summary>
    public void Shade(double amount, uint toward)
    {
        if (amount <= 0)
            return;
        for (var i = 0; i < this.Pixels.Length; i++)
        {
            if (this.Pixels[i] != Ink.Clear)
                this.Pixels[i] = Ink.Mix(this.Pixels[i], toward, amount);
        }
    }

    /// <summary>
    /// A round pool of light (a lamp, the fire, a street light), strongest at its middle, in steps rather than a smooth
    /// fade, as an old console would have drawn it.
    /// </summary>
    public void Glow(int cx, int cy, int radius, uint colour, double strength)
    {
        for (var y = cy - radius; y <= cy + radius; y++)
        {
            for (var x = cx - radius; x <= cx + radius; x++)
            {
                var distance = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / radius;
                var here = this.Get(x, y);
                if (distance < 1 && here != Ink.Clear)
                {
                    var step = Math.Ceiling((1 - distance) * 3) / 3;
                    this.Pixels[y * this.Width + x] = Ink.Mix(here, colour, strength * step);
                }
            }
        }
    }
}
