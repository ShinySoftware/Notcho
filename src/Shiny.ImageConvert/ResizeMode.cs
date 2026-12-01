namespace Shiny.ImageConvert;

/// <summary>
/// How the source is fitted to <see cref="ImageConvertOptions.Width"/> x <see cref="ImageConvertOptions.Height"/>
/// when both are set. With only one dimension set, the other is always derived from the aspect ratio.
/// </summary>
public enum ResizeMode
{
    /// <summary>
    /// Scale to fit inside the box, keeping the aspect ratio. The result can be smaller than the box on one side.
    /// </summary>
    Max,

    /// <summary>
    /// Scale to cover the box, keeping the aspect ratio, then crop the overflow around the centre. The result is exactly the box.
    /// </summary>
    Crop,

    /// <summary>
    /// Scale to fit inside the box, keeping the aspect ratio, then pad with <see cref="ImageConvertOptions.BackgroundColor"/>. The result is exactly the box.
    /// </summary>
    Pad,

    /// <summary>
    /// Scale to exactly the box, ignoring the aspect ratio.
    /// </summary>
    Stretch
}
