namespace Notcho.Platform;

/// <summary>
/// What a drag on the screen draws, or for a pointer tool (<see cref="PointerTools.FollowsPointer"/>), what follows the
/// pointer while the tool's on: those draw nothing that stays, and every click goes through to the app below. The ruler
/// takes drags as the drawing tools do, but only measures: it too leaves nothing behind (<see cref="PointerTools.LeavesNothing"/>).
/// </summary>
/// <remarks>Stored by name in each tool, so a kind is never renamed.</remarks>
public enum DrawTool
{
    /// <summary>A straight line from where the drag started, with a head where it ends.</summary>
    Arrow,
    /// <summary>Wherever the pointer goes, freehand.</summary>
    Pen,
    /// <summary>A circle or ellipse stretched out by the drag (Shift keeps it round).</summary>
    Circle,
    /// <summary>A rectangle stretched out by the drag (Shift keeps it square).</summary>
    Rectangle,
    /// <summary>The display the pointer is on dims, except a soft circle around the pointer that follows it.</summary>
    Spotlight,
    /// <summary>A round loupe on the pointer shows what's under it enlarged.</summary>
    Magnifier,
    /// <summary>A bright dot on the pointer, leaving a short trail that fades within half a second.</summary>
    Laser,
    /// <summary>
    /// A line dragged out with tick marks along it and a readout of how long it is in pixels (and points), the box it
    /// spans and its angle (Shift keeps it level or upright; see <see cref="ScreenRuler"/>). Shown until the next drag or
    /// the tool stops, and never kept.
    /// </summary>
    Ruler,
    /// <summary>
    /// A press plays rings closing in on the pointer (on the phone's laser dot while a phone points), so everyone watching
    /// finds it at once; then they're gone (see <see cref="PointerLocate"/>). Never takes the mouse and never held.
    /// </summary>
    Locate,
    /// <summary>Confetti over everything, played once by whatever plays celebrations (<see cref="Notcho.Services.ICelebrationPlayer"/>).</summary>
    Confetti,
    /// <summary>Nachos raining down over everything, played once as confetti is.</summary>
    Nachos,
    /// <summary>Fireworks over everything, played once as confetti is.</summary>
    Fireworks,
    /// <summary>Wherever the pointer goes, freehand as the pen is, but wide and see-through, to mark text without hiding it.</summary>
    Highlighter,
    /// <summary>
    /// A numbered badge at each click, counting up (1, 2, 3) on each display until cleared, for walking through steps; it
    /// follows a drag until let go (see <see cref="DrawMarks"/>).
    /// </summary>
    Steps,
    /// <summary>
    /// A box dragged out over something private, shown pixelated from what's under it as that changes, until it goes as
    /// the tool's keep says (see <see cref="DrawMarks.Blocks"/>). Needs to see the screen, as the magnifier does.
    /// </summary>
    Blur,
    /// <summary>
    /// Words typed first (<see cref="DrawStyle.Text"/>), put on a label in the tool's colour at each click, following the
    /// drag until let go; <see cref="DrawStyle.Width"/> is the text's size.
    /// </summary>
    Text
}

/// <summary>A point on one display, in points from its top-left corner.</summary>
public readonly record struct DrawPoint(double X, double Y);

/// <summary>
/// How what's drawn looks: its colour, and how thick its line is in points (the ruler's too). For a pointer tool <see cref="Width"/> is its
/// one size instead (see <see cref="PointerTools.Size"/>): the spotlight's radius, the magnifier's zoom, the laser's dot.
/// </summary>
public sealed record DrawStyle(Color Colour, double Width)
{
    public const double MinWidth = 2;
    public const double MaxWidth = 16;

    public static readonly DrawStyle Default = new(Color.FromArgb("#FF3B30"), 5);

    /// <summary>The magnifier's lens, its radius in points (<see cref="PointerTools.Lens"/>); nothing else has one.</summary>
    public double Lens { get; init; } = PointerTools.LoupeRadius;

    /// <summary>What the text tool writes, a line at each new line; nothing else has any.</summary>
    public string? Text { get; init; }

    /// <summary>The same style, its width (or a pointer tool's size) and lens kept to what the overlay draws for that tool.</summary>
    public DrawStyle Clamped(DrawTool tool)
    {
        var size = PointerTools.Size(tool);
        return this with { Width = Math.Clamp(this.Width, size.Min, size.Max), Lens = Math.Clamp(this.Lens, PointerTools.Lens.Min, PointerTools.Lens.Max) };
    }
}

/// <summary>
/// One thing drawn on a display. For a pen stroke, every point the pointer passed; for the others, where the drag
/// started and where it ended, already kept square, to 45° or (the ruler) level or upright if Shift was held (see
/// <see cref="DrawGeometry"/>).
/// </summary>
public sealed record DrawShape(DrawTool Tool, DrawStyle Style, IReadOnlyList<DrawPoint> Points);

/// <summary>
/// Drawing on the screen while presenting: a see-through window over every display, above everything (a slide show and
/// full screen apps too), that's left in screen shares so the people watching see what's drawn. While drawing it takes the
/// mouse, and a drag draws the tool's shape; otherwise every click goes through it to the app below and what's drawn just
/// stays on top. It never takes the keyboard or brings Notcho to the front, so the slide show keeps its keys.
/// </summary>
/// <remarks>
/// On macOS and Windows. Linux has none: Wayland lets no app keep a window over the others. A pointer tool
/// (<see cref="PointerTools.FollowsPointer"/>) is started and stopped the same way, but never takes the mouse and leaves
/// nothing behind. The ruler takes the mouse as a drawing tool does, but what it drags out is a measurement shown until
/// the next drag or <see cref="Stop"/>: never kept, never <see cref="Drawn"/>. The same overlay shows keys and clicks too (<see cref="ShowInput"/>), for demos and recordings.
/// </remarks>
public interface IScreenDrawing
{
    /// <summary>
    /// The overlay takes the mouse and drags draw with the tool, or for a pointer tool, the overlay follows the pointer
    /// and lets every click through. While drawing, it switches the tool or style for what's drawn next. Any thread.
    /// </summary>
    void Start(DrawTool tool, DrawStyle style);

    /// <summary>
    /// The mouse goes through again. What was drawn since drawing started goes when <paramref name="discard"/> (a tool that
    /// keeps its drawings only until released), and stays until <see cref="Clear"/> otherwise; what earlier tools kept stays
    /// either way. A pointer tool's spotlight, loupe or dot just goes. Any thread.
    /// </summary>
    void Stop(bool discard);

    /// <summary>Takes away everything drawn. Any thread.</summary>
    void Clear();

    /// <summary>
    /// While on, a ring ripples out from every click on any display, and <see cref="ShowKeys"/> shows its pill; both are
    /// left in screen shares and recordings, which is what they're for. Any thread.
    /// </summary>
    void ShowInput(bool on);

    /// <summary>
    /// Shows a key combination ("⇧ ⌘ 4") in a pill near the bottom of the display the pointer is on, fading once
    /// <see cref="InputEcho.PillLife"/> has passed with no other. Only while <see cref="ShowInput"/> is on. Any thread.
    /// </summary>
    void ShowKeys(string text);

    /// <summary>
    /// From a paired phone (the Deck's Draw page), without the mouse: the shape being drawn now, or null to put it away.
    /// Its points are in the screen's points measured from the primary display's top-left, as <c>ShowDisplay.Frame</c> is,
    /// and it's drawn on the display its first point is on. Nothing takes the mouse, so the app below keeps it. Any thread.
    /// </summary>
    void Sketch(DrawShape? shape);

    /// <summary>
    /// The phone's finger lifted: the shape it was drawing (if it's a shape at all, raising <see cref="Drawn"/>) stays
    /// until cleared when <paramref name="untilCleared"/>, and otherwise until <see cref="LetGoSketches"/>: the phone
    /// holding its tool is what holding the tool's key is at the computer. Any thread.
    /// </summary>
    void EndSketch(bool untilCleared);

    /// <summary>The phone let go of its tool (picked another, or left): what it drew to stay only while held goes. Any thread.</summary>
    void LetGoSketches();

    /// <summary>
    /// From a paired phone: a pointer tool (the laser, the spotlight, the magnifier) at a point measured as for
    /// <see cref="Sketch"/>, without moving the mouse; null puts it away. While it's shown it's drawn in place of the
    /// mouse's. Any thread.
    /// </summary>
    void PointAt(DrawTool? tool, DrawStyle style, DrawPoint at);

    /// <summary>
    /// The magnifier started with <see cref="Start"/> stays where it is (<paramref name="pinned"/>) while the pointer moves
    /// on, still showing what's under it as that changes, or follows the pointer again. Clicks and scrolling go through to
    /// the app below while it's pinned. <see cref="Stop"/> unpins it. Nothing for any other tool. Any thread.
    /// </summary>
    void Pin(bool pinned);

    /// <summary>
    /// Plays the rings that find the pointer once (<see cref="PointerLocate"/>), following it while they play: on the mouse,
    /// or on a paired phone's pointer while one is shown (<see cref="PointAt"/>). Another press starts them again. Nothing
    /// takes the mouse and nothing stays. Any thread.
    /// </summary>
    void Locate(DrawStyle style);

    /// <summary>
    /// Floats an audience's reaction (<paramref name="glyph"/>, an emoji) up the display named, or the main one for null
    /// (<see cref="ReactionFloat"/>), over everything, the slide show included. Nothing takes the mouse and nothing stays.
    /// Any thread.
    /// </summary>
    void React(string glyph, string? displayId);

    /// <summary>
    /// The person scrolled over the magnifier started with <see cref="Start"/> (not a phone's) and it zoomed or its lens
    /// changed size (<see cref="PointerTools.Scrolled"/>): its style now, to be kept on the tool for next time. On any thread.
    /// </summary>
    event EventHandler<DrawStyle>? Restyled;

    /// <summary>A shape was finished. On any thread.</summary>
    event EventHandler? Drawn;

    /// <summary>A right click or Esc while drawing: the person asked to stop. On any thread.</summary>
    event EventHandler? StopRequested;
}
