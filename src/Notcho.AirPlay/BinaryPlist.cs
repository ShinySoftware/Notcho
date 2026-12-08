using System.Buffers.Binary;
using System.Text;

namespace Notcho.AirPlay;

/// <summary>
/// Apple's binary property list (bplist00), the body of most of the control channel's requests and replies.
/// Values are plain .NET objects: <see cref="Dictionary{TKey,TValue}"/> of string to object, <see cref="List{T}"/>
/// of object, string, long, double, bool, byte[] and <see cref="DateTime"/>.
/// </summary>
public static class BinaryPlist
{
    static readonly byte[] Magic = "bplist00"u8.ToArray();
    static readonly DateTime Epoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Whether <paramref name="data"/> starts like a binary plist.</summary>
    public static bool IsBinaryPlist(ReadOnlySpan<byte> data) => data.Length >= 8 && data[..8].SequenceEqual(Magic);

    // ---------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------

    public static object Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40 || !IsBinaryPlist(data))
            throw new FormatException("Not a binary plist.");

        var trailer = data[^32..];
        var offsetSize = trailer[6];
        var refSize = trailer[7];
        var count = checked((int)BinaryPrimitives.ReadUInt64BigEndian(trailer[8..]));
        var top = checked((int)BinaryPrimitives.ReadUInt64BigEndian(trailer[16..]));
        var tableAt = checked((int)BinaryPrimitives.ReadUInt64BigEndian(trailer[24..]));
        // The table has to be there before anything is made the size it claims.
        if (offsetSize is < 1 or > 8 || refSize is < 1 or > 8 || count <= 0 || top >= count || (long)tableAt + (long)count * offsetSize > data.Length - 32)
            throw new FormatException("A binary plist's offset table doesn't fit in it.");

        var offsets = new int[count];
        for (var i = 0; i < count; i++)
            offsets[i] = checked((int)ReadSized(data.Slice(tableAt + i * offsetSize, offsetSize)));

        var reader = new Reader(data.ToArray(), offsets, refSize);
        return reader.Object(top, 0);
    }

    sealed class Reader(byte[] data, int[] offsets, int refSize)
    {
        /// <summary>
        /// Objects read in all. One object can be referred to many times, so a small plist could otherwise
        /// unfold into billions (an array holding itself, over and over).
        /// </summary>
        const int MaxObjects = 100_000;
        int read;

        public object Object(int index, int depth)
        {
            if (depth > 64)
                throw new FormatException("Binary plist nested too deeply.");
            if (++this.read > MaxObjects)
                throw new FormatException("Binary plist holds too many objects.");

            var at = offsets[index];
            var marker = data[at];
            var high = marker >> 4;
            var low = marker & 0x0F;

            switch (high)
            {
                case 0x0:
                    return low switch
                    {
                        0x8 => false,
                        0x9 => true,
                        _ => null!
                    };
                case 0x1:
                    {
                        var size = 1 << low;
                        var span = data.AsSpan(at + 1, size);
                        // 8-byte integers are signed; smaller ones are unsigned.
                        return size == 8 ? BinaryPrimitives.ReadInt64BigEndian(span) : (long)ReadSized(span);
                    }
                case 0x2:
                    {
                        var size = 1 << low;
                        var span = data.AsSpan(at + 1, size);
                        return size == 4 ? BinaryPrimitives.ReadSingleBigEndian(span) : BinaryPrimitives.ReadDoubleBigEndian(span);
                    }
                case 0x3:
                    return Epoch.AddSeconds(BinaryPrimitives.ReadDoubleBigEndian(data.AsSpan(at + 1, 8)));
                case 0x4:
                    {
                        var (length, start) = this.Length(at, low, 1);
                        return data.AsSpan(start, length).ToArray();
                    }
                case 0x5:
                    {
                        var (length, start) = this.Length(at, low, 1);
                        return Encoding.ASCII.GetString(data, start, length);
                    }
                case 0x6:
                    {
                        var (length, start) = this.Length(at, low, 2);
                        return Encoding.BigEndianUnicode.GetString(data, start, length * 2);
                    }
                case 0x8:
                    return (long)ReadSized(data.AsSpan(at + 1, low + 1));
                case 0xA:
                    {
                        var (length, start) = this.Length(at, low, refSize);
                        var list = new List<object>(length);
                        for (var i = 0; i < length; i++)
                            list.Add(this.Object(this.Ref(start + i * refSize), depth + 1));
                        return list;
                    }
                case 0xD:
                    {
                        var (length, start) = this.Length(at, low, 2 * refSize);
                        var dict = new Dictionary<string, object>(length);
                        for (var i = 0; i < length; i++)
                        {
                            var key = this.Object(this.Ref(start + i * refSize), depth + 1) as string ?? throw new FormatException("A binary plist key isn't a string.");
                            dict[key] = this.Object(this.Ref(start + (length + i) * refSize), depth + 1);
                        }
                        return dict;
                    }
                default:
                    throw new FormatException($"Binary plist object type 0x{marker:X2} isn't supported.");
            }
        }

        int Ref(int at) => checked((int)ReadSized(data.AsSpan(at, refSize)));

        /// <summary>
        /// A collection's or string's length: in the marker's low nibble, or an integer after it when that's 0xF.
        /// Each of its items takes <paramref name="unit"/> bytes, so a length the rest of the data can't hold is
        /// refused before anything is made that size (a few bytes claiming a billion-entry dictionary).
        /// </summary>
        (int Length, int Start) Length(int at, int low, int unit)
        {
            var (length, start) = low != 0x0F ? (low, at + 1) : this.LongLength(at);
            if (length < 0 || start + (long)length * unit > data.Length)
                throw new FormatException("A binary plist object claims more than there is.");
            return (length, start);
        }

        (int Length, int Start) LongLength(int at)
        {
            var size = 1 << (data[at + 1] & 0x0F);
            return (checked((int)ReadSized(data.AsSpan(at + 2, size))), at + 2 + size);
        }
    }

    static ulong ReadSized(ReadOnlySpan<byte> span)
    {
        ulong value = 0;
        foreach (var b in span)
            value = (value << 8) | b;
        return value;
    }

    // ---------------------------------------------------------------------------------------------
    // Writing
    // ---------------------------------------------------------------------------------------------

    public static byte[] Write(object value)
    {
        // Flatten into a list of objects, each collection referring to its members by index.
        var objects = new List<object>();
        Flatten(value, objects);

        var refSize = objects.Count < 256 ? 1 : objects.Count < 65536 ? 2 : 4;
        using var stream = new MemoryStream();
        stream.Write(Magic);

        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = stream.Position;
            WriteObject(stream, objects[i], refSize);
        }

        var tableAt = stream.Position;
        var offsetSize = tableAt < 256 ? 1 : tableAt < 65536 ? 2 : tableAt < 0x100000000 ? 4 : 8;
        foreach (var offset in offsets)
            WriteSized(stream, (ulong)offset, offsetSize);

        Span<byte> trailer = stackalloc byte[32];
        trailer[6] = (byte)offsetSize;
        trailer[7] = (byte)refSize;
        BinaryPrimitives.WriteUInt64BigEndian(trailer[8..], (ulong)objects.Count);
        BinaryPrimitives.WriteUInt64BigEndian(trailer[16..], 0);
        BinaryPrimitives.WriteUInt64BigEndian(trailer[24..], (ulong)tableAt);
        stream.Write(trailer);
        return stream.ToArray();
    }

    /// <summary>Every object once, the top one first; boxed values are wrapped so each occurrence is its own object.</summary>
    static int Flatten(object value, List<object> objects)
    {
        var at = objects.Count;
        switch (value)
        {
            case IDictionary<string, object> dict:
                {
                    var node = new DictNode(new int[dict.Count], new int[dict.Count]);
                    objects.Add(node);
                    var i = 0;
                    foreach (var (key, item) in dict)
                    {
                        node.Keys[i] = Flatten(key, objects);
                        node.Values[i] = Flatten(item, objects);
                        i++;
                    }
                    break;
                }
            case IList<object> list:
                {
                    var node = new ArrayNode(new int[list.Count]);
                    objects.Add(node);
                    for (var i = 0; i < list.Count; i++)
                        node.Items[i] = Flatten(list[i], objects);
                    break;
                }
            default:
                objects.Add(new Leaf(value));
                break;
        }
        return at;
    }

    sealed record DictNode(int[] Keys, int[] Values);
    sealed record ArrayNode(int[] Items);
    sealed record Leaf(object Value);

    static void WriteObject(Stream stream, object node, int refSize)
    {
        switch (node)
        {
            case DictNode dict:
                WriteMarker(stream, 0xD, dict.Keys.Length);
                foreach (var k in dict.Keys)
                    WriteSized(stream, (ulong)k, refSize);
                foreach (var v in dict.Values)
                    WriteSized(stream, (ulong)v, refSize);
                break;
            case ArrayNode array:
                WriteMarker(stream, 0xA, array.Items.Length);
                foreach (var item in array.Items)
                    WriteSized(stream, (ulong)item, refSize);
                break;
            case Leaf leaf:
                WriteLeaf(stream, leaf.Value);
                break;
        }
    }

    static void WriteLeaf(Stream stream, object value)
    {
        switch (value)
        {
            case bool b:
                stream.WriteByte(b ? (byte)0x09 : (byte)0x08);
                break;
            case byte or sbyte or short or ushort or int or uint or long:
                WriteInteger(stream, Convert.ToInt64(value));
                break;
            case ulong u:
                WriteInteger(stream, unchecked((long)u));
                break;
            case float or double:
                {
                    stream.WriteByte(0x23);
                    Span<byte> buffer = stackalloc byte[8];
                    BinaryPrimitives.WriteDoubleBigEndian(buffer, Convert.ToDouble(value));
                    stream.Write(buffer);
                    break;
                }
            case DateTime date:
                {
                    stream.WriteByte(0x33);
                    Span<byte> buffer = stackalloc byte[8];
                    BinaryPrimitives.WriteDoubleBigEndian(buffer, (date.ToUniversalTime() - Epoch).TotalSeconds);
                    stream.Write(buffer);
                    break;
                }
            case byte[] data:
                WriteMarker(stream, 0x4, data.Length);
                stream.Write(data);
                break;
            case string text when text.All(c => c < 128):
                WriteMarker(stream, 0x5, text.Length);
                stream.Write(Encoding.ASCII.GetBytes(text));
                break;
            case string text:
                WriteMarker(stream, 0x6, text.Length);
                stream.Write(Encoding.BigEndianUnicode.GetBytes(text));
                break;
            default:
                throw new NotSupportedException($"A {value?.GetType().Name ?? "null"} can't go in a binary plist.");
        }
    }

    static void WriteInteger(Stream stream, long value)
    {
        // Negative numbers always take 8 bytes; positive ones the fewest that hold them.
        var (marker, size) = value switch
        {
            < 0 => (0x13, 8),
            <= byte.MaxValue => (0x10, 1),
            <= ushort.MaxValue => (0x11, 2),
            <= uint.MaxValue => (0x12, 4),
            _ => (0x13, 8)
        };
        stream.WriteByte((byte)marker);
        WriteSized(stream, unchecked((ulong)value), size);
    }

    static void WriteMarker(Stream stream, int type, int length)
    {
        if (length < 15)
        {
            stream.WriteByte((byte)((type << 4) | length));
            return;
        }
        stream.WriteByte((byte)((type << 4) | 0x0F));
        WriteInteger(stream, length);
    }

    static void WriteSized(Stream stream, ulong value, int size)
    {
        for (var i = size - 1; i >= 0; i--)
            stream.WriteByte((byte)(value >> (i * 8)));
    }
}
