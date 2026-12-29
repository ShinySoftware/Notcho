using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using Shiny.AiConversation;

namespace Notcho.Screen;

/// <summary>
/// One turn's work on the screen: the last look (its picture's place on the desktop and the controls it listed, which
/// <c>screen_point</c> and <c>screen_mark</c> go by), the highlight round what it's looking at from the first look until
/// the turn ends, and the marks it drew. Kept here, not by a tab or a view, so a rebuild never loses it; Stop on the
/// highlight's pill interrupts the turn. One turn at a time: a look from another turn takes it over.
/// </summary>
/// <remarks>Registered by the chip as itself (Shiny's generator would register it as <see cref="IDisposable"/>).</remarks>
sealed class ScreenTask : IDisposable
{
    /// <summary>How long a ring stays on what's pointed at.</summary>
    public static readonly TimeSpan PointFor = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// How long the marks stay once the turn's done, so the person can read the answer with the mark still beside what
    /// it's about; a new turn's first look takes them away at once.
    /// </summary>
    public static readonly TimeSpan MarksLinger = TimeSpan.FromSeconds(10);

    /// <summary>The colour the highlight and the marks are drawn in: the Assistant's own.</summary>
    public static readonly Color Colour = Ui.Purple;

    readonly IAgentHighlight? highlight;
    readonly IScreenDrawing? drawing;
    readonly TimeProvider time;
    readonly ScreenToolsLocalized l;
    readonly Lock gate = new();
    IAiSession? session;
    string? turnId;
    HighlightTarget? target;
    bool marked;
    ITimer? unpoint;
    ITimer? unmark;

    public ScreenTask(IEnumerable<IAgentHighlight> highlights, IEnumerable<IScreenDrawing> drawings, TimeProvider time, ScreenToolsLocalized l)
    {
        this.highlight = highlights.FirstOrDefault();
        this.drawing = drawings.FirstOrDefault();
        this.time = time;
        this.l = l;
        if (this.highlight != null)
            this.highlight.StopPressed += this.OnStopPressed;
    }

    /// <summary>The last look of this turn; null before the first, and once the turn's done.</summary>
    public ScreenFrame? Frame { get; private set; }

    /// <summary>The controls the last look listed, by their ids.</summary>
    public IReadOnlyList<ScreenElement> Elements { get; private set; } = [];

    /// <summary>There's somewhere to point and mark: Draw's overlay, on macOS and Windows.</summary>
    public bool CanDraw => this.drawing != null;

    /// <summary>
    /// A look was taken in the turn: it's what points and marks go by now, the marks of the look before go, and the
    /// highlight goes round the window looked at (the display, when there's no other app's window), saying so.
    /// </summary>
    public void Looked(string? turnId, IAiSession? session, ScreenFrame frame, IReadOnlyList<ScreenElement> elements)
    {
        lock (this.gate)
        {
            this.turnId = turnId;
            this.session = session;
            this.Frame = frame;
            this.Elements = elements;
            this.ClearMarks();
            this.target = frame.Window is { } window
                ? new HighlightTarget(window.Frame, IsWindow: true)
                : new HighlightTarget(frame.Display.Frame, IsWindow: false);
        }
        this.Show(frame.Window is { } app ? this.l.LookingAtFormat(app.App) : this.l.LookingAtScreen);
    }

    /// <summary>The control a look listed by that id; null when the last look had none of it.</summary>
    public ScreenElement? Element(string id)
        => this.Elements.FirstOrDefault(e => String.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A ring on a point of the desktop for a moment, closing in on it so the eye finds it.</summary>
    public void Point(DrawPoint at)
    {
        if (this.drawing is not { } drawing)
            return;
        this.Show(this.l.Pointing);
        var laser = new DrawStyle(Colour, PointerTools.Size(DrawTool.Laser).Default);
        drawing.PointAt(DrawTool.Laser, laser, at);
        drawing.Locate(new DrawStyle(Colour, 120));
        lock (this.gate)
        {
            this.unpoint?.Dispose();
            this.unpoint = this.time.CreateTimer(_ => this.Unpoint(), null, PointFor, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>A mark on the screen, staying until the next look or a moment after the turn ends.</summary>
    public void Mark(DrawShape shape)
    {
        if (this.drawing is not { } drawing)
            return;
        this.Show(this.l.Marking);
        lock (this.gate)
        {
            this.unmark?.Dispose();
            this.unmark = null;
            this.marked = true;
        }
        drawing.Sketch(shape);
        drawing.EndSketch(untilCleared: false);
    }

    /// <summary>
    /// The turn ended (done, stopped or failed): the highlight goes, the marks a moment later, and nothing of the look
    /// is kept. A turn that isn't the one looking ends nothing.
    /// </summary>
    public void Ended(string turnId)
    {
        lock (this.gate)
        {
            if (this.turnId != turnId)
                return;
            this.turnId = null;
            this.session = null;
            this.Frame = null;
            this.Elements = [];
            this.target = null;
            if (this.marked)
            {
                this.unmark?.Dispose();
                this.unmark = this.time.CreateTimer(_ => this.LetGoMarks(), null, MarksLinger, Timeout.InfiniteTimeSpan);
            }
        }
        this.highlight?.Hide();
    }

    /// <summary>Everything put away at once: presentation mode starting, or the Screen tools switched off.</summary>
    public void Stop()
    {
        var turn = this.turnId;
        this.session?.ActiveTurn?.Interrupt();
        if (turn != null)
            this.Ended(turn);
        this.LetGoMarks();
    }

    void Show(string caption)
    {
        HighlightTarget? target;
        lock (this.gate)
            target = this.target;
        if (target != null)
            this.highlight?.Show(target, HighlightState.Looking, Colour, caption, this.l.Stop);
    }

    void OnStopPressed(object? sender, EventArgs e)
    {
        Usage.Action("assistant.screen.stop");
        this.Stop();
    }

    void Unpoint() => this.drawing?.PointAt(null, DrawStyle.Default, default);

    void LetGoMarks()
    {
        lock (this.gate)
            this.ClearMarks();
    }

    /// <summary>The marks taken away now, if there are any. Under the gate.</summary>
    void ClearMarks()
    {
        this.unmark?.Dispose();
        this.unmark = null;
        if (!this.marked)
            return;
        this.marked = false;
        this.drawing?.LetGoSketches();
    }

    public void Dispose()
    {
        if (this.highlight != null)
            this.highlight.StopPressed -= this.OnStopPressed;
        this.unpoint?.Dispose();
        this.unmark?.Dispose();
    }
}
