namespace Shiny.MovieConvert;

#if !PLATFORM
public partial class MovieConverter
{
    // desktop/server: ffmpeg only
    private static partial Internals.IMovieEngine? CreatePlatformEngine() => null;
}
#endif
