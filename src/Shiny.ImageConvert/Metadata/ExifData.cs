using System.Buffers.Binary;
using System.Text;

namespace Shiny.ImageConvert.Metadata;

/// <summary>
/// Minimal editable TIFF/EXIF structure: IFD0, the Exif sub-IFD, Interop and GPS. The IFD1 thumbnail is dropped on
/// write because it would no longer match the image. Unknown entries are carried byte-for-byte.
/// </summary>
sealed class ExifData
{
    public const ushort TagImageDescription = 0x010E;
    public const ushort TagMake = 0x010F;
    public const ushort TagModel = 0x0110;
    public const ushort TagOrientation = 0x0112;
    public const ushort TagSoftware = 0x0131;
    public const ushort TagDateTime = 0x0132;
    public const ushort TagArtist = 0x013B;
    public const ushort TagCopyright = 0x8298;
    public const ushort TagExifPointer = 0x8769;
    public const ushort TagGpsPointer = 0x8825;
    public const ushort TagInteropPointer = 0xA005;
    public const ushort TagDateTimeOriginal = 0x9003;
    public const ushort TagDateTimeDigitized = 0x9004;
    public const ushort TagPixelXDimension = 0xA002;
    public const ushort TagPixelYDimension = 0xA003;

    public const ushort TagGpsVersion = 0x0000;
    public const ushort TagGpsLatitudeRef = 0x0001;
    public const ushort TagGpsLatitude = 0x0002;
    public const ushort TagGpsLongitudeRef = 0x0003;
    public const ushort TagGpsLongitude = 0x0004;
    public const ushort TagGpsAltitudeRef = 0x0005;
    public const ushort TagGpsAltitude = 0x0006;

    const ushort TypeByte = 1;
    const ushort TypeAscii = 2;
    const ushort TypeShort = 3;
    const ushort TypeLong = 4;
    const ushort TypeRational = 5;

    public bool LittleEndian { get; private set; } = true;
    public List<Entry> Ifd0 { get; } = [];
    public List<Entry> Exif { get; } = [];
    public List<Entry> Interop { get; } = [];
    public List<Entry> Gps { get; } = [];


    public sealed record Entry(ushort Tag, ushort Type, uint Count, byte[] Value);


    // ---- parse -----------------------------------------------------------------------------------

    /// <summary>
    /// Parses a raw TIFF block (the bytes after "Exif\0\0" in JPEG). Returns null when it isn't valid TIFF.
    /// </summary>
    public static ExifData? Parse(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
            return null;

        var data = new ExifData();
        if (tiff[0] == 'I' && tiff[1] == 'I')
            data.LittleEndian = true;
        else if (tiff[0] == 'M' && tiff[1] == 'M')
            data.LittleEndian = false;
        else
            return null;

        if (data.ReadU16(tiff, 2) != 42)
            return null;

        var ifd0 = data.ReadU32(tiff, 4);
        var buffer = tiff.ToArray();
        if (!data.ReadIfd(buffer, ifd0, data.Ifd0))
            return null;

        if (data.FindPointer(data.Ifd0, TagExifPointer) is { } exif)
        {
            data.ReadIfd(buffer, exif, data.Exif);
            if (data.FindPointer(data.Exif, TagInteropPointer) is { } interop)
                data.ReadIfd(buffer, interop, data.Interop);
        }
        if (data.FindPointer(data.Ifd0, TagGpsPointer) is { } gps)
            data.ReadIfd(buffer, gps, data.Gps);

        // pointers are recomputed on write
        data.Ifd0.RemoveAll(x => x.Tag is TagExifPointer or TagGpsPointer);
        data.Exif.RemoveAll(x => x.Tag == TagInteropPointer);
        return data;
    }


    uint? FindPointer(List<Entry> ifd, ushort tag)
    {
        var entry = ifd.FirstOrDefault(x => x.Tag == tag);
        if (entry == null || entry.Value.Length < 4)
            return null;

        return this.ReadU32(entry.Value, 0);
    }


    bool ReadIfd(byte[] tiff, uint offset, List<Entry> target)
    {
        if (offset < 8 || offset + 2 > tiff.Length)
            return false;

        var count = this.ReadU16(tiff, (int)offset);
        var pos = (int)offset + 2;
        if (pos + count * 12 > tiff.Length)
            return false;

        for (var i = 0; i < count; i++, pos += 12)
        {
            var tag = this.ReadU16(tiff, pos);
            var type = this.ReadU16(tiff, pos + 2);
            var n = this.ReadU32(tiff, pos + 4);
            var size = TypeSize(type);
            if (size == 0)
                continue; // unknown type - can't know its length, drop it

            var length = (long)size * n;
            if (length > tiff.Length)
                continue;

            byte[] value;
            if (length <= 4)
            {
                value = tiff.AsSpan(pos + 8, (int)length).ToArray();
            }
            else
            {
                var valueOffset = this.ReadU32(tiff, pos + 8);
                if (valueOffset + length > tiff.Length)
                    continue;
                value = tiff.AsSpan((int)valueOffset, (int)length).ToArray();
            }
            target.Add(new Entry(tag, type, n, value));
        }
        return true;
    }


    // ---- serialize -------------------------------------------------------------------------------

    public byte[] ToTiff()
    {
        // layout: header | IFD0 | Exif | Interop | GPS - each IFD followed by its overflow values
        var exif = this.Exif.ToList();
        var ifd0 = this.Ifd0.ToList();
        var hasInterop = this.Interop.Count > 0 && exif.Count > 0;
        var hasExif = exif.Count > 0;
        var hasGps = this.Gps.Count > 0;

        if (hasInterop)
            exif.Add(this.Pointer(TagInteropPointer));
        if (hasExif)
            ifd0.Add(this.Pointer(TagExifPointer));
        if (hasGps)
            ifd0.Add(this.Pointer(TagGpsPointer));

        ifd0.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        exif.Sort((a, b) => a.Tag.CompareTo(b.Tag));
        var interop = this.Interop.OrderBy(x => x.Tag).ToList();
        var gps = this.Gps.OrderBy(x => x.Tag).ToList();

        var ifd0Offset = 8u;
        var exifOffset = ifd0Offset + BlockSize(ifd0);
        var interopOffset = exifOffset + (hasExif ? BlockSize(exif) : 0);
        var gpsOffset = interopOffset + (hasInterop ? BlockSize(interop) : 0);
        var total = gpsOffset + (hasGps ? BlockSize(gps) : 0);

        var buffer = new byte[total];
        buffer[0] = buffer[1] = (byte)(this.LittleEndian ? 'I' : 'M');
        this.WriteU16(buffer, 2, 42);
        this.WriteU32(buffer, 4, ifd0Offset);

        var pointers = new Dictionary<Entry, uint>(ReferenceEqualityComparer.Instance);
        AddPointer(ifd0, TagExifPointer, exifOffset);
        AddPointer(ifd0, TagGpsPointer, gpsOffset);
        AddPointer(exif, TagInteropPointer, interopOffset);

        void AddPointer(List<Entry> ifd, ushort tag, uint value)
        {
            var e = ifd.FirstOrDefault(x => x.Tag == tag);
            if (e != null)
                pointers[e] = value;
        }

        this.WriteIfd(buffer, ifd0Offset, ifd0, pointers);
        if (hasExif)
            this.WriteIfd(buffer, exifOffset, exif, pointers);
        if (hasInterop)
            this.WriteIfd(buffer, interopOffset, interop, pointers);
        if (hasGps)
            this.WriteIfd(buffer, gpsOffset, gps, pointers);

        return buffer;
    }


    Entry Pointer(ushort tag) => new(tag, TypeLong, 1, new byte[4]);


    static uint BlockSize(List<Entry> entries)
    {
        var size = 2u + 12u * (uint)entries.Count + 4u;
        foreach (var e in entries)
        {
            if (e.Value.Length > 4)
                size += (uint)(e.Value.Length + (e.Value.Length & 1));
        }
        return size;
    }


    void WriteIfd(byte[] buffer, uint offset, List<Entry> entries, Dictionary<Entry, uint> pointers)
    {
        var pos = (int)offset;
        var overflow = offset + 2u + 12u * (uint)entries.Count + 4u;

        this.WriteU16(buffer, pos, (ushort)entries.Count);
        pos += 2;
        foreach (var e in entries)
        {
            this.WriteU16(buffer, pos, e.Tag);
            this.WriteU16(buffer, pos + 2, e.Type);
            this.WriteU32(buffer, pos + 4, e.Count);

            if (pointers.TryGetValue(e, out var pointer))
            {
                this.WriteU32(buffer, pos + 8, pointer);
            }
            else if (e.Value.Length <= 4)
            {
                e.Value.CopyTo(buffer, pos + 8);
            }
            else
            {
                this.WriteU32(buffer, pos + 8, overflow);
                e.Value.CopyTo(buffer, (int)overflow);
                overflow += (uint)(e.Value.Length + (e.Value.Length & 1));
            }
            pos += 12;
        }
        this.WriteU32(buffer, pos, 0); // no next IFD (thumbnail IFD1 dropped)
    }


    // ---- typed accessors -------------------------------------------------------------------------

    public void Remove(List<Entry> ifd, ushort tag) => ifd.RemoveAll(x => x.Tag == tag);


    public void SetAscii(List<Entry> ifd, ushort tag, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value + '\0');
        this.Set(ifd, new Entry(tag, TypeAscii, (uint)bytes.Length, bytes));
    }


    public string? GetAscii(List<Entry> ifd, ushort tag)
    {
        var e = ifd.FirstOrDefault(x => x.Tag == tag);
        return e == null ? null : Encoding.UTF8.GetString(e.Value).TrimEnd('\0', ' ');
    }


    public void SetShort(List<Entry> ifd, ushort tag, ushort value)
    {
        var bytes = new byte[2];
        this.WriteU16(bytes, 0, value);
        this.Set(ifd, new Entry(tag, TypeShort, 1, bytes));
    }


    public int? GetInteger(List<Entry> ifd, ushort tag)
    {
        var e = ifd.FirstOrDefault(x => x.Tag == tag);
        return e?.Type switch
        {
            TypeShort when e.Value.Length >= 2 => this.ReadU16(e.Value, 0),
            TypeLong when e.Value.Length >= 4 => (int)this.ReadU32(e.Value, 0),
            _ => null
        };
    }


    public void SetLong(List<Entry> ifd, ushort tag, uint value)
    {
        var bytes = new byte[4];
        this.WriteU32(bytes, 0, value);
        this.Set(ifd, new Entry(tag, TypeLong, 1, bytes));
    }


    public void SetByte(List<Entry> ifd, ushort tag, params byte[] values)
        => this.Set(ifd, new Entry(tag, TypeByte, (uint)values.Length, values));


    public void SetRationals(List<Entry> ifd, ushort tag, params (uint Numerator, uint Denominator)[] values)
    {
        var bytes = new byte[values.Length * 8];
        for (var i = 0; i < values.Length; i++)
        {
            this.WriteU32(bytes, i * 8, values[i].Numerator);
            this.WriteU32(bytes, i * 8 + 4, values[i].Denominator);
        }
        this.Set(ifd, new Entry(tag, TypeRational, (uint)values.Length, bytes));
    }


    void Set(List<Entry> ifd, Entry entry)
    {
        ifd.RemoveAll(x => x.Tag == entry.Tag);
        ifd.Add(entry);
    }


    static int TypeSize(ushort type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 or 13 => 4,
        5 or 10 or 12 => 8,
        _ => 0
    };


    ushort ReadU16(ReadOnlySpan<byte> b, int offset) => this.LittleEndian
        ? BinaryPrimitives.ReadUInt16LittleEndian(b[offset..])
        : BinaryPrimitives.ReadUInt16BigEndian(b[offset..]);

    uint ReadU32(ReadOnlySpan<byte> b, int offset) => this.LittleEndian
        ? BinaryPrimitives.ReadUInt32LittleEndian(b[offset..])
        : BinaryPrimitives.ReadUInt32BigEndian(b[offset..]);

    void WriteU16(Span<byte> b, int offset, ushort value)
    {
        if (this.LittleEndian)
            BinaryPrimitives.WriteUInt16LittleEndian(b[offset..], value);
        else
            BinaryPrimitives.WriteUInt16BigEndian(b[offset..], value);
    }

    void WriteU32(Span<byte> b, int offset, uint value)
    {
        if (this.LittleEndian)
            BinaryPrimitives.WriteUInt32LittleEndian(b[offset..], value);
        else
            BinaryPrimitives.WriteUInt32BigEndian(b[offset..], value);
    }
}
