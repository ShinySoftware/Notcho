using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The Draw page's hub: a paired phone drawing on the computer's screen with the Draw chip's tools, pointing with its
// laser or spotlight, and magnifying with its loupe, without the mouse. Frames either way, "t" first; the phone's pad is a plain script (draw.js), so the
// names here are the ones it writes. Points are shares of the display, 0 to 1 across and down. A hub, not a socket of its
// own, so a phone that can't open a WebSocket to the computer (iOS with the Deck's certificate not trusted) still draws,
// over the hub's server-sent events.

/// <summary>
/// The Draw page at <c>/api/p/draw</c> (<see cref="DrawRoutes.Module"/>). The phone joins once connected and is told
/// <see cref="Told"/> where it stands (<see cref="DrawMessages.Ready"/> or <see cref="DrawMessages.Denied"/>), then what's on
/// the display drawn on as it changes. It sends its strokes and picks with <see cref="Send"/>, every one, in order, and
/// where its pointer is with <see cref="Point"/>, only the newest; neither waits for an answer.
/// </summary>
[UniversalHubContract]
public interface IDrawHub
{
    /// <summary>Start drawing: the tools, the displays and what's on the one drawn on come at once, as <see cref="Told"/>.</summary>
    Task Join();

    /// <summary>
    /// A frame from the phone that has to arrive (a stroke's down, move and up, a tool or display picked, clear): sent
    /// without waiting for an answer, every one, and run in the order sent.
    /// </summary>
    void Send(DrawFrame frame);

    /// <summary>
    /// Where the phone's pointer is (<see cref="DrawMessages.Point"/>, <see cref="DrawMessages.Magnify"/>) or that it's
    /// gone (<see cref="DrawMessages.Hide"/>): sent without waiting for an answer, and only the newest, so on a slow line
    /// the laser or the loupe jumps to the finger rather than following where it was.
    /// </summary>
    [HubDelivery(HubDelivery.Latest)]
    void Point(DrawFrame frame);

    /// <summary>A frame for the phone.</summary>
    event Action<DrawFrame> Told;
}

/// <summary>A frame on the draw hub, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="DrawMessages"/>.</param>
/// <param name="Token">Unused since the page moved onto a hub (the token travels in the hub's handshake); kept so an older page's frames still read.</param>
/// <param name="Id">A tool's id (<see cref="DrawMessages.Tool"/>) or a display's (<see cref="DrawMessages.Screen"/>).</param>
/// <param name="X">Across the display, 0 to 1.</param>
/// <param name="Y">Down the display, 0 to 1.</param>
/// <param name="Tools">Computer to phone: the tools to pick from.</param>
/// <param name="Screens">Computer to phone: the displays to draw on.</param>
/// <param name="Screen">Computer to phone: the display drawn on now.</param>
/// <param name="Deck">Computer to phone: the slide show's deck while it fills that display, for the slide behind the finger.</param>
/// <param name="Slide">Computer to phone: the slide on screen, with <paramref name="Deck"/>.</param>
/// <param name="Message">Computer to phone: why drawing is refused.</param>
/// <param name="Zoom">Phone to computer, with <see cref="DrawMessages.Magnify"/>: how much the loupe enlarges (2 is twice as big).</param>
/// <param name="Lens">Phone to computer, with <see cref="DrawMessages.Magnify"/>: the loupe's radius, in the display's points.</param>
/// <param name="Magnifier">Computer to phone, with <see cref="DrawMessages.Ready"/>: whether the phone can magnify, and how.</param>
public sealed record DrawFrame(
    string T,
    string? Token = null,
    string? Id = null,
    double X = 0,
    double Y = 0,
    IReadOnlyList<DrawToolView>? Tools = null,
    IReadOnlyList<DrawScreenView>? Screens = null,
    string? Screen = null,
    string? Deck = null,
    int? Slide = null,
    string? Message = null,
    double? Zoom = null,
    double? Lens = null,
    DrawMagnifierView? Magnifier = null)
{
    /// <summary>The most frames the module takes at once: a second's worth of moves and then some.</summary>
    public const int MaxBatch = 256;

    /// <summary>A frame that says where the pointer is, or that it's gone: only the newest of these matters (<see cref="IDrawHub.Point"/>).</summary>
    public bool IsPointer => this.T is DrawMessages.Point or DrawMessages.Hide or DrawMessages.Magnify;
}

/// <summary>A drawing tool as the phone shows it.</summary>
/// <param name="Kind">What it draws: <c>Pen</c>, <c>Arrow</c>, <c>Circle</c>, <c>Rectangle</c>, <c>Spotlight</c>, <c>Magnifier</c> or <c>Laser</c>.</param>
/// <param name="Colour">#RRGGBB.</param>
/// <param name="Width">Its line, or a pointer tool's size, in the display's points.</param>
/// <param name="Lasts">Its drawings stay until cleared, rather than while it's held.</param>
/// <param name="Points">It points (follows the finger) rather than drawing.</param>
public sealed record DrawToolView(string Id, string Name, string Kind, string Colour, double Width, bool Lasts, bool Points);

/// <summary>
/// The magnifier as the phone shows it: whether the computer can magnify (it sees the screen: Screen Recording on a Mac),
/// why not when it can't, the zoom and lens it starts from (the computer's own magnifier tool's, or the defaults) and how
/// far each goes, so the page's controls stop where the computer's loupe does.
/// </summary>
/// <param name="Can">The computer can show the loupe now.</param>
/// <param name="Why">Why it can't, in the computer's words, while <paramref name="Can"/> is false.</param>
/// <param name="Zoom">The zoom it starts from (2 is twice as big), between <paramref name="MinZoom"/> and <paramref name="MaxZoom"/>.</param>
/// <param name="ZoomStep">How far a tap on the page's zoom buttons goes.</param>
/// <param name="Lens">The loupe's radius it starts from, in the display's points, between <paramref name="MinLens"/> and <paramref name="MaxLens"/>.</param>
/// <param name="LensStep">How far a tap on the page's lens buttons goes, in points.</param>
public sealed record DrawMagnifierView(
    bool Can,
    string? Why,
    double Zoom,
    double MinZoom,
    double MaxZoom,
    double ZoomStep,
    double Lens,
    double MinLens,
    double MaxLens,
    double LensStep);

/// <summary>A display the phone can draw on, with its size in points, so the pad has its shape.</summary>
public sealed record DrawScreenView(string Id, string Name, double Width, double Height);

/// <summary>The kinds of frame on the draw hub.</summary>
public static class DrawMessages
{
    /// <summary>Computer to phone: drawing works; with the tools, the displays, and what's on the one drawn on.</summary>
    public const string Ready = "ready";

    /// <summary>Computer to phone: drawing is refused, and why (<see cref="DrawFrame.Message"/>).</summary>
    public const string Denied = "denied";

    /// <summary>Either way: the display drawn on (phone to computer, a pick; computer to phone, what's on it now).</summary>
    public const string Screen = "screen";

    /// <summary>Phone to computer: draw with this tool from now on.</summary>
    public const string Tool = "tool";

    /// <summary>Phone to computer: a finger down, moving and lifted, drawing with the tool.</summary>
    public const string Down = "down";
    public const string Move = "move";
    public const string Up = "up";

    /// <summary>Phone to computer: point with the tool (a finger on the pad, or the phone tilted) at a spot; <see cref="Hide"/> stops.</summary>
    public const string Point = "point";
    public const string Hide = "hide";

    /// <summary>
    /// Phone to computer: the magnifier's loupe at a spot (<see cref="DrawFrame.X"/>, <see cref="DrawFrame.Y"/>), enlarged
    /// by <see cref="DrawFrame.Zoom"/> in a lens of <see cref="DrawFrame.Lens"/>; <see cref="Hide"/> puts it away. Never renamed.
    /// </summary>
    public const string Magnify = "magnify";

    /// <summary>Phone to computer: take away everything drawn, as Draw's Clear does.</summary>
    public const string Clear = "clear";
}

public static class DrawRoutes
{
    /// <summary>The draw module's id: the Draw page's, and its hub's name. Never renamed.</summary>
    public const string Module = "draw";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DrawFrame))]
[JsonSerializable(typeof(DrawFrame[]))]
public sealed partial class DrawJson : JsonSerializerContext;
