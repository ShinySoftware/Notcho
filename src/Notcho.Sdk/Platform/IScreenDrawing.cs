namespace Notcho.Platform;

/// <summary>What a drag on the screen draws.</summary>
public enum DrawTool
{
    /// <summary>A straight line from where the drag started, with a head where it ends.</summary>
    Arrow,
    /// <summary>Wherever the pointer goes, freehand.</summary>
    Pen,
    /// <summary>A circle or ellipse stretched out by the drag (Shift keeps it round).</summary>
    Circle,
    /// <summary>A rectangle stretched out by the drag (Shift keeps it square).</summary>
    Rectangle
}

/// <summary>A point on one display, in points from its top-left corner.</summary>
public readonly record struct DrawPoint(double X, double Y);

/// <summary>How what's drawn looks: its colour, and how thick its line is in points.</summary>
public sealed record DrawStyle(Color Colour, double Width)
{
    public const double MinWidth = 2;
    public const double MaxWidth = 16;

    public static readonly DrawStyle Default = new(Color.FromArgb("#FF3B30"), 5);

    /// <summary>The same style, its width kept to what the overlay draws.</summary>
    public DrawStyle Clamped() => this with { Width = Math.Clamp(this.Width, MinWidth, MaxWidth) };
}

/// <summary>
/// One thing drawn on a display. For a pen stroke, every point the pointer passed; for the others, where the drag
/// started and where it ended, already kept square or to 45° if Shift was held (see <see cref="DrawGeometry"/>).
/// </summary>
public sealed record DrawShape(DrawTool Tool, DrawStyle Style, IReadOnlyList<DrawPoint> Points);

/// <summary>
/// Drawing on the screen while presenting: a see-through window over every display, above everything (a slide show and
/// full screen apps too), that's left in screen shares so the people watching see what's drawn. While drawing it takes the
/// mouse, and a drag draws the tool's shape; otherwise every click goes through it to the app below and what's drawn just
/// stays on top. It never takes the keyboard or brings Notcho to the front, so the slide show keeps its keys.
/// </summary>
/// <remarks>
/// On macOS and Windows. Linux has none: Wayland lets no app keep a window over the others.
/// </remarks>
public interface IScreenDrawing
{
    /// <summary>
    /// The overlay takes the mouse and drags draw with the tool. While drawing, it switches the tool or style for what's drawn
    /// next. Any thread.
    /// </summary>
    void Start(DrawTool tool, DrawStyle style);

    /// <summary>
    /// The mouse goes through again. What was drawn since drawing started goes when <paramref name="discard"/> (a tool that
    /// keeps its drawings only until released), and stays until <see cref="Clear"/> otherwise; what earlier tools kept stays
    /// either way. Any thread.
    /// </summary>
    void Stop(bool discard);

    /// <summary>Takes away everything drawn. Any thread.</summary>
    void Clear();

    /// <summary>A shape was finished. On any thread.</summary>
    event EventHandler? Drawn;

    /// <summary>A right click or Esc while drawing: the person asked to stop. On any thread.</summary>
    event EventHandler? StopRequested;
}
