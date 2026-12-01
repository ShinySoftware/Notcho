namespace Shiny.MovieConvert;

/// <param name="Container">Detected container, null when unknown</param>
/// <param name="Duration">Running time</param>
/// <param name="Width">Display width (rotation applied)</param>
/// <param name="Height">Display height (rotation applied)</param>
/// <param name="Rotation">Clockwise rotation (0/90/180/270) the player applies to the stored frames</param>
/// <param name="FrameRate">Average frames per second, 0 when unknown</param>
/// <param name="VideoCodec">Codec name, e.g. h264, hevc, vp9</param>
/// <param name="AudioCodec">Codec name, e.g. aac, opus. Null when there is no audio</param>
/// <param name="Bitrate">Overall bitrate in bits per second</param>
/// <param name="AudioChannels">Audio channel count</param>
/// <param name="AudioSampleRate">Audio sample rate in Hz</param>
/// <param name="FileSize">Bytes on disk</param>
public record MovieInfo(
    VideoContainer? Container,
    TimeSpan Duration,
    int Width,
    int Height,
    int Rotation,
    double FrameRate,
    string? VideoCodec,
    string? AudioCodec,
    long? Bitrate,
    int? AudioChannels,
    int? AudioSampleRate,
    long FileSize
)
{
    public bool HasVideo => this.VideoCodec != null;
    public bool HasAudio => this.AudioCodec != null;
}
