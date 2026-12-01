namespace Shiny.ImageConvert;

/// <param name="Format">The detected encoded format</param>
/// <param name="Width">Width in pixels as displayed (after applying the EXIF orientation)</param>
/// <param name="Height">Height in pixels as displayed (after applying the EXIF orientation)</param>
/// <param name="HasAlpha">True when the image has transparency</param>
/// <param name="FrameCount">Number of frames (more than 1 for animated GIF/WebP)</param>
public record ImageInfo(
    ImageFormat Format,
    int Width,
    int Height,
    bool HasAlpha,
    int FrameCount
);
