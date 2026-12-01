using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Shiny.MovieConvert.Mp4;

/// <summary>
/// Rewrites only the 'moov' box of an MP4/MOV with new tags. The media data is streamed across untouched; when moov sits
/// before mdat ("fast start") the chunk offset tables are shifted by the size change.
/// </summary>
static class Mp4MetadataWriter
{
    public static void Write(string inputPath, string outputPath, MovieMetadata update)
    {
        var temp = outputPath + ".shinytmp";
        try
        {
            using (var input = File.OpenRead(inputPath))
            using (var output = File.Create(temp))
            {
                Write(input, output, update);
            }
            File.Move(temp, outputPath, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }


    public static void Write(Stream input, Stream output, MovieMetadata update)
    {
        var top = BoxScanner.Scan(input);
        var moovLocation = top.FirstOrDefault(x => x.Type == "moov");
        if (moovLocation.Type == null)
            throw new InvalidDataException("No 'moov' box - the file is not a complete MP4/MOV");

        var moov = BoxScanner.ReadBox(input, moovLocation);
        var merged = Mp4Parser.ReadMetadata(moov).Merge(update);
        Apply(moov, merged, update);

        var newSize = moov.Size;
        var delta = newSize - moovLocation.Size;
        var mdatAfter = top.Any(x => x.Type == "mdat" && x.Offset > moovLocation.Offset);
        if (mdatAfter && delta != 0)
            ShiftChunkOffsets(moov, delta, moovLocation.Offset);

        // before moov | new moov | after moov
        CopyRange(input, output, 0, moovLocation.Offset);
        moov.WriteTo(output);
        var after = moovLocation.Offset + moovLocation.Size;
        CopyRange(input, output, after, input.Length - after);
    }


    static void Apply(Box moov, MovieMetadata m, MovieMetadata update)
    {
        moov.Children ??= [];
        var udta = moov.Child("udta");
        if (udta == null)
        {
            udta = new Box("udta", []) { Children = [] };
            moov.Children.Add(udta);
        }
        udta.Children ??= [];

        // ---- iTunes style ilst: rebuild our items, keep the rest ----
        var meta = udta.Child("meta");
        if (meta == null)
        {
            meta = new Box("meta", [0, 0, 0, 0])
            {
                Children = [HandlerBox("mdir", "appl"), new Box("ilst", []) { Children = [] }]
            };
            udta.Children.Add(meta);
        }
        meta.Children ??= [];
        var ilst = meta.Child("ilst");
        if (ilst == null)
        {
            ilst = new Box("ilst", []) { Children = [] };
            meta.Children.Add(ilst);
        }
        ilst.Children ??= [];

        var location = m.HasLocation ? Mp4Parser.FormatIso6709(m.Latitude!.Value, m.Longitude!.Value, m.Altitude) : null;
        var date = m.CreationDate?.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture);

        var itunes = new (string Key, string? Value)[]
        {
            (Mp4Parser.Title, m.Title),
            (Mp4Parser.Artist, m.Artist),
            (Mp4Parser.Album, m.Album),
            (Mp4Parser.Comment, m.Comment),
            (Mp4Parser.Description, m.Description),
            (Mp4Parser.Copyright, m.Copyright),
            (Mp4Parser.Genre, m.Genre),
            (Mp4Parser.Date, date),
            (Mp4Parser.Encoder, m.Encoder),
            (Mp4Parser.Make, m.Make),
            (Mp4Parser.Model, m.Model)
        };
        foreach (var (key, value) in itunes)
        {
            ilst.Children.RemoveAll(x => x.Type == key);
            if (value != null)
                ilst.Children.Add(new Box(key, []) { Children = [DataBox(value)] });
        }

        // ---- classic QuickTime user data: location (read by Android, ffmpeg, Apple) and stale text copies ----
        foreach (var (key, _) in itunes)
            udta.Children.RemoveAll(x => x.Type == key);
        udta.Children.RemoveAll(x => x.Type == Mp4Parser.Location);
        if (location != null)
            udta.Children.Add(new Box(Mp4Parser.Location, QuickTimeText(location)));

        // ---- Apple mdta keys (moov/meta): AVFoundation and Photos read location/make/model from these, so create them when needed ----
        var appleMeta = moov.Child("meta");
        var needsApple = location != null || m.Make != null || m.Model != null;
        if (appleMeta == null && needsApple)
        {
            // QuickTime metadata container: unlike the ISO udta/meta it has no version/flags
            appleMeta = new Box("meta", [])
            {
                Children = [HandlerBox("mdta", "\0\0\0\0"), new Box("keys", [0, 0, 0, 0, 0, 0, 0, 0]), new Box("ilst", []) { Children = [] }]
            };
            moov.Children.Add(appleMeta);
        }

        if (appleMeta?.Child("keys") is { } keys && appleMeta.Child("ilst") is { } appleList)
        {
            var values = new Dictionary<string, string?>
            {
                [Mp4Parser.AppleTitle] = m.Title,
                [Mp4Parser.AppleArtist] = m.Artist,
                [Mp4Parser.AppleAlbum] = m.Album,
                [Mp4Parser.AppleComment] = m.Comment,
                [Mp4Parser.AppleDescription] = m.Description,
                [Mp4Parser.AppleCopyright] = m.Copyright,
                [Mp4Parser.AppleGenre] = m.Genre,
                [Mp4Parser.AppleMake] = m.Make,
                [Mp4Parser.AppleModel] = m.Model,
                [Mp4Parser.AppleSoftware] = m.Encoder,
                [Mp4Parser.AppleCreationDate] = date,
                [Mp4Parser.AppleLocation] = location
            };
            RewriteMdta(keys, appleList, values);
        }

        // ---- mvhd creation time ----
        if (update.CreationDate != null)
            SetCreationTime(moov.Child("mvhd"), update.CreationDate.Value);
    }


    static void RewriteMdta(Box keys, Box ilst, Dictionary<string, string?> values)
    {
        var names = Mp4Parser.ParseKeys(keys);
        var items = new List<(string Name, Box Item)>();
        foreach (var item in ilst.Children ?? [])
        {
            var index = (int)BinaryPrimitives.ReadUInt32BigEndian(Encoding.Latin1.GetBytes(item.Type));
            if (index >= 1 && index <= names.Count && !values.ContainsKey(names[index - 1]))
                items.Add((names[index - 1], item));
        }
        foreach (var (name, value) in values)
        {
            if (value != null)
                items.Add((name, new Box("data", []) { Children = [DataBox(value)] }));
        }

        // keys: [version/flags][count] then [size]['mdta'][name]
        using var ms = new MemoryStream();
        Span<byte> buf = stackalloc byte[4];
        ms.Write([0, 0, 0, 0]);
        BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)items.Count);
        ms.Write(buf);
        foreach (var (name, _) in items)
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)(8 + bytes.Length));
            ms.Write(buf);
            ms.Write("mdta"u8);
            ms.Write(bytes);
        }
        keys.Payload = ms.ToArray();

        ilst.Children = items.Select((x, i) =>
        {
            var type = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(type, (uint)(i + 1));
            return new Box(Encoding.Latin1.GetString(type), []) { Children = x.Item.Children };
        }).ToList();
    }


    static void SetCreationTime(Box? mvhd, DateTimeOffset date)
    {
        if (mvhd == null || mvhd.Payload.Length < 20)
            return;

        var seconds = (ulong)Math.Max(0, (date.UtcDateTime - Mp4Parser.Epoch1904).TotalSeconds);
        var p = mvhd.Payload;
        if (p[0] == 1)
        {
            BinaryPrimitives.WriteUInt64BigEndian(p.AsSpan(4), seconds);
            BinaryPrimitives.WriteUInt64BigEndian(p.AsSpan(12), seconds);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(4), (uint)Math.Min(seconds, uint.MaxValue));
            BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(8), (uint)Math.Min(seconds, uint.MaxValue));
        }
    }


    static void ShiftChunkOffsets(Box moov, long delta, long moovOffset)
    {
        foreach (var trak in moov.All("trak"))
        {
            var stbl = trak.Path("mdia", "minf", "stbl");
            if (stbl == null)
                continue;

            if (stbl.Child("stco") is { } stco)
            {
                var p = stco.Payload;
                var count = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(4));
                for (var i = 0; i < count && 8 + i * 4 + 4 <= p.Length; i++)
                {
                    var offset = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(8 + i * 4));
                    if (offset < moovOffset)
                        continue;

                    var shifted = offset + delta;
                    if (shifted > uint.MaxValue)
                        throw new InvalidDataException("Chunk offsets would overflow 32 bits - the file is too large to retag in place");
                    BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(8 + i * 4), (uint)shifted);
                }
            }

            if (stbl.Child("co64") is { } co64)
            {
                var p = co64.Payload;
                var count = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(4));
                for (var i = 0; i < count && 8 + i * 8 + 8 <= p.Length; i++)
                {
                    var offset = BinaryPrimitives.ReadUInt64BigEndian(p.AsSpan(8 + i * 8));
                    if ((long)offset >= moovOffset)
                        BinaryPrimitives.WriteUInt64BigEndian(p.AsSpan(8 + i * 8), (ulong)((long)offset + delta));
                }
            }
        }
    }


    static Box HandlerBox(string handler, string manufacturer)
    {
        var p = new byte[25];
        Encoding.Latin1.GetBytes(handler, p.AsSpan(8, 4));
        Encoding.Latin1.GetBytes(manufacturer, p.AsSpan(12, 4));
        return new Box("hdlr", p);
    }


    static Box DataBox(string value)
    {
        var text = Encoding.UTF8.GetBytes(value);
        var p = new byte[8 + text.Length];
        p[3] = 1; // UTF-8
        text.CopyTo(p, 8);
        return new Box("data", p);
    }


    static byte[] QuickTimeText(string value)
    {
        var text = Encoding.UTF8.GetBytes(value);
        var p = new byte[4 + text.Length];
        BinaryPrimitives.WriteUInt16BigEndian(p, (ushort)text.Length);
        BinaryPrimitives.WriteUInt16BigEndian(p.AsSpan(2), 0x15C7); // packed "und"
        text.CopyTo(p, 4);
        return p;
    }


    static void CopyRange(Stream input, Stream output, long offset, long count)
    {
        input.Position = offset;
        var buffer = new byte[81920];
        while (count > 0)
        {
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
            if (read == 0)
                throw new EndOfStreamException();
            output.Write(buffer, 0, read);
            count -= read;
        }
    }
}
