using System.Buffers.Binary;
using System.Text;

namespace Shiny.MovieConvert.Mp4;

/// <summary>
/// An ISO BMFF box held in memory. Container boxes are parsed into <see cref="Children"/>; everything else keeps its raw payload.
/// </summary>
sealed class Box
{
    // boxes whose payload is only child boxes
    static readonly HashSet<string> Containers = ["moov", "trak", "mdia", "minf", "stbl", "udta", "edts", "dinf", "ilst", "mvex", "moof", "traf"];

    // full boxes (4 bytes version/flags) that contain children
    static readonly HashSet<string> FullContainers = ["meta"];

    // real files nest a dozen deep at most; past this, boxes are kept whole rather than parsed (a file nesting
    // thousands deep would otherwise overflow the stack)
    const int MaxDepth = 32;


    public Box(string type, byte[] payload)
    {
        this.Type = type;
        this.Payload = payload;
    }

    public string Type { get; }

    /// <summary>Raw payload (after the header). For containers this is the version/flags prefix only (meta) or empty.</summary>
    public byte[] Payload { get; set; }
    public List<Box>? Children { get; set; }


    public Box? Child(string type) => this.Children?.FirstOrDefault(x => x.Type == type);
    public IEnumerable<Box> All(string type) => this.Children?.Where(x => x.Type == type) ?? [];


    public Box? Path(params string[] path)
    {
        var current = this;
        foreach (var p in path)
        {
            current = current.Child(p);
            if (current == null)
                return null;
        }
        return current;
    }


    public static List<Box> ParseChildren(ReadOnlySpan<byte> data, string? parentType = null, int depth = 0)
    {
        var list = new List<Box>();
        var pos = 0;
        while (pos + 8 <= data.Length)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            var type = Encoding.Latin1.GetString(data.Slice(pos + 4, 4));
            var header = 8;
            if (size == 1)
            {
                if (pos + 16 > data.Length)
                    break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(data[(pos + 8)..]);
                header = 16;
            }
            else if (size == 0)
            {
                size = data.Length - pos;
            }

            if (size < header || pos + size > data.Length)
                break; // truncated / garbage - keep what we have

            var payload = data.Slice(pos + header, (int)size - header);
            list.Add(Parse(type, payload, parentType, depth));
            pos += (int)size;
        }
        return list;
    }


    static Box Parse(string type, ReadOnlySpan<byte> payload, string? parentType, int depth)
    {
        if (depth >= MaxDepth)
            return new Box(type, payload.ToArray());

        // ilst items are containers of 'data' boxes; QuickTime 'meta' can be a full box or (older files) a plain container
        if (Containers.Contains(type) || parentType == "ilst")
            return new Box(type, []) { Children = ParseChildren(payload, type, depth + 1) };

        if (FullContainers.Contains(type))
        {
            // ISO full box: [version/flags][child boxes...]; old QuickTime: [child boxes...]
            if (payload.Length >= 12 && IsBoxType(payload.Slice(4, 8)))
                return new Box(type, payload[..4].ToArray()) { Children = ParseChildren(payload[4..], type, depth + 1) };

            return new Box(type, []) { Children = ParseChildren(payload, type, depth + 1) };
        }

        return new Box(type, payload.ToArray());
    }


    // looks like [size][4 printable chars]
    static bool IsBoxType(ReadOnlySpan<byte> header)
    {
        if (header.Length < 8)
            return false;
        for (var i = 4; i < 8; i++)
        {
            if (header[i] < 0x20 || header[i] > 0x7E)
                return header[i] == 0xA9 && i == 4; // ©xxx
        }
        return true;
    }


    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        this.WriteTo(ms);
        return ms.ToArray();
    }


    public long Size
    {
        get
        {
            long size = 8 + this.Payload.Length;
            if (this.Children != null)
                size += this.Children.Sum(x => x.Size);
            return size > uint.MaxValue ? size + 8 : size;
        }
    }


    public void WriteTo(Stream output)
    {
        var size = this.Size;
        Span<byte> header = stackalloc byte[16];
        if (size > uint.MaxValue)
        {
            BinaryPrimitives.WriteUInt32BigEndian(header, 1);
            Encoding.Latin1.GetBytes(this.Type, header[4..8]);
            BinaryPrimitives.WriteUInt64BigEndian(header[8..], (ulong)size);
            output.Write(header);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(header, (uint)size);
            Encoding.Latin1.GetBytes(this.Type, header[4..8]);
            output.Write(header[..8]);
        }
        output.Write(this.Payload);
        if (this.Children != null)
        {
            foreach (var child in this.Children)
                child.WriteTo(output);
        }
    }
}


/// <summary>
/// Location of a top-level box in the file, without loading its payload.
/// </summary>
readonly record struct TopLevelBox(string Type, long Offset, long Size, int HeaderSize);


static class BoxScanner
{
    public static List<TopLevelBox> Scan(Stream stream)
    {
        var boxes = new List<TopLevelBox>();
        var length = stream.Length;
        long pos = 0;
        Span<byte> header = stackalloc byte[16];

        while (pos + 8 <= length)
        {
            stream.Position = pos;
            stream.ReadExactly(header[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.Latin1.GetString(header.Slice(4, 4));
            var headerSize = 8;

            if (size == 1)
            {
                stream.ReadExactly(header.Slice(8, 8));
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
                headerSize = 16;
            }
            else if (size == 0)
            {
                size = length - pos;
            }

            if (size < headerSize || pos + size > length)
            {
                // truncated final box (common for interrupted recordings) - stop here
                if (pos + size > length && size >= headerSize && length - pos >= headerSize)
                    boxes.Add(new TopLevelBox(type, pos, length - pos, headerSize));
                break;
            }

            boxes.Add(new TopLevelBox(type, pos, size, headerSize));
            pos += size;
        }
        return boxes;
    }


    public static Box ReadBox(Stream stream, TopLevelBox box)
    {
        if (box.Size > 512 * 1024 * 1024)
            throw new InvalidDataException($"'{box.Type}' box is too large to load");

        var payload = new byte[box.Size - box.HeaderSize];
        stream.Position = box.Offset + box.HeaderSize;
        stream.ReadExactly(payload);
        return new Box(box.Type, []) { Children = Box.ParseChildren(payload, null) };
    }
}
