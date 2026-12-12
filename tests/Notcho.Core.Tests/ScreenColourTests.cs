using System.Globalization;
using Notcho.Platform;

namespace Notcho.Core.Tests;

public class ScreenColourTests
{
    static readonly ScreenColour DodgerBlue = new(30, 144, 255);

    [Theory]
    [InlineData(ColourFormat.Hex, "#1E90FF")]
    [InlineData(ColourFormat.Rgb, "rgb(30, 144, 255)")]
    [InlineData(ColourFormat.Hsl, "hsl(210, 100%, 56%)")]
    [InlineData(ColourFormat.SwiftUI, "Color(red: 0.118, green: 0.565, blue: 1.0)")]
    [InlineData(ColourFormat.Xaml, "#FF1E90FF")]
    [InlineData(ColourFormat.DotNet, "Color.FromArgb(255, 30, 144, 255)")]
    public void Format_WritesTheColourAsEachLanguageReadsIt(ColourFormat format, string expected)
        => Assert.Equal(expected, ColourFormats.Format(DodgerBlue, format));

    [Fact]
    public void Format_IsTheSameInEveryLanguage()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            // French writes 0,118: code never does.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("Color(red: 0.118, green: 0.565, blue: 1.0)", ColourFormats.Format(DodgerBlue, ColourFormat.SwiftUI));
            Assert.Equal("rgb(30, 144, 255)", ColourFormats.Format(DodgerBlue, ColourFormat.Rgb));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(255, 255, 255, 0, 0, 100)]
    [InlineData(255, 0, 0, 0, 100, 50)]
    [InlineData(0, 255, 0, 120, 100, 50)]
    [InlineData(0, 0, 255, 240, 100, 50)]
    [InlineData(255, 0, 128, 330, 100, 50)]
    [InlineData(128, 128, 128, 0, 0, 50)]
    public void Hsl_IsAsCssWritesIt(byte r, byte g, byte b, int h, int s, int l)
        => Assert.Equal((h, s, l), new ScreenColour(r, g, b).Hsl);

    [Fact]
    public void SwiftUI_KeepsADecimalPointOnWholeNumbers()
        => Assert.Equal("Color(red: 0.0, green: 0.0, blue: 1.0)", ColourFormats.Format(new ScreenColour(0, 0, 255), ColourFormat.SwiftUI));

    [Theory]
    [InlineData("#1e90ff", true)]
    [InlineData("1E90FF", true)]
    [InlineData(" #1E90FF ", true)]
    [InlineData("#1E90F", false)]
    [InlineData("#FF1E90FF", false)]
    [InlineData("zzzzzz", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParse_ReadsHexOnly(string? text, bool read)
    {
        Assert.Equal(read, ScreenColour.TryParse(text, out var colour));
        if (read)
            Assert.Equal(DodgerBlue, colour);
    }

    [Theory]
    [InlineData("SwiftUI", ColourFormat.SwiftUI)]
    [InlineData("DotNet", ColourFormat.DotNet)]
    [InlineData("Nope", ColourFormat.Hex)]
    [InlineData("99", ColourFormat.Hex)]
    [InlineData(null, ColourFormat.Hex)]
    public void Parse_FallsBackToHex(string? name, ColourFormat expected) => Assert.Equal(expected, ColourFormats.Parse(name));

    [Fact]
    public void Remember_PutsTheNewestFirstWithoutDuplicates()
    {
        var red = new ScreenColour(255, 0, 0);
        var stored = ColourFormats.Remember("", DodgerBlue);
        Assert.Equal("#1E90FF", stored);
        stored = ColourFormats.Remember(stored, red);
        Assert.Equal("#FF0000,#1E90FF", stored);
        stored = ColourFormats.Remember(stored, DodgerBlue);
        Assert.Equal("#1E90FF,#FF0000", stored);
    }

    [Fact]
    public void Remember_KeepsOnlyTheLatest()
    {
        var stored = "";
        for (byte i = 0; i < 12; i++)
            stored = ColourFormats.Remember(stored, new ScreenColour(i, i, i));
        var kept = ColourFormats.ReadSwatches(stored);
        Assert.Equal(ColourFormats.Kept, kept.Count);
        Assert.Equal(new ScreenColour(11, 11, 11), kept[0]);
        Assert.Equal(new ScreenColour(4, 4, 4), kept[^1]);
    }

    [Fact]
    public void ReadSwatches_DropsWhatItCantRead()
        => Assert.Equal([DodgerBlue, new ScreenColour(0, 0, 0)], ColourFormats.ReadSwatches("#1E90FF, junk,,#000000,#1e90ff"));

    [Theory]
    [InlineData(255, 255, 255, true)]
    [InlineData(255, 214, 10, true)]
    [InlineData(0, 0, 0, false)]
    [InlineData(30, 144, 255, false)]
    public void IsLight_PicksTheInkThatReads(byte r, byte g, byte b, bool light) => Assert.Equal(light, new ScreenColour(r, g, b).IsLight);
}

public class ColourLoupeTests
{
    [Theory]
    [InlineData(10.5, 20.25, 2, 21, 40)]
    [InlineData(10.5, 20.25, 1, 10, 20)]
    [InlineData(10.5, 20.25, 1.5, 15, 30)]
    [InlineData(-1, -1, 2, 0, 0)]
    [InlineData(1512, 982, 2, 3023, 1963)]
    [InlineData(1511.9, 981.9, 2, 3023, 1963)]
    public void Pixel_IsTheOneUnderThePointerAtTheDisplaysScale(double x, double y, double scale, int px, int py)
        => Assert.Equal((px, py), ColourLoupe.Pixel(x, y, scale, 3024, 1964));

    [Fact]
    public void Square_IsCutToThePicture()
    {
        Assert.Equal((44, 44, 57, 57), ColourLoupe.Square(50, 50, 100, 100));
        Assert.Equal((0, 0, 10, 10), ColourLoupe.Square(3, 3, 100, 100));
        Assert.Equal((93, 93, 100, 100), ColourLoupe.Square(99, 99, 100, 100));
    }

    [Fact]
    public void Place_KeepsTheLoupeOnTheDisplay()
    {
        var display = new CaptureRect(0, 0, 1512, 982);
        Assert.Equal((124d, 124d), ColourLoupe.Place(100, 100, 117, 140, display));
        // In the bottom-right corner it goes above and to the left of the pointer.
        Assert.Equal((1359d, 806d), ColourLoupe.Place(1500, 970, 117, 140, display));
    }

    [Fact]
    public void Side_HoldsEveryPixelMagnified() => Assert.Equal((2 * ColourLoupe.Reach + 1) * ColourLoupe.Zoom, ColourLoupe.Side);
}

public class RecognisedTextTests
{
    [Fact]
    public void Join_PutsRunsSideBySideOnOneLineAndLinesInOrder()
    {
        TextRun[] runs =
        [
            new("Second line", 0, 30, 90, 12),
            new("World", 60, 10, 40, 12),
            new("Hello", 0, 11, 50, 12)
        ];
        Assert.Equal("Hello World\nSecond line", RecognisedText.Join(runs));
    }

    [Fact]
    public void Join_KeepsABiggerWordOnItsLine()
    {
        TextRun[] runs =
        [
            new("Total", 0, 10, 40, 12),
            new("£42", 100, 6, 40, 20),
            new("VAT included", 0, 32, 90, 12)
        ];
        Assert.Equal("Total £42\nVAT included", RecognisedText.Join(runs));
    }

    [Fact]
    public void Join_LeavesOutEmptyRuns()
    {
        Assert.Equal("", RecognisedText.Join([]));
        Assert.Equal("Only", RecognisedText.Join([new("  ", 0, 0, 10, 10), new("Only", 0, 20, 10, 10)]));
    }

    [Fact]
    public void FirstLine_IsTheFirstWithAnythingOnIt()
    {
        Assert.Equal("First", RecognisedText.FirstLine("\n  First  \nsecond"));
        Assert.Equal(new string('a', 59) + "…", RecognisedText.FirstLine(new string('a', 70)));
    }
}
