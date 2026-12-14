using System.Globalization;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using SkiaSharp;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Notcho.Linux;

/// <summary>
/// The GTK head's Border, with what the platform's own leaves out: gradient backgrounds, which go on as a CSS
/// background image, and shapes other than rounded rectangles and ellipses (the curves the open panel's neck flares
/// out on), which the platform fills as a plain square. Those are drawn as a picture of the shape instead.
/// </summary>
sealed class NotchSurfaceHandler : BorderHandler
{
    /// <summary>The shape's picture is drawn this much larger than it shows, so its curve is sharp on HiDPI.</summary>
    const int PictureScale = 4;

    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        // After every property the platform paints its own background again for: the latest one painted wins.
        string[] repainted =
        [
            nameof(IBorderView.Background), nameof(IBorderView.Shape), nameof(IBorderView.Stroke), nameof(IBorderView.StrokeThickness),
            nameof(IBorderView.StrokeDashOffset), nameof(IBorderView.StrokeDashPattern)
        ];
        foreach (var property in repainted)
            Mapper.AppendToMapping(property, (handler, _) => (handler as NotchSurfaceHandler)?.Paint());
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Border, NotchSurfaceHandler>());
        return builder;
    }

    void Paint()
    {
        var css = this.VirtualView switch
        {
            { Shape: Path path, Background: SolidPaint { Color: { } color } } => Css(path, color, this.VirtualView),
            { Background: LinearGradientPaint { GradientStops.Length: > 0 } paint } => Css(paint),
            _ => null
        };
        this.UpdateCss(this.PlatformView, css, "NotchoGradient");
    }

    /// <summary>
    /// The path filled with the colour, over a clear background. Only for a Border with a size of its own, which the
    /// path's coordinates are in; null without one, which leaves the platform's plain fill.
    /// </summary>
    static string? Css(IShape shape, Color color, IView view)
    {
        if (!(view.Width > 0 && view.Height > 0))
            return null;

        using var path = SKPath.ParseSvgPathData(shape.PathForBounds(new Rect(0, 0, view.Width, view.Height)).ToDefinitionString());
        if (path == null)
            return null;

        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Ceiling(view.Width * PictureScale), (int)Math.Ceiling(view.Height * PictureScale), SKColorType.Rgba8888, SKAlphaType.Premul));
        using var fill = new SKPaint { IsAntialias = true, Color = new SKColor((byte)(color.Red * 255), (byte)(color.Green * 255), (byte)(color.Blue * 255), (byte)(color.Alpha * 255)) };
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.Scale(PictureScale);
        surface.Canvas.DrawPath(path, fill);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return $"background-color: transparent; background-image: url(\"data:image/png;base64,{Convert.ToBase64String(png.AsSpan())}\"); background-size: 100% 100%; background-repeat: no-repeat; ";
    }

    static string Css(LinearGradientPaint paint)
    {
        // CSS angles start at the top and turn clockwise: from the start point towards the end point.
        var dx = paint.EndPoint.X - paint.StartPoint.X;
        var dy = paint.EndPoint.Y - paint.StartPoint.Y;
        var angle = Math.Atan2(dx, -dy) * 180 / Math.PI;
        var stops = paint.GradientStops
            .OrderBy(s => s.Offset)
            .Select(s => string.Create(CultureInfo.InvariantCulture, $"rgba({(int)(s.Color.Red * 255)},{(int)(s.Color.Green * 255)},{(int)(s.Color.Blue * 255)},{s.Color.Alpha}) {s.Offset * 100}%"));
        return string.Create(CultureInfo.InvariantCulture, $"background-image: linear-gradient({angle}deg, {string.Join(", ", stops)}); ");
    }
}
