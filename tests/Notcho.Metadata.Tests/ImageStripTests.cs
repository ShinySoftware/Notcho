using System.Buffers.Binary;
using System.Text;
using Notcho.Services;
using Shiny.ImageConvert;
using SkiaSharp;

namespace Notcho.Metadata.Tests;

/// <summary>Stripping and editing a picture's metadata in place, as the converter's "(same)" target does.</summary>
public class ImageStripTests
{
    readonly ImageConverter images = new();

    [Fact]
    public async Task Stripping_a_jpeg_keeps_its_orientation_and_drops_everything_else()
    {
        var source = await this.WithExifAsync(Encode(SKEncodedImageFormat.Jpeg));
        source = InsertJpegSegment(source, 0xE1, "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta/>"u8.ToArray());
        source = InsertJpegSegment(source, 0xFE, "a comment"u8.ToArray());

        var stripped = await this.StripAsync(source);
        var metadata = await this.images.GetMetadataAsync(new MemoryStream(stripped));

        Assert.Equal(6, metadata.Orientation);
        Assert.False(metadata.HasLocation);
        Assert.Null(metadata.Artist);
        Assert.Null(metadata.Make);
        Assert.False(Contains(stripped, "ns.adobe.com"u8));
        Assert.False(Contains(stripped, "a comment"u8));
        // the pixels are the same bytes: the scan data is copied across untouched
        Assert.True(Contains(stripped, ScanData(source)));
    }

    [Fact]
    public async Task Stripping_an_upright_jpeg_leaves_no_exif_at_all()
    {
        var source = await this.WithExifAsync(Encode(SKEncodedImageFormat.Jpeg), orientation: 1);

        var stripped = await this.StripAsync(source);

        Assert.False(Contains(stripped, "Exif\0\0"u8));
    }

    [Fact]
    public async Task Stripping_a_png_drops_its_text_chunks()
    {
        var source = await this.WithExifAsync(Encode(SKEncodedImageFormat.Png));
        source = InsertPngChunk(source, "tEXt", "Comment\0secret"u8.ToArray());

        var stripped = await this.StripAsync(source);
        var metadata = await this.images.GetMetadataAsync(new MemoryStream(stripped));

        Assert.False(Contains(stripped, "tEXt"u8));
        Assert.Equal(6, metadata.Orientation);
        Assert.False(metadata.HasLocation);
    }

    [Fact]
    public async Task An_edit_writes_the_changes_and_leaves_the_rest()
    {
        var source = await this.WithExifAsync(Encode(SKEncodedImageFormat.Jpeg));
        var before = ConverterMetadata.From(await this.images.GetMetadataAsync(new MemoryStream(source)));
        var after = ConverterMetadata.With(before, MetadataField.Author, "") with { Copyright = "CC0", HasLocation = false };

        using var output = new MemoryStream();
        await this.images.WriteMetadataAsync(new MemoryStream(source), output, ConverterMetadata.ToImage(before, after));
        var metadata = await this.images.GetMetadataAsync(new MemoryStream(output.ToArray()));

        Assert.Null(metadata.Artist);
        Assert.Equal("CC0", metadata.Copyright);
        Assert.Equal("Canon", metadata.Make);
        Assert.Equal(6, metadata.Orientation);
        Assert.False(metadata.HasLocation);
    }

    async Task<byte[]> WithExifAsync(byte[] image, int orientation = 6)
    {
        using var output = new MemoryStream();
        await this.images.WriteMetadataAsync(new MemoryStream(image), output, new ImageMetadata
        {
            Artist = "Allan",
            Make = "Canon",
            Orientation = orientation,
            Latitude = 43.65,
            Longitude = -79.38
        });
        return output.ToArray();
    }

    async Task<byte[]> StripAsync(byte[] image)
    {
        using var output = new MemoryStream();
        await this.images.StripMetadataAsync(new MemoryStream(image), output);
        return output.ToArray();
    }

    static byte[] Encode(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(8, 4);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>A segment straight after SOI.</summary>
    static byte[] InsertJpegSegment(byte[] jpeg, byte marker, byte[] payload)
    {
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }

    /// <summary>A chunk straight after IHDR (8 byte signature, 25 byte IHDR). The CRC isn't checked by any reader here.</summary>
    static byte[] InsertPngChunk(byte[] png, string type, byte[] payload)
    {
        var chunk = new byte[12 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)payload.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
        payload.CopyTo(chunk, 8);
        return [.. png[..33], .. chunk, .. png[33..]];
    }

    /// <summary>Everything from the start of scan on.</summary>
    static byte[] ScanData(byte[] jpeg)
    {
        var sos = jpeg.AsSpan().IndexOf([(byte)0xFF, (byte)0xDA]);
        return jpeg[sos..];
    }

    static bool Contains(byte[] data, ReadOnlySpan<byte> value) => data.AsSpan().IndexOf(value) >= 0;
}
