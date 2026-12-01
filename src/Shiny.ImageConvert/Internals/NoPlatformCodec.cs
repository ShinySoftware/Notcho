namespace Shiny.ImageConvert;

#if !PLATFORM
public partial class ImageConverter
{
    // desktop/server: Skia only
    private static partial Internals.IPlatformImageCodec? CreatePlatformCodec() => null;
}
#endif
