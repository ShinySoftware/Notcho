using System.Globalization;
using Shiny.MovieConvert.Internals;

namespace Shiny.MovieConvert.Ffmpeg;

/// <summary>
/// Builds ffmpeg command lines. Pure - unit tested without ffmpeg installed.
/// </summary>
static class FfmpegArguments
{
    public static List<string> Convert(
        string input,
        string output,
        VideoContainer container,
        MovieInfo source,
        MovieConvertOptions options,
        MovieMetadata? metadata,
        FfmpegOptions ffmpeg
    )
    {
        if (container == VideoContainer.Gif)
            return Gif(input, output, source, options);

        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:1", "-nostats" };

        // input seek is fast and frame accurate when re-encoding
        if (options.Start != null)
            args.AddRange(["-ss", Seconds(options.Start.Value)]);

        args.AddRange(["-i", input]);

        if (options.Duration != null)
            args.AddRange(["-t", Seconds(options.Duration.Value)]);

        args.AddRange(["-map", "0:v:0?"]);
        if (!options.RemoveAudio)
            args.AddRange(["-map", "0:a:0?"]);

        // ---- video ----
        var codec = ResolveVideoCodec(options.VideoCodec, container);
        args.AddRange(["-c:v", Encoder(codec)]);

        var filters = new List<string>();
        // a GIF's width and height can be odd, which H.264 and HEVC refuse: it's always scaled, to even numbers
        if (options.Width != null || options.Height != null || (source.Container == VideoContainer.Gif && source.Width > 0))
        {
            var (w, h) = SizeCalculator.Calculate(source.Width, source.Height, options);
            filters.Add(source.Width > 0 ? $"scale={w}:{h}" : $"scale={options.Width ?? -2}:{options.Height ?? -2}");
        }
        if (options.FrameRate != null)
            filters.Add("fps=" + Number(options.FrameRate.Value));
        if (filters.Count > 0)
            args.AddRange(["-vf", String.Join(",", filters)]);

        if (options.VideoBitrate != null)
        {
            args.AddRange(["-b:v", options.VideoBitrate.Value.ToString(CultureInfo.InvariantCulture)]);
        }
        else
        {
            switch (codec)
            {
                case VideoCodec.Vp9:
                    args.AddRange(["-crf", Crf(codec, options.Quality), "-b:v", "0"]);
                    break;
                case VideoCodec.Mpeg4:
                    args.AddRange(["-q:v", Crf(codec, options.Quality)]);
                    break;
                default:
                    args.AddRange(["-crf", Crf(codec, options.Quality)]);
                    break;
            }
        }

        if (codec is VideoCodec.H264 or VideoCodec.Hevc)
        {
            args.AddRange(["-preset", ffmpeg.Preset, "-pix_fmt", "yuv420p"]);
            if (codec == VideoCodec.Hevc && container.IsIsoBmff())
                args.AddRange(["-tag:v", "hvc1"]); // Apple players need hvc1
        }
        else if (codec == VideoCodec.Vp9)
        {
            args.AddRange(["-row-mt", "1"]);
        }

        // ---- audio ----
        if (options.RemoveAudio)
        {
            args.Add("-an");
        }
        else
        {
            var audio = ResolveAudioCodec(options.AudioCodec, container);
            args.AddRange(["-c:a", audio switch { AudioCodec.Mp3 => "libmp3lame", AudioCodec.Opus => "libopus", _ => "aac" }]);
            args.AddRange(["-b:a", (options.AudioBitrate ?? 128_000).ToString(CultureInfo.InvariantCulture)]);
        }

        // ---- metadata ----
        AddMetadata(args, metadata, container);

        if (container.IsIsoBmff())
            args.AddRange(["-movflags", "+faststart"]);

        args.AddRange(ffmpeg.ExtraArguments);
        args.AddRange(["-f", Muxer(container), output]);
        return args;
    }


    /// <summary>
    /// An animated GIF from a movie or another GIF. The frame rate and size are applied first, then a palette is made
    /// for this clip alone (from the pixels that change, so a still background doesn't use up the colours) and the
    /// frames are drawn with it, ordered dithering keeping the frames' unchanged areas identical so they compress.
    /// </summary>
    public static List<string> Gif(string input, string output, MovieInfo source, MovieConvertOptions options)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:1", "-nostats" };
        if (options.Start != null)
            args.AddRange(["-ss", Seconds(options.Start.Value)]);
        args.AddRange(["-i", input]);
        if (options.Duration != null)
            args.AddRange(["-t", Seconds(options.Duration.Value)]);

        // a GIF made from a GIF keeps its own timing unless asked; one from a movie gets the GIF default
        var fps = options.FrameRate ?? (source.Container == VideoContainer.Gif ? null : MovieConvertOptions.DefaultGifFrameRate);
        if (fps != null && source.FrameRate > 0)
            fps = Math.Min(fps.Value, source.FrameRate);

        var filters = new List<string>();
        if (fps != null)
            filters.Add("fps=" + Number(fps.Value));
        if (options.Width != null || options.Height != null)
        {
            var (w, h) = SizeCalculator.Calculate(source.Width, source.Height, options);
            filters.Add(source.Width > 0 ? $"scale={w}:{h}:flags=lanczos" : $"scale={options.Width ?? -2}:{options.Height ?? -2}:flags=lanczos");
        }

        var colours = options.Quality switch
        {
            VideoQuality.Low => 64,
            VideoQuality.Medium => 128,
            _ => 256
        };
        var scaled = filters.Count > 0 ? String.Join(",", filters) + "," : "";
        args.AddRange([
            "-filter_complex",
            $"[0:v:0]{scaled}split[a][b];[a]palettegen=max_colors={colours}:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle"
        ]);
        args.AddRange(["-an", "-loop", "0", "-f", "gif", output]);
        return args;
    }


    /// <summary>Retag without re-encoding (for MKV/AVI/WebM).</summary>
    public static List<string> WriteMetadata(string input, string output, VideoContainer container, MovieMetadata metadata)
    {
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-i", input, "-map", "0", "-c", "copy" };
        AddMetadata(args, metadata, container);
        args.AddRange(["-f", Muxer(container), output]);
        return args;
    }


    public static List<string> Probe(string input)
        => ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", input];


    static void AddMetadata(List<string> args, MovieMetadata? m, VideoContainer container)
    {
        // start clean and write exactly the merged set
        args.AddRange(["-map_metadata", "-1"]);
        if (m == null)
            return;

        void Tag(string key, string? value)
        {
            if (!String.IsNullOrEmpty(value))
                args.AddRange(["-metadata", $"{key}={value}"]);
        }

        Tag("title", m.Title);
        Tag("artist", m.Artist);
        Tag("album", m.Album);
        Tag("comment", m.Comment);
        Tag("description", m.Description);
        Tag("copyright", m.Copyright);
        Tag("genre", m.Genre);
        Tag("encoder", m.Encoder);
        Tag("make", m.Make);
        Tag("model", m.Model);
        if (m.CreationDate != null)
            Tag("creation_time", m.CreationDate.Value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffffZ", CultureInfo.InvariantCulture));
        if (m.HasLocation)
            Tag("location", Mp4.Mp4Parser.FormatIso6709(m.Latitude!.Value, m.Longitude!.Value, m.Altitude));
        if (container.IsIsoBmff() && (m.Make != null || m.Model != null))
            args.AddRange(["-movflags", "+use_metadata_tags"]);
    }


    public static VideoCodec ResolveVideoCodec(VideoCodec codec, VideoContainer container) => codec != VideoCodec.Auto
        ? codec
        : container switch
        {
            VideoContainer.WebM => VideoCodec.Vp9,
            VideoContainer.Avi => VideoCodec.Mpeg4,
            _ => VideoCodec.H264
        };


    public static AudioCodec ResolveAudioCodec(AudioCodec codec, VideoContainer container) => codec != AudioCodec.Auto
        ? codec
        : container switch
        {
            VideoContainer.WebM => AudioCodec.Opus,
            VideoContainer.Avi => AudioCodec.Mp3,
            _ => AudioCodec.Aac
        };


    static string Encoder(VideoCodec codec) => codec switch
    {
        VideoCodec.Hevc => "libx265",
        VideoCodec.Vp9 => "libvpx-vp9",
        VideoCodec.Av1 => "libsvtav1",
        VideoCodec.Mpeg4 => "mpeg4",
        _ => "libx264"
    };


    static string Crf(VideoCodec codec, VideoQuality quality)
    {
        // Low, Medium, High, Highest
        int[] values = codec switch
        {
            VideoCodec.Hevc => [32, 28, 24, 20],
            VideoCodec.Vp9 => [40, 34, 30, 24],
            VideoCodec.Av1 => [45, 38, 32, 26],
            VideoCodec.Mpeg4 => [10, 6, 4, 2],
            _ => [30, 25, 21, 18]
        };
        return values[(int)quality].ToString(CultureInfo.InvariantCulture);
    }


    static string Muxer(VideoContainer container) => container switch
    {
        VideoContainer.Mov => "mov",
        VideoContainer.M4v => "ipod",
        VideoContainer.Mkv => "matroska",
        VideoContainer.Avi => "avi",
        VideoContainer.WebM => "webm",
        _ => "mp4"
    };


    static string Seconds(TimeSpan value) => value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
    static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
