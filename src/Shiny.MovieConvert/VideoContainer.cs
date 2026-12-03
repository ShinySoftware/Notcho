namespace Shiny.MovieConvert;

public enum VideoContainer
{
    Mp4,
    Mov,
    M4v,
    Mkv,
    Avi,
    WebM,

    /// <summary>
    /// An animated GIF: frames only, no audio and no tags. A movie can be made into one and one can be made into a
    /// movie, or into a smaller GIF (fewer frames a second, a smaller size).
    /// </summary>
    Gif
}


public enum VideoCodec
{
    /// <summary>The usual codec for the output container (H.264 for MP4/MOV/MKV, VP9 for WebM, MPEG-4 Part 2 for AVI)</summary>
    Auto,
    H264,

    /// <summary>H.265 / HEVC - roughly half the size of H.264 at the same quality</summary>
    Hevc,
    Vp9,
    Av1,

    /// <summary>MPEG-4 Part 2 (DivX/Xvid style) - for old AVI players</summary>
    Mpeg4
}


public enum AudioCodec
{
    /// <summary>AAC for MP4/MOV/MKV, Opus for WebM, MP3 for AVI</summary>
    Auto,
    Aac,
    Mp3,
    Opus
}


/// <summary>
/// Quality presets used when <see cref="MovieConvertOptions.VideoBitrate"/> is not set.
/// </summary>
public enum VideoQuality
{
    Low,
    Medium,
    High,
    Highest
}


public static class VideoContainerExtensions
{
    public static string GetFileExtension(this VideoContainer container) => container switch
    {
        VideoContainer.Mp4 => ".mp4",
        VideoContainer.Mov => ".mov",
        VideoContainer.M4v => ".m4v",
        VideoContainer.Mkv => ".mkv",
        VideoContainer.Avi => ".avi",
        VideoContainer.WebM => ".webm",
        VideoContainer.Gif => ".gif",
        _ => throw new ArgumentOutOfRangeException(nameof(container))
    };


    public static string GetMimeType(this VideoContainer container) => container switch
    {
        VideoContainer.Mp4 => "video/mp4",
        VideoContainer.Mov => "video/quicktime",
        VideoContainer.M4v => "video/x-m4v",
        VideoContainer.Mkv => "video/x-matroska",
        VideoContainer.Avi => "video/x-msvideo",
        VideoContainer.WebM => "video/webm",
        VideoContainer.Gif => "image/gif",
        _ => throw new ArgumentOutOfRangeException(nameof(container))
    };


    /// <summary>MP4, MOV and M4V share the ISO base media file format</summary>
    public static bool IsIsoBmff(this VideoContainer container)
        => container is VideoContainer.Mp4 or VideoContainer.Mov or VideoContainer.M4v;


    public static bool TryParseFromPath(string pathOrExtension, out VideoContainer container)
    {
        var ext = Path.GetExtension(pathOrExtension);
        if (String.IsNullOrEmpty(ext))
            ext = pathOrExtension;

        VideoContainer? result = ext.TrimStart('.').ToLowerInvariant() switch
        {
            "mp4" or "m4a" or "3gp" or "3g2" => VideoContainer.Mp4,
            "mov" or "qt" => VideoContainer.Mov,
            "m4v" => VideoContainer.M4v,
            "mkv" => VideoContainer.Mkv,
            "avi" => VideoContainer.Avi,
            "webm" => VideoContainer.WebM,
            "gif" => VideoContainer.Gif,
            _ => null
        };
        container = result ?? default;
        return result != null;
    }


    public static VideoContainer ParseFromPath(string pathOrExtension)
        => TryParseFromPath(pathOrExtension, out var container)
            ? container
            : throw new NotSupportedException($"'{pathOrExtension}' is not a recognised video container");
}
