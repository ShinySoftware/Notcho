using Microsoft.Maui.Controls.Shapes;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Notcho.Views;

/// <summary>Where a <see cref="Flare"/> is, beside the two edges it curves between.</summary>
enum FlareCorner
{
    /// <summary>Left of the notch, standing on what hangs from it.</summary>
    OnLeft,
    OnRight,
    /// <summary>Left of what hangs from the notch, under the notch.</summary>
    UnderLeft,
    UnderRight
}

/// <summary>
/// The concave curve where the notch meets what hangs from it: the corner between the two filled, less a quarter circle.
/// A Border cut to the curve rather than a Path, so frosted glass can blur behind it like the rest.
/// </summary>
static class Flare
{
    public static Border Make(FlareCorner corner, double radius)
    {
        var flare = new Border
        {
            StrokeThickness = 0,
            HorizontalOptions = corner is FlareCorner.OnLeft or FlareCorner.UnderLeft ? LayoutOptions.Start : LayoutOptions.End,
            VerticalOptions = corner is FlareCorner.OnLeft or FlareCorner.OnRight ? LayoutOptions.End : LayoutOptions.Start,
            InputTransparent = true
        };
        Size(flare, corner, radius);
        return flare;
    }

    /// <summary>Cuts it again at another radius; none hides it.</summary>
    public static void Size(Border flare, FlareCorner corner, double radius)
    {
        flare.IsVisible = radius > 0;
        if (radius <= 0)
            return;
        var r = radius.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var curve = corner switch
        {
            FlareCorner.OnLeft => $"M {r},0 L {r},{r} L 0,{r} A {r},{r} 0 0 0 {r},0 Z",
            FlareCorner.OnRight => $"M 0,0 A {r},{r} 0 0 0 {r},{r} L 0,{r} Z",
            FlareCorner.UnderLeft => $"M 0,0 L {r},0 L {r},{r} A {r},{r} 0 0 0 0,0 Z",
            _ => $"M {r},0 L 0,0 L 0,{r} A {r},{r} 0 0 1 {r},0 Z"
        };
        flare.StrokeShape = new Path((Geometry)new PathGeometryConverter().ConvertFromInvariantString(curve)!);
        flare.WidthRequest = radius;
        flare.HeightRequest = radius;
        Ui.Paint(flare, Ui.OpenFill.TopOnly());
    }
}
