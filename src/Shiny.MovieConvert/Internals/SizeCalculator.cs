namespace Shiny.MovieConvert.Internals;

static class SizeCalculator
{
    /// <summary>
    /// Output dimensions: fit inside Width x Height keeping the aspect ratio, never upscale unless allowed, round to even.
    /// </summary>
    public static (int Width, int Height) Calculate(int sourceWidth, int sourceHeight, MovieConvertOptions options)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return (Even(options.Width ?? 0), Even(options.Height ?? 0));

        double scale = 1;
        if (options.Width != null && options.Height != null)
            scale = Math.Min((double)options.Width.Value / sourceWidth, (double)options.Height.Value / sourceHeight);
        else if (options.Width != null)
            scale = (double)options.Width.Value / sourceWidth;
        else if (options.Height != null)
            scale = (double)options.Height.Value / sourceHeight;

        if (scale > 1 && !options.AllowUpscale)
            scale = 1;

        return (Even(sourceWidth * scale), Even(sourceHeight * scale));
    }


    static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2, MidpointRounding.AwayFromZero) * 2);


    /// <summary>
    /// Bitrate for a quality preset: bits-per-pixel-per-frame heuristic as used by most hardware encoders.
    /// </summary>
    public static int Bitrate(int width, int height, double frameRate, VideoQuality quality, VideoCodec codec)
    {
        var bpp = quality switch
        {
            VideoQuality.Low => 0.05,
            VideoQuality.High => 0.15,
            VideoQuality.Highest => 0.25,
            _ => 0.09
        };
        // newer codecs need roughly 40% fewer bits for the same quality
        if (codec is VideoCodec.Hevc or VideoCodec.Vp9 or VideoCodec.Av1)
            bpp *= 0.6;

        var fps = frameRate > 0 ? frameRate : 30;
        return (int)Math.Clamp(width * height * fps * bpp, 200_000, 100_000_000);
    }
}
