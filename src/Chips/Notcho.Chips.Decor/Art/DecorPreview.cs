using System.IO.Compression;
using Notcho.Platform;

namespace Notcho.Decor;

/// <summary>
/// A still of a scene on a small pretend screen, for the tab: its strips and a moment of what falls, composed into one
/// picture from the pieces' own pictures and made a PNG. Made once for each look and kept, so the tab shows a picture
/// rather than drawing anything as it's opened.
/// </summary>
public static class DecorPreview
{
    /// <summary>The pretend screen's size in points: a laptop's shape, wide enough for a string to look like one.</summary>
    public const double ScreenWidth = 900;
    public const double ScreenHeight = 380;
    /// <summary>The pretend screen's colour: a dark desktop, so lights show as they would.</summary>
    const uint Desktop = 0xFF1E2129;

    static readonly Lock Gate = new();
    static (string Key, byte[] Png)? last;

    /// <summary>The scene's still as a PNG, <paramref name="pixelsAcross"/> wide; the last one made is kept.</summary>
    public static byte[] Png(DecorScene scene, int pixelsAcross)
    {
        var key = $"{scene.Key}|{pixelsAcross}";
        lock (Gate)
        {
            if (last is { } made && made.Key == key)
                return made.Png;
        }
        var png = Encode(Render(scene, pixelsAcross / ScreenWidth));
        lock (Gate)
            last = (key, png);
        return png;
    }

    /// <summary>The scene on the pretend screen at <paramref name="scale"/> pixels a point: bulbs part way through a twinkle, flakes part way down.</summary>
    public static DecorImage Render(DecorScene scene, double scale)
    {
        var width = (int)Math.Ceiling(ScreenWidth * scale);
        var height = (int)Math.Ceiling(ScreenHeight * scale);
        var pixels = new uint[width * height];
        Array.Fill(pixels, Desktop);
        var canvas = new DecorImage(width, height, pixels);
        if (scene.Fall is { } fall)
        {
            for (var i = 0; i < fall.CountFor(ScreenWidth, ScreenHeight); i++)
            {
                var at = fall.At(i, 7.3, ScreenWidth, ScreenHeight);
                Over(canvas, fall.Flakes[at.Sprite].Image(scale, DecorEdge.Top), at.X * scale, at.Y * scale, at.Opacity);
            }
        }
        foreach (var strip in DecorLayout.Strips(scene, ScreenWidth, ScreenHeight))
        {
            foreach (var piece in strip.Pieces)
                Over(canvas, piece.Image(scale), (strip.Frame.X + piece.X) * scale, (strip.Frame.Y + piece.Y) * scale, piece.Blink.OpacityAt(1.3));
        }
        return canvas;
    }

    /// <summary>A picture laid over the canvas at a place, premultiplied, faded by <paramref name="opacity"/>.</summary>
    static void Over(DecorImage canvas, DecorImage image, double left, double top, double opacity)
    {
        if (opacity <= 0)
            return;
        var x0 = (int)Math.Round(left);
        var y0 = (int)Math.Round(top);
        var fade = (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        for (var y = Math.Max(0, -y0); y < image.Height && y0 + y < canvas.Height; y++)
        {
            for (var x = Math.Max(0, -x0); x < image.Width && x0 + x < canvas.Width; x++)
            {
                var src = image.Pixels[y * image.Width + x];
                if (src >> 24 != 0)
                {
                    var at = (y0 + y) * canvas.Width + x0 + x;
                    canvas.Pixels[at] = Blend(Scale(src, fade), canvas.Pixels[at]);
                }
            }
        }
    }

    static uint Scale(uint argb, uint by) => by >= 255 ? argb
        : (Channel(argb, 24) * by / 255 << 24) | (Channel(argb, 16) * by / 255 << 16) | (Channel(argb, 8) * by / 255 << 8) | (Channel(argb, 0) * by / 255);

    static uint Blend(uint src, uint dst)
    {
        var keep = 255 - Channel(src, 24);
        uint Mix(int shift) => Math.Min(255, Channel(src, shift) + Channel(dst, shift) * keep / 255) << shift;
        return Mix(24) | Mix(16) | Mix(8) | Mix(0);
    }

    static uint Channel(uint argb, int shift) => (argb >> shift) & 0xFF;

    /// <summary>The picture as a PNG (RGBA, no premultiplying): only what an image control needs, with nothing to install.</summary>
    public static byte[] Encode(DecorImage image)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + image.Width * 4];
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    var p = image.Pixels[y * image.Width + x];
                    var a = Channel(p, 24);
                    var i = 1 + x * 4;
                    row[i] = Unpremultiply(Channel(p, 16), a);
                    row[i + 1] = Unpremultiply(Channel(p, 8), a);
                    row[i + 2] = Unpremultiply(Channel(p, 0), a);
                    row[i + 3] = (byte)a;
                }
                z.Write(row);
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BigEndian(header, 0, (uint)image.Width);
        BigEndian(header, 4, (uint)image.Height);
        header[8] = 8;
        header[9] = 6;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    static byte Unpremultiply(uint channel, uint alpha) => alpha == 0 ? (byte)0 : (byte)Math.Min(255, channel * 255 / alpha);

    static void Chunk(Stream stream, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, (uint)data.Length);
        stream.Write(length);
        var body = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, body);
        data.CopyTo(body, 4);
        stream.Write(body);
        var crc = new byte[4];
        BigEndian(crc, 0, Crc(body));
        stream.Write(crc);
    }

    static void BigEndian(byte[] into, int at, uint value)
    {
        into[at] = (byte)(value >> 24);
        into[at + 1] = (byte)(value >> 16);
        into[at + 2] = (byte)(value >> 8);
        into[at + 3] = (byte)value;
    }

    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc(byte[] bytes)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in bytes)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
