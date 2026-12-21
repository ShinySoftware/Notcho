namespace Notcho.Pixels;

/// <summary>Something that happened on the computer a character might mention.</summary>
enum PixelNews
{
    /// <summary>A timer ran out.</summary>
    Timer,
    NewYear,
    /// <summary>Another song came on.</summary>
    Song,
    BatteryLow,
    PluggedIn,
    /// <summary>A feature turned the closed notch its warning colour (a site that's down).</summary>
    Trouble,
    TroubleOver
}

/// <summary>What the characters say, in the person's language: none of a kind that's turned off. A scene only picks and shows it.</summary>
interface IPixelTalk
{
    /// <summary>What a character might say out of nowhere, at this hour in this scene.</summary>
    IReadOnlyList<string> Chatter(string actor, double hour, PixelTheme theme);

    /// <summary>What it says when it's clicked.</summary>
    IReadOnlyList<string> Hello(string actor);

    /// <summary>What anyone says about something that happened.</summary>
    IReadOnlyList<string> About(PixelNews news);
}

/// <summary>Words in a bubble over a character: laid out once, and gone once they've had time to be read.</summary>
sealed class Speech
{
    /// <summary>The widest the words go, so a bubble fits the narrowest scene with room beside it.</summary>
    public const int MaxTextWidth = 108;
    /// <summary>More lines than this would cover the scene.</summary>
    public const int MaxLines = 3;
    const int Padding = 3;
    const int TailHeight = 3;

    public Speech(string text)
    {
        this.Text = text;
        this.Lines = PixelFont.Wrap(text, MaxTextWidth).Take(MaxLines).ToList();
        this.Width = this.Lines.Max(PixelFont.Width) + 2 * Padding;
        this.Height = this.Lines.Count * PixelFont.LineHeight + 3;
        this.Left = Math.Clamp(2.5 + text.Length * 0.08, 3.5, 8);
    }

    public string Text { get; }

    public IReadOnlyList<string> Lines { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Seconds left of it.</summary>
    public double Left { get; set; }

    /// <summary>Draws it with its tail pointing down at (<paramref name="x"/>, <paramref name="y"/>), kept inside the frame.</summary>
    public void Draw(PixelCanvas canvas, int x, int y)
    {
        var paper = Ink.Of('w');
        var outline = Ink.Of('k');
        var left = Math.Clamp(x - this.Width / 2, 0, Math.Max(0, canvas.Width - this.Width));
        var top = Math.Max(0, y - TailHeight - this.Height);
        // The corners are left out, which rounds it.
        canvas.Fill(left + 1, top, this.Width - 2, this.Height, outline);
        canvas.Fill(left, top + 1, this.Width, this.Height - 2, outline);
        canvas.Fill(left + 1, top + 1, this.Width - 2, this.Height - 2, paper);
        var tail = Math.Clamp(x, left + 4, left + this.Width - 5);
        var under = top + this.Height - 1;
        canvas.Fill(tail - 1, under, 3, 1, paper);
        canvas.Set(tail - 2, under, outline);
        canvas.Set(tail + 2, under, outline);
        canvas.Set(tail - 1, under + 1, outline);
        canvas.Set(tail, under + 1, paper);
        canvas.Set(tail + 1, under + 1, outline);
        canvas.Set(tail, under + 2, outline);
        for (var i = 0; i < this.Lines.Count; i++)
            PixelFont.Draw(canvas, this.Lines[i], left + (this.Width - PixelFont.Width(this.Lines[i])) / 2, top + 1 + i * PixelFont.LineHeight, outline);
    }
}
