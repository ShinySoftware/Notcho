using System.Collections.Concurrent;
using PeachPDF;

namespace Shiny.DocumentConvert;

/// <summary>
/// Fonts for PDF output. PeachPDF discovers installed system fonts on its own; add font files here to control the look,
/// or where system fonts can't be read as files (iOS).
/// </summary>
public static class PdfFonts
{
    static readonly ConcurrentQueue<byte[]> Fonts = new();
    static readonly ConcurrentDictionary<string, string> Mappings = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// Adds a TrueType / OpenType / WOFF font. Its family name is read from the font itself; add one file per style
    /// (regular, bold, italic...).
    /// </summary>
    public static void Add(byte[] fontData)
    {
        ArgumentNullException.ThrowIfNull(fontData);
        Fonts.Enqueue(fontData);
    }


    /// <summary>
    /// Uses <paramref name="toFamily"/> whenever <paramref name="fromFamily"/> is requested
    /// (e.g. map "Arial" to a bundled "Roboto").
    /// </summary>
    public static void MapFamily(string fromFamily, string toFamily)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromFamily);
        ArgumentException.ThrowIfNullOrWhiteSpace(toFamily);
        Mappings[fromFamily] = toFamily;
    }


    internal static async Task Apply(PdfGenerator generator)
    {
        foreach (var font in Fonts)
        {
            using var ms = new MemoryStream(font, false);
            await generator.AddFontFromStream(ms).ConfigureAwait(false);
        }
        foreach (var (from, to) in Mappings)
            generator.AddFontFamilyMapping(from, to);
    }
}
