using Notcho.Services;
using Shiny.DocumentConvert;
using Shiny.ImageConvert;
using SkiaSharp;
using ImageFormat = Shiny.ImageConvert.ImageFormat;

namespace Notcho.Metadata.Tests;

/// <summary>Telling what a dropped file is, and thumbnailing a copied picture, without reading more than they need.</summary>
public class ImageReadingTests
{
    [Fact]
    public async Task A_file_that_isnt_an_image_is_turned_away_after_its_header()
    {
        var movie = new byte[1024 * 1024];
        "\0\0\0\u0018ftypmp42"u8.CopyTo(movie);
        using var stream = new CountingStream(movie);

        await Assert.ThrowsAsync<NotSupportedException>(() => new ImageConverter().GetInfoAsync(stream));
        Assert.True(stream.BytesRead <= 4096);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png, ImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg, ImageFormat.Jpeg)]
    public async Task An_images_size_is_read_from_the_stream(SKEncodedImageFormat encoded, ImageFormat format)
    {
        using var stream = new CountingStream(Encode(encoded, 300, 200));
        var info = await new ImageConverter().GetInfoAsync(stream);

        Assert.Equal(format, info.Format);
        Assert.Equal(300, info.Width);
        Assert.Equal(200, info.Height);
    }

    [Fact]
    public async Task Text_is_told_from_its_start()
    {
        var csv = System.Text.Encoding.UTF8.GetBytes(String.Concat(Enumerable.Repeat("a,b,c\n", 100_000)));
        using var stream = new CountingStream(csv);

        var type = await new DocumentConverter().DetectFormatAsync(stream);

        Assert.Equal(DocumentType.Csv, type);
        Assert.True(stream.BytesRead <= 4096);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    public void A_big_picture_is_thumbnailed_to_cover_a_card(SKEncodedImageFormat encoded)
    {
        var thumbnail = ClipboardThumbnail.Create(Encode(encoded, 4000, 3000));

        Assert.NotNull(thumbnail);
        Assert.Equal(4000, thumbnail.Value.Width);
        Assert.Equal(3000, thumbnail.Value.Height);
        using var small = SKBitmap.Decode(thumbnail.Value.Png);
        Assert.True(small.Width >= ClipboardThumbnail.Width && small.Height >= ClipboardThumbnail.Height);
        Assert.True(small.Width < 1000);
        // The strips are drawn edge to edge: the picture's red reaches the thumbnail's bottom row.
        Assert.True(small.GetPixel(small.Width / 2, small.Height - 1).Red > 200);
    }

    static byte[] Encode(SKEncodedImageFormat format, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
            canvas.Clear(SKColors.Red);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>A seekable stream that counts what's read from it (its async reads come through these too).</summary>
    sealed class CountingStream(byte[] data) : MemoryStream(data, false)
    {
        public long BytesRead { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            this.BytesRead += read;
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = base.Read(buffer);
            this.BytesRead += read;
            return read;
        }
    }
}
