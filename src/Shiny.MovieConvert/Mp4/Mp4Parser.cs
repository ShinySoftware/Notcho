using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Shiny.MovieConvert.Mp4;

/// <summary>
/// Reads stream info and tags from MP4 / MOV / M4V without decoding - works on every platform.
/// Tags come from iTunes-style ilst (udta/meta), Apple mdta keys (moov/meta) and classic QuickTime ©xxx user data.
/// </summary>
static partial class Mp4Parser
{
    public static readonly DateTime Epoch1904 = new(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // iTunes / QuickTime four-character codes -> friendly field
    public const string Title = "©nam";
    public const string Artist = "©ART";
    public const string Album = "©alb";
    public const string Comment = "©cmt";
    public const string Description = "desc";
    public const string Copyright = "cprt";
    public const string Genre = "©gen";
    public const string Date = "©day";
    public const string Encoder = "©too";
    public const string Make = "©mak";
    public const string Model = "©mod";
    public const string Location = "©xyz";

    // Apple mdta keys
    public const string AppleTitle = "com.apple.quicktime.title";
    public const string AppleArtist = "com.apple.quicktime.artist";
    public const string AppleAlbum = "com.apple.quicktime.album";
    public const string AppleComment = "com.apple.quicktime.comment";
    public const string AppleDescription = "com.apple.quicktime.description";
    public const string AppleCopyright = "com.apple.quicktime.copyright";
    public const string AppleGenre = "com.apple.quicktime.genre";
    public const string AppleMake = "com.apple.quicktime.make";
    public const string AppleModel = "com.apple.quicktime.model";
    public const string AppleSoftware = "com.apple.quicktime.software";
    public const string AppleCreationDate = "com.apple.quicktime.creationdate";
    public const string AppleLocation = "com.apple.quicktime.location.ISO6709";


    public static Box ReadMoov(Stream stream)
    {
        var top = BoxScanner.Scan(stream);
        var moov = top.FirstOrDefault(x => x.Type == "moov");
        if (moov.Type == null)
            throw new InvalidDataException("No 'moov' box - the file is not a complete MP4/MOV");

        return BoxScanner.ReadBox(stream, moov);
    }


    public static MovieInfo ReadInfo(string path)
    {
        using var fs = File.OpenRead(path);
        var moov = ReadMoov(fs);
        var container = Internals.ContainerSniffer.Detect(path);

        var (timescale, duration, _) = ReadMvhd(moov);
        var seconds = timescale > 0 ? (double)duration / timescale : 0;

        string? videoCodec = null, audioCodec = null;
        int width = 0, height = 0, rotation = 0;
        double fps = 0;
        int? channels = null, sampleRate = null;

        foreach (var trak in moov.All("trak"))
        {
            var handler = HandlerType(trak.Path("mdia", "hdlr"));
            var stsd = trak.Path("mdia", "minf", "stbl", "stsd");
            var entry = stsd != null && stsd.Payload.Length >= 16 ? stsd.Payload.AsSpan(8) : default;
            var fourcc = entry.Length >= 8 ? Encoding.Latin1.GetString(entry.Slice(4, 4)) : null;

            if (handler == "vide" && videoCodec == null)
            {
                videoCodec = CodecName(fourcc);
                (width, height, rotation) = ReadTkhd(trak.Child("tkhd"));

                var (mdTimescale, mdDuration) = ReadMdhd(trak.Path("mdia", "mdhd"));
                var samples = SampleCount(trak.Path("mdia", "minf", "stbl", "stts"));
                if (mdTimescale > 0 && mdDuration > 0 && samples > 0)
                    fps = Math.Round(samples / ((double)mdDuration / mdTimescale), 3);

                if (seconds == 0 && mdTimescale > 0)
                    seconds = (double)mdDuration / mdTimescale;
            }
            else if (handler == "soun" && audioCodec == null)
            {
                audioCodec = CodecName(fourcc);
                // AudioSampleEntry: [size][fmt][6 reserved][2 dref][8 reserved][2 channels][2 bits][4 reserved][4 rate 16.16]
                if (entry.Length >= 36)
                {
                    channels = BinaryPrimitives.ReadUInt16BigEndian(entry[24..]);
                    sampleRate = (int)(BinaryPrimitives.ReadUInt32BigEndian(entry[32..]) >> 16);
                }
            }
        }

        var size = new FileInfo(path).Length;
        var swap = rotation is 90 or 270;
        return new MovieInfo(
            container,
            TimeSpan.FromSeconds(seconds),
            swap ? height : width,
            swap ? width : height,
            rotation,
            fps,
            videoCodec,
            audioCodec,
            seconds > 0 ? (long)(size * 8 / seconds) : null,
            channels,
            sampleRate,
            size
        );
    }


    public static MovieMetadata ReadMetadata(string path)
    {
        using var fs = File.OpenRead(path);
        return ReadMetadata(ReadMoov(fs));
    }


    public static MovieMetadata ReadMetadata(Box moov)
    {
        var tags = ReadTags(moov);
        var (_, _, created) = ReadMvhd(moov);

        string? Get(params string[] keys)
        {
            foreach (var key in keys)
            {
                if (tags.TryGetValue(key, out var v) && !String.IsNullOrWhiteSpace(v))
                    return v.Trim();
            }
            return null;
        }

        var dateText = Get(AppleCreationDate, Date);
        DateTimeOffset? date = dateText != null && DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : created;

        var location = ParseIso6709(Get(AppleLocation, Location));
        return new MovieMetadata
        {
            Title = Get(AppleTitle, Title),
            Artist = Get(AppleArtist, Artist),
            Album = Get(AppleAlbum, Album),
            Comment = Get(AppleComment, Comment),
            Description = Get(AppleDescription, Description),
            Copyright = Get(AppleCopyright, Copyright),
            Genre = Get(AppleGenre, Genre),
            Make = Get(AppleMake, Make),
            Model = Get(AppleModel, Model),
            Encoder = Get(AppleSoftware, Encoder),
            CreationDate = date,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            Altitude = location?.Altitude,
            Tags = tags
        };
    }


    /// <summary>
    /// All text tags from the three metadata styles. Apple mdta wins over iTunes ilst, which wins over ©xxx user data.
    /// </summary>
    public static Dictionary<string, string> ReadTags(Box moov)
    {
        var tags = new Dictionary<string, string>();

        // classic QuickTime user data: udta/©xxx = [len16][lang16][text]
        if (moov.Child("udta") is { } udta)
        {
            foreach (var box in udta.Children ?? [])
            {
                if (box.Type[0] == '©' && box.Payload.Length >= 4)
                {
                    var len = BinaryPrimitives.ReadUInt16BigEndian(box.Payload);
                    if (4 + len <= box.Payload.Length)
                        tags[box.Type] = Encoding.UTF8.GetString(box.Payload, 4, len).TrimEnd('\0');
                }
            }

            // iTunes style: udta/meta/ilst/<fourcc>/data
            if (udta.Path("meta", "ilst") is { } ilst)
            {
                foreach (var item in ilst.Children ?? [])
                {
                    if (DataText(item) is { } text)
                        tags[item.Type] = text;
                }
            }
        }

        // Apple style: moov/meta with keys + ilst indexed by key number
        if (moov.Child("meta") is { } meta && meta.Child("keys") is { } keys && meta.Child("ilst") is { } mdtaList)
        {
            var names = ParseKeys(keys);
            foreach (var item in mdtaList.Children ?? [])
            {
                var index = (int)BinaryPrimitives.ReadUInt32BigEndian(Encoding.Latin1.GetBytes(item.Type));
                if (index >= 1 && index <= names.Count && DataText(item) is { } text)
                    tags[names[index - 1]] = text;
            }
        }
        return tags;
    }


    public static List<string> ParseKeys(Box keys)
    {
        var names = new List<string>();
        var p = keys.Payload;
        if (p.Length < 8)
            return names;

        var count = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(4));
        var pos = 8;
        for (var i = 0; i < count && pos + 8 <= p.Length; i++)
        {
            var size = (int)BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(pos));
            if (size < 8 || pos + size > p.Length)
                break;
            names.Add(Encoding.UTF8.GetString(p, pos + 8, size - 8));
            pos += size;
        }
        return names;
    }


    // 'data' box: [type indicator 4][locale 4][value]; type 1 = UTF-8
    static string? DataText(Box item)
    {
        var data = item.Child("data");
        if (data == null || data.Payload.Length < 8)
            return null;

        var type = BinaryPrimitives.ReadUInt32BigEndian(data.Payload) & 0xFFFFFF;
        return type switch
        {
            1 => Encoding.UTF8.GetString(data.Payload, 8, data.Payload.Length - 8),
            2 => Encoding.BigEndianUnicode.GetString(data.Payload, 8, data.Payload.Length - 8),
            21 when data.Payload.Length >= 9 => ReadSignedInt(data.Payload.AsSpan(8)).ToString(CultureInfo.InvariantCulture),
            _ => null
        };
    }


    static long ReadSignedInt(ReadOnlySpan<byte> b) => b.Length switch
    {
        1 => (sbyte)b[0],
        2 => BinaryPrimitives.ReadInt16BigEndian(b),
        4 => BinaryPrimitives.ReadInt32BigEndian(b),
        8 => BinaryPrimitives.ReadInt64BigEndian(b),
        _ => 0
    };


    public static (uint Timescale, ulong Duration, DateTimeOffset? Created) ReadMvhd(Box moov)
    {
        var mvhd = moov.Child("mvhd")?.Payload;
        if (mvhd == null || mvhd.Length < 20)
            return (0, 0, null);

        ulong created;
        uint timescale;
        ulong duration;
        if (mvhd[0] == 1 && mvhd.Length >= 32)
        {
            created = BinaryPrimitives.ReadUInt64BigEndian(mvhd.AsSpan(4));
            timescale = BinaryPrimitives.ReadUInt32BigEndian(mvhd.AsSpan(20));
            duration = BinaryPrimitives.ReadUInt64BigEndian(mvhd.AsSpan(24));
        }
        else
        {
            created = BinaryPrimitives.ReadUInt32BigEndian(mvhd.AsSpan(4));
            timescale = BinaryPrimitives.ReadUInt32BigEndian(mvhd.AsSpan(12));
            duration = BinaryPrimitives.ReadUInt32BigEndian(mvhd.AsSpan(16));
        }

        // 0 means unset; anything before 1970 is a muxer that wrote unix time or garbage
        DateTimeOffset? date = created > 2082844800 && created < 2082844800UL + 4102444800UL
            ? new DateTimeOffset(Epoch1904.AddSeconds(created))
            : null;
        return (timescale, duration, date);
    }


    static (uint Timescale, ulong Duration) ReadMdhd(Box? mdhd)
    {
        var p = mdhd?.Payload;
        if (p == null || p.Length < 20)
            return (0, 0);

        return p[0] == 1 && p.Length >= 32
            ? (BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(20)), BinaryPrimitives.ReadUInt64BigEndian(p.AsSpan(24)))
            : (BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(12)), BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(16)));
    }


    static (int Width, int Height, int Rotation) ReadTkhd(Box? tkhd)
    {
        var p = tkhd?.Payload;
        if (p == null)
            return (0, 0, 0);

        // v0: 84 byte payload, v1: 96 - matrix sits 40 (v0) / 52 (v1) bytes in, width/height are the last 8 bytes
        var matrixOffset = p[0] == 1 ? 52 : 40;
        if (p.Length < matrixOffset + 44)
            return (0, 0, 0);

        var a = BinaryPrimitives.ReadInt32BigEndian(p.AsSpan(matrixOffset));
        var b = BinaryPrimitives.ReadInt32BigEndian(p.AsSpan(matrixOffset + 4));
        var w = (int)(BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(matrixOffset + 36)) >> 16);
        var h = (int)(BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(matrixOffset + 40)) >> 16);

        var degrees = (int)Math.Round(Math.Atan2(b, a) * 180 / Math.PI);
        var rotation = ((degrees % 360) + 360) % 360;
        return (w, h, rotation);
    }


    static long SampleCount(Box? stts)
    {
        var p = stts?.Payload;
        if (p == null || p.Length < 8)
            return 0;

        var entries = BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(4));
        long total = 0;
        for (var i = 0; i < entries && 8 + i * 8 + 8 <= p.Length; i++)
            total += BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(8 + i * 8));
        return total;
    }


    static string? HandlerType(Box? hdlr)
        => hdlr != null && hdlr.Payload.Length >= 12 ? Encoding.Latin1.GetString(hdlr.Payload, 8, 4) : null;


    static string? CodecName(string? fourcc) => fourcc switch
    {
        null => null,
        "avc1" or "avc3" => "h264",
        "hvc1" or "hev1" => "hevc",
        "vp08" => "vp8",
        "vp09" => "vp9",
        "av01" => "av1",
        "mp4v" => "mpeg4",
        "jpeg" or "mjpa" or "mjpb" => "mjpeg",
        "apcn" or "apch" or "apcs" or "apco" or "ap4h" or "ap4x" => "prores",
        "mp4a" => "aac",
        "Opus" => "opus",
        "ac-3" => "ac3",
        "ec-3" => "eac3",
        "alac" => "alac",
        "fLaC" => "flac",
        ".mp3" => "mp3",
        "lpcm" or "sowt" or "twos" or "in24" or "in32" or "fl32" or "fl64" => "pcm",
        _ => fourcc.Trim()
    };


    /// <summary>ISO 6709 location, e.g. "+43.6532-079.3832+076.500/"</summary>
    public static (double Latitude, double Longitude, double? Altitude)? ParseIso6709(string? value)
    {
        if (value == null)
            return null;

        var match = Iso6709Regex().Match(value);
        if (!match.Success)
            return null;

        var lat = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var lon = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        double? alt = match.Groups[3].Success ? double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : null;
        return (lat, lon, alt);
    }


    public static string FormatIso6709(double latitude, double longitude, double? altitude)
    {
        var s = latitude.ToString("+00.0000;-00.0000", CultureInfo.InvariantCulture)
              + longitude.ToString("+000.0000;-000.0000", CultureInfo.InvariantCulture);
        if (altitude != null)
            s += altitude.Value.ToString("+000.000;-000.000", CultureInfo.InvariantCulture);
        return s + "/";
    }


    [GeneratedRegex(@"^([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)([+-]\d+(?:\.\d+)?)?")]
    private static partial Regex Iso6709Regex();
}
