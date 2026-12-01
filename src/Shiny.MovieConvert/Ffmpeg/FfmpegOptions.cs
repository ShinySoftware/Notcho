namespace Shiny.MovieConvert;

public class FfmpegOptions
{
    /// <summary>
    /// Full path to ffmpeg. Null searches FFMPEG_PATH, then the PATH, then common install folders (Homebrew, /usr/local, /opt).
    /// </summary>
    public string? FfmpegPath { get; set; }

    /// <summary>Full path to ffprobe. Null looks next to ffmpeg, then the same places.</summary>
    public string? FfprobePath { get; set; }

    /// <summary>x264/x265 speed/size trade-off: ultrafast ... veryslow. Defaults to "medium".</summary>
    public string Preset { get; set; } = "medium";

    /// <summary>Extra arguments appended before the output path (advanced).</summary>
    public IList<string> ExtraArguments { get; } = [];
}
