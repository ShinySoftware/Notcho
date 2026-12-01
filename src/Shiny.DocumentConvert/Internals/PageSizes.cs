namespace Shiny.DocumentConvert.Internals;

static class PageSizes
{
    /// <summary>Portrait width/height in points.</summary>
    public static (double Width, double Height) Points(PageSize size, PageOrientation orientation)
    {
        var (w, h) = size switch
        {
            PageSize.Letter => (612.0, 792.0),
            PageSize.Legal => (612.0, 1008.0),
            PageSize.A3 => (841.89, 1190.55),
            PageSize.A5 => (419.53, 595.28),
            _ => (595.28, 841.89)
        };
        return orientation == PageOrientation.Landscape ? (h, w) : (w, h);
    }
}
