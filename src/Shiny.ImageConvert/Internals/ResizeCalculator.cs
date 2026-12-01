namespace Shiny.ImageConvert.Internals;

/// <param name="CanvasWidth">Output image width</param>
/// <param name="CanvasHeight">Output image height</param>
/// <param name="Source">Region of the (oriented) source to draw</param>
/// <param name="Destination">Where that region lands on the output canvas</param>
readonly record struct ResizePlan(int CanvasWidth, int CanvasHeight, Rect Source, Rect Destination)
{
    public bool IsIdentity(int width, int height)
        => this.CanvasWidth == width
        && this.CanvasHeight == height
        && this.Source == new Rect(0, 0, width, height)
        && this.Destination == this.Source;
}

readonly record struct Rect(float X, float Y, float Width, float Height);


static class ResizeCalculator
{
    public static ResizePlan Calculate(int sourceWidth, int sourceHeight, ImageConvertOptions options)
    {
        var full = new Rect(0, 0, sourceWidth, sourceHeight);
        if (options.Width == null && options.Height == null)
            return new(sourceWidth, sourceHeight, full, full);

        // only one side given - always proportional
        if (options.Width == null || options.Height == null)
        {
            var scale = options.Width != null
                ? (double)options.Width.Value / sourceWidth
                : (double)options.Height!.Value / sourceHeight;

            if (scale > 1 && !options.AllowUpscale)
                scale = 1;

            var w = Round(sourceWidth * scale);
            var h = Round(sourceHeight * scale);
            return new(w, h, full, new Rect(0, 0, w, h));
        }

        var boxW = options.Width.Value;
        var boxH = options.Height.Value;
        var scaleX = (double)boxW / sourceWidth;
        var scaleY = (double)boxH / sourceHeight;

        switch (options.ResizeMode)
        {
            case ResizeMode.Stretch:
                if (!options.AllowUpscale)
                {
                    boxW = Math.Min(boxW, sourceWidth);
                    boxH = Math.Min(boxH, sourceHeight);
                }
                return new(boxW, boxH, full, new Rect(0, 0, boxW, boxH));

            case ResizeMode.Crop:
            {
                var scale = Math.Max(scaleX, scaleY);
                if (scale > 1 && !options.AllowUpscale)
                {
                    // can't grow to cover the box: shrink the box (keeping its aspect ratio) until the source covers it
                    boxW = Round(boxW / scale);
                    boxH = Round(boxH / scale);
                    scale = 1;
                }
                var srcW = boxW / scale;
                var srcH = boxH / scale;
                var src = new Rect((float)((sourceWidth - srcW) / 2), (float)((sourceHeight - srcH) / 2), (float)srcW, (float)srcH);
                return new(boxW, boxH, src, new Rect(0, 0, boxW, boxH));
            }

            case ResizeMode.Pad:
            {
                var scale = Math.Min(scaleX, scaleY);
                if (scale > 1 && !options.AllowUpscale)
                    scale = 1;

                var w = Round(sourceWidth * scale);
                var h = Round(sourceHeight * scale);
                var dest = new Rect((boxW - w) / 2f, (boxH - h) / 2f, w, h);
                return new(boxW, boxH, full, dest);
            }

            default:
            {
                var scale = Math.Min(scaleX, scaleY);
                if (scale > 1 && !options.AllowUpscale)
                    scale = 1;

                var w = Round(sourceWidth * scale);
                var h = Round(sourceHeight * scale);
                return new(w, h, full, new Rect(0, 0, w, h));
            }
        }
    }


    static int Round(double value) => Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));
}
