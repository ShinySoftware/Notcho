using System.Text;

namespace Shiny.MovieConvert.Internals;

static class ContainerSniffer
{
    public static VideoContainer? Detect(string path)
    {
        Span<byte> header = stackalloc byte[64];
        int read;
        using (var fs = File.OpenRead(path))
            read = fs.ReadAtLeast(header, header.Length, false);

        return Detect(header[..read]);
    }


    public static VideoContainer? Detect(ReadOnlySpan<byte> h)
    {
        if (h.Length >= 12 && h.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(h.Slice(8, 4));
            return brand switch
            {
                "qt  " => VideoContainer.Mov,
                "M4V " or "M4VH" or "M4VP" => VideoContainer.M4v,
                _ => VideoContainer.Mp4
            };
        }

        // old QuickTime files can start with moov/mdat/wide/free
        if (h.Length >= 8 && (h.Slice(4, 4).SequenceEqual("moov"u8) || h.Slice(4, 4).SequenceEqual("mdat"u8) || h.Slice(4, 4).SequenceEqual("wide"u8)))
            return VideoContainer.Mov;

        if (h.Length >= 12 && h.StartsWith("RIFF"u8) && h.Slice(8, 4).SequenceEqual("AVI "u8))
            return VideoContainer.Avi;

        if (h.Length >= 4 && h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3)
            return h.IndexOf("webm"u8) >= 0 ? VideoContainer.WebM : VideoContainer.Mkv;

        if (h.Length >= 6 && (h.StartsWith("GIF87a"u8) || h.StartsWith("GIF89a"u8)))
            return VideoContainer.Gif;

        return null;
    }
}
