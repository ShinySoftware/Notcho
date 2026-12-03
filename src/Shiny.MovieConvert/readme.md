# Shiny.MovieConvert

Convert between MP4, MOV, M4V, MKV, AVI, WebM and animated GIF; change resolution, bitrate/quality, frame rate and codec; trim; and read/write movie metadata.

```csharp
services.AddMovieConvert(ffmpeg => ffmpeg.Preset = "fast");

// IMovieConverter converter
var info = await converter.ConvertAsync("clip.mov", "clip.mp4", new MovieConvertOptions
{
    Width = 1280,                    // fit, aspect kept, never upscaled
    Quality = VideoQuality.Medium,   // or VideoBitrate = 2_000_000
    VideoCodec = VideoCodec.Hevc,
    FrameRate = 30
}, new Progress<double>(p => Console.WriteLine($"{p:P0}")));

var tags = await converter.GetMetadataAsync("clip.mp4");               // title, date, location, make/model...
await converter.WriteMetadataAsync("clip.mp4", "clip.mp4", new MovieMetadata { Title = "Holiday", RemoveLocation = true });
```

| Platform | Engine | Input | Output |
|---|---|---|---|
| iOS, Mac Catalyst | AVFoundation (hardware H.264/HEVC + AAC) | MP4, MOV, M4V | MP4, MOV, M4V |
| macOS | AVFoundation, then ffmpeg if installed | all (with ffmpeg) | all (with ffmpeg) |
| Android | Media3 Transformer (hardware H.264/HEVC + AAC) | MP4, MOV, MKV, WebM | MP4 |
| Windows / Linux | ffmpeg (installed separately) | all | all |

Animated GIFs count as a container (`VideoContainer.Gif`): a movie can be made into one, one into a smaller GIF (a lower `FrameRate`, a smaller size) and one into a movie. On macOS ImageIO does it; elsewhere ffmpeg, which makes a palette for each clip. A GIF made from a movie without a `FrameRate` gets `MovieConvertOptions.DefaultGifFrameRate` (15).

MP4/MOV/M4V info and metadata are handled in managed code on every platform - tags are rewritten in place without re-encoding. ffmpeg is looked up from `FfmpegOptions.FfmpegPath`, `FFMPEG_PATH`, the `PATH` and common install folders.
