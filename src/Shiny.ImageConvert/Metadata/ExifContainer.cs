using System.Buffers.Binary;

namespace Shiny.ImageConvert.Metadata;

/// <summary>
/// Finds and replaces the raw EXIF (TIFF) block inside JPEG, PNG and WebP files without touching the pixel data.
/// </summary>
static class ExifContainer
{
    static ReadOnlySpan<byte> ExifHeader => "Exif\0\0"u8;


    public static bool CanEmbed(ImageFormat format)
        => format is ImageFormat.Jpeg or ImageFormat.Png or ImageFormat.Webp;


    public static byte[]? Extract(byte[] data, ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => ExtractJpeg(data),
        ImageFormat.Png => ExtractPng(data),
        ImageFormat.Webp => ExtractWebp(data),
        _ => null
    };


    /// <summary>
    /// Replaces (or with a null <paramref name="tiff"/>, removes) the EXIF block.
    /// </summary>
    public static byte[] Embed(byte[] data, ImageFormat format, byte[]? tiff, int width, int height, bool hasAlpha) => format switch
    {
        ImageFormat.Jpeg => EmbedJpeg(data, tiff),
        ImageFormat.Png => EmbedPng(data, tiff),
        ImageFormat.Webp => EmbedWebp(data, tiff, width, height, hasAlpha),
        _ => throw new NotSupportedException($"Writing metadata to {format} is not supported")
    };


    /// <summary>
    /// Removes the metadata a strip takes along with the EXIF block: XMP, IPTC and comments in a JPEG, text and time
    /// chunks in a PNG, XMP in a WebP. The colour profile and everything the pixels need stay.
    /// </summary>
    public static byte[] RemoveOther(byte[] data, ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => RemoveOtherJpeg(data),
        ImageFormat.Png => RemoveOtherPng(data),
        ImageFormat.Webp => RemoveOtherWebp(data),
        _ => data
    };


    // ---- JPEG: APP1 "Exif\0\0" segment ------------------------------------------------------------

    static byte[]? ExtractJpeg(byte[] data)
    {
        foreach (var (marker, start, length) in JpegSegments(data))
        {
            if (marker == 0xE1 && length > 6 && data.AsSpan(start, 6).SequenceEqual(ExifHeader))
                return data.AsSpan(start + 6, length - 6).ToArray();
        }
        return null;
    }


    static byte[] EmbedJpeg(byte[] data, byte[]? tiff)
    {
        using var output = new MemoryStream(data.Length + (tiff?.Length ?? 0) + 16);
        output.Write(data, 0, 2); // SOI

        var pos = 2;
        var inserted = tiff == null;
        foreach (var (marker, start, length) in JpegSegments(data))
        {
            var segmentStart = start - 4;
            var segmentEnd = start + length;

            // keep JFIF (APP0) first, then our EXIF
            if (!inserted && marker != 0xE0)
            {
                WriteJpegExif(output, tiff!);
                inserted = true;
            }

            var isExif = marker == 0xE1 && length > 6 && data.AsSpan(start, 6).SequenceEqual(ExifHeader);
            if (!isExif)
                output.Write(data, segmentStart, segmentEnd - segmentStart);

            pos = segmentEnd;
        }
        if (!inserted)
            WriteJpegExif(output, tiff!);

        // scan data and everything after the last header segment
        output.Write(data, pos, data.Length - pos);
        return output.ToArray();
    }


    // APP1 XMP (and extended XMP), APP13 Photoshop / IPTC and COM comments
    static byte[] RemoveOtherJpeg(byte[] data)
    {
        using var output = new MemoryStream(data.Length);
        output.Write(data, 0, 2); // SOI

        var pos = 2;
        foreach (var (marker, start, length) in JpegSegments(data))
        {
            var isXmp = marker == 0xE1 && data.AsSpan(start, length).StartsWith("http://ns.adobe.com/"u8);
            if (!isXmp && marker is not (0xED or 0xFE))
                output.Write(data, start - 4, length + 4);

            pos = start + length;
        }
        output.Write(data, pos, data.Length - pos);
        return output.ToArray();
    }


    static void WriteJpegExif(Stream output, byte[] tiff)
    {
        var length = 2 + ExifHeader.Length + tiff.Length;
        if (length > 0xFFFF)
            throw new InvalidOperationException("EXIF block is too large for a JPEG APP1 segment");

        output.WriteByte(0xFF);
        output.WriteByte(0xE1);
        output.WriteByte((byte)(length >> 8));
        output.WriteByte((byte)length);
        output.Write(ExifHeader);
        output.Write(tiff);
    }


    /// <summary>
    /// Header segments up to (not including) start-of-scan. Yields marker, payload start, payload length.
    /// </summary>
    static IEnumerable<(byte Marker, int Start, int Length)> JpegSegments(byte[] data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
            throw new InvalidDataException("Not a JPEG file");

        var pos = 2;
        while (pos + 4 <= data.Length)
        {
            if (data[pos] != 0xFF)
                yield break;

            var marker = data[pos + 1];
            if (marker == 0xFF)
            {
                pos++; // fill byte
                continue;
            }
            if (marker is 0xDA or 0xD9) // SOS / EOI
                yield break;

            var length = (data[pos + 2] << 8) | data[pos + 3];
            if (length < 2 || pos + 2 + length > data.Length)
                yield break;

            yield return (marker, pos + 4, length - 2);
            pos += 2 + length;
        }
    }


    // ---- PNG: eXIf chunk ---------------------------------------------------------------------------

    static byte[]? ExtractPng(byte[] data)
    {
        foreach (var (type, start, length) in PngChunks(data))
        {
            if (type == "eXIf")
                return data.AsSpan(start, length).ToArray();
        }
        return null;
    }


    static byte[] EmbedPng(byte[] data, byte[]? tiff)
    {
        using var output = new MemoryStream(data.Length + (tiff?.Length ?? 0) + 16);
        output.Write(data, 0, 8);

        var inserted = tiff == null;
        foreach (var (type, start, length) in PngChunks(data))
        {
            if (type == "eXIf")
                continue;

            // eXIf must come before the image data
            if (!inserted && type is "IDAT" or "IEND")
            {
                WritePngChunk(output, "eXIf"u8, tiff!);
                inserted = true;
            }
            output.Write(data, start - 8, length + 12);
        }
        return output.ToArray();
    }


    // tEXt / zTXt / iTXt carry comments, authors and XMP; tIME is when it was last changed
    static byte[] RemoveOtherPng(byte[] data)
    {
        using var output = new MemoryStream(data.Length);
        output.Write(data, 0, 8);
        foreach (var (_, start, length) in PngChunks(data).Where(x => x.Type is not ("tEXt" or "zTXt" or "iTXt" or "tIME")))
            output.Write(data, start - 8, length + 12);
        return output.ToArray();
    }


    static void WritePngChunk(Stream output, ReadOnlySpan<byte> type, byte[] payload)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)payload.Length);
        output.Write(buf);
        output.Write(type);
        output.Write(payload);

        var crc = Crc32.Update(Crc32.Update(0xFFFFFFFF, type), payload) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(buf, crc);
        output.Write(buf);
    }


    static IEnumerable<(string Type, int Start, int Length)> PngChunks(byte[] data)
    {
        if (data.Length < 8 || data[0] != 0x89 || data[1] != 'P')
            throw new InvalidDataException("Not a PNG file");

        var pos = 8;
        while (pos + 12 <= data.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos));
            var type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            if (length < 0 || pos + 12 + length > data.Length)
                yield break;

            yield return (type, pos + 8, length);
            pos += 12 + length;
            if (type == "IEND")
                yield break;
        }
    }


    // ---- WebP: VP8X + EXIF chunk -------------------------------------------------------------------

    static byte[]? ExtractWebp(byte[] data)
    {
        foreach (var (fourCC, start, length) in RiffChunks(data))
        {
            if (fourCC == "EXIF")
            {
                var span = data.AsSpan(start, length);
                // some writers include the JPEG style "Exif\0\0" prefix
                if (span.StartsWith(ExifHeader))
                    span = span[ExifHeader.Length..];
                return span.ToArray();
            }
        }
        return null;
    }


    static byte[] EmbedWebp(byte[] data, byte[]? tiff, int width, int height, bool hasAlpha)
    {
        var chunks = RiffChunks(data).ToList();
        using var body = new MemoryStream(data.Length + (tiff?.Length ?? 0) + 32);
        body.Write("WEBP"u8);

        var hasVp8x = chunks.Count > 0 && chunks[0].FourCC == "VP8X";
        if (!hasVp8x && tiff != null)
        {
            // simple (VP8 / VP8L) file - EXIF needs the extended header
            var vp8x = new byte[10];
            vp8x[0] = (byte)(0x08 | (hasAlpha ? 0x10 : 0));
            WriteU24(vp8x, 4, width - 1);
            WriteU24(vp8x, 7, height - 1);
            WriteRiffChunk(body, "VP8X"u8, vp8x);
        }

        foreach (var (fourCC, start, length) in chunks)
        {
            if (fourCC == "EXIF")
                continue;

            if (fourCC == "VP8X")
            {
                var vp8x = data.AsSpan(start, length).ToArray();
                vp8x[0] = tiff == null ? (byte)(vp8x[0] & ~0x08) : (byte)(vp8x[0] | 0x08);
                WriteRiffChunk(body, "VP8X"u8, vp8x);
                continue;
            }
            body.Write(data, start - 8, RiffChunkSpan(data, start, length));
        }

        // EXIF goes after the image data
        if (tiff != null)
            WriteRiffChunk(body, "EXIF"u8, tiff);

        var output = new byte[8 + body.Length];
        "RIFF"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), (uint)body.Length);
        body.ToArray().CopyTo(output, 8);
        return output;
    }


    // the "XMP " chunk, and its flag in VP8X
    static byte[] RemoveOtherWebp(byte[] data)
    {
        using var body = new MemoryStream(data.Length);
        body.Write("WEBP"u8);
        foreach (var (fourCC, start, length) in RiffChunks(data).Where(x => x.FourCC != "XMP "))
        {
            if (fourCC == "VP8X")
            {
                var vp8x = data.AsSpan(start, length).ToArray();
                vp8x[0] = (byte)(vp8x[0] & ~0x04);
                WriteRiffChunk(body, "VP8X"u8, vp8x);
            }
            else
            {
                body.Write(data, start - 8, RiffChunkSpan(data, start, length));
            }
        }

        var output = new byte[8 + body.Length];
        "RIFF"u8.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), (uint)body.Length);
        body.ToArray().CopyTo(output, 8);
        return output;
    }


    static void WriteRiffChunk(Stream output, ReadOnlySpan<byte> fourCC, byte[] payload)
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)payload.Length);
        output.Write(fourCC);
        output.Write(size);
        output.Write(payload);
        if ((payload.Length & 1) == 1)
            output.WriteByte(0);
    }


    // a chunk with its header and pad byte; a last chunk of odd length whose writer left the pad byte off ends at the file's end
    static int RiffChunkSpan(byte[] data, int start, int length)
        => Math.Min(8 + length + (length & 1), data.Length - (start - 8));


    static void WriteU24(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
    }


    static IEnumerable<(string FourCC, int Start, int Length)> RiffChunks(byte[] data)
    {
        if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !data.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            throw new InvalidDataException("Not a WebP file");

        var pos = 12;
        while (pos + 8 <= data.Length)
        {
            var fourCC = System.Text.Encoding.ASCII.GetString(data, pos, 4);
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 4));
            if (length < 0 || pos + 8 + length > data.Length)
                yield break;

            yield return (fourCC, pos + 8, length);
            pos += 8 + length + (length & 1);
        }
    }
}


static class Crc32
{
    static readonly uint[] Table = Build();

    static uint[] Build()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
