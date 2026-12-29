namespace Notcho.Services;

/// <summary>On air's sums, with no views or clock, so they're tested: where the lower third goes, how big, and the countdown.</summary>
public static class OnAirRules
{
    /// <summary>The lower third's name and title sizes, in points.</summary>
    public const double NameSize = 30, TitleSize = 18;

    /// <summary>The room round the lower third's words, the accent bar's width and the gap after it, in points.</summary>
    public const double PadAcross = 22, PadDown = 14, Bar = 6, BarGap = 16;

    /// <summary>The longest a lower third gets, as a share of the display's width.</summary>
    public const double MaxWidthShare = 0.6;

    /// <summary>How tall a line is for its text's size.</summary>
    public static double LineHeight(double size) => Math.Ceiling(size * 1.3);

    /// <summary>The most lines the lower third's first line wraps to, for words another feature puts on it (a question).</summary>
    public const int MaxNameLines = 3;

    /// <summary>The room for the words across the widest lower third, inside its padding and past its bar.</summary>
    public static double MaxWordsWidth(Rect area) => area.Width * MaxWidthShare - (PadAcross * 2 + Bar + BarGap + 4);

    /// <summary>
    /// How many lines the first line's words take, wrapped across the widest lower third: one when they fit, else enough
    /// for them with a little over for where the words break, never past <see cref="MaxNameLines"/> (then they're cut).
    /// </summary>
    public static int NameLines(double nameWidth, Rect area)
    {
        var across = MaxWordsWidth(area);
        if (nameWidth <= across || across <= 0)
            return 1;
        return Math.Clamp((int)Math.Ceiling(nameWidth * 1.15 / across), 1, MaxNameLines);
    }

    /// <summary>
    /// The lower third's size for its words' measured widths: the wider line, the bar and the padding; one line high when
    /// there's no title, and <paramref name="nameLines"/> high for a first line that wraps. Never wider than
    /// <see cref="MaxWidthShare"/> of <paramref name="area"/>, where the words are cut or wrap.
    /// </summary>
    public static Size LowerThirdSize(double nameWidth, double titleWidth, bool hasTitle, Rect area, int nameLines = 1)
    {
        var words = Math.Max(nameWidth, hasTitle ? titleWidth : 0);
        var width = Math.Ceiling(PadAcross * 2 + Bar + BarGap + words + 4);
        var height = PadDown * 2 + LineHeight(NameSize) * Math.Clamp(nameLines, 1, MaxNameLines) + (hasTitle ? LineHeight(TitleSize) : 0);
        return new Size(Math.Min(width, area.Width * MaxWidthShare), height);
    }

    /// <summary>The lower third's top left: in from the side picked and up from the bottom by a tenth of the display's height.</summary>
    public static Point LowerThirdPlace(Size size, Rect area, OnAirSide side)
    {
        var across = Math.Round(area.Width * 0.04);
        var up = Math.Round(area.Height * 0.1);
        var x = side == OnAirSide.Left ? area.X + across : area.Right - across - size.Width;
        return new Point(x, area.Bottom - up - size.Height);
    }

    /// <summary>What's left of a countdown at <paramref name="now"/>, never below nothing.</summary>
    public static TimeSpan Left(DateTimeOffset until, DateTimeOffset now) => until > now ? until - now : TimeSpan.Zero;

    /// <summary>A countdown as the card shows it, rounded up to the second so it reads 0:00 only once it's over: "4:59", "12:00".</summary>
    public static string Clock(TimeSpan left)
    {
        var seconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds));
        return $"{seconds / 60}:{seconds % 60:00}";
    }
}
