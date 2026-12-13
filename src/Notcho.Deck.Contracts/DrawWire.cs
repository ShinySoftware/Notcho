using System.Text.Json.Serialization;

namespace Notcho.Deck;

// The Draw page's socket: a paired phone drawing on the computer's screen with the Draw chip's tools, and pointing with
// its laser or spotlight, without the mouse. JSON text frames, "t" first; the phone side is a plain script (draw.js), so
// the names here are the ones it writes. Points are shares of the display, 0 to 1 across and down.

/// <summary>A frame on the draw socket, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="DrawMessages"/>.</param>
/// <param name="Token">The device token, in the first frame (<see cref="DeckSockets.Auth"/>).</param>
/// <param name="Id">A tool's id (<see cref="DrawMessages.Tool"/>) or a display's (<see cref="DrawMessages.Screen"/>).</param>
/// <param name="X">Across the display, 0 to 1.</param>
/// <param name="Y">Down the display, 0 to 1.</param>
/// <param name="Tools">Computer to phone: the tools to pick from.</param>
/// <param name="Screens">Computer to phone: the displays to draw on.</param>
/// <param name="Screen">Computer to phone: the display drawn on now.</param>
/// <param name="Deck">Computer to phone: the slide show's deck while it fills that display, for the slide behind the finger.</param>
/// <param name="Slide">Computer to phone: the slide on screen, with <paramref name="Deck"/>.</param>
/// <param name="Message">Computer to phone: why drawing is refused.</param>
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
    string? Message = null);

/// <summary>A drawing tool as the phone shows it.</summary>
/// <param name="Kind">What it draws: <c>Pen</c>, <c>Arrow</c>, <c>Circle</c>, <c>Rectangle</c>, <c>Spotlight</c>, <c>Magnifier</c> or <c>Laser</c>.</param>
/// <param name="Colour">#RRGGBB.</param>
/// <param name="Width">Its line, or a pointer tool's size, in the display's points.</param>
/// <param name="Lasts">Its drawings stay until cleared, rather than while it's held.</param>
/// <param name="Points">It points (follows the finger) rather than drawing.</param>
public sealed record DrawToolView(string Id, string Name, string Kind, string Colour, double Width, bool Lasts, bool Points);

/// <summary>A display the phone can draw on, with its size in points, so the pad has its shape.</summary>
public sealed record DrawScreenView(string Id, string Name, double Width, double Height);

/// <summary>The kinds of frame on the draw socket.</summary>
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

    /// <summary>Phone to computer: take away everything drawn, as Draw's Clear does.</summary>
    public const string Clear = "clear";
}

public static class DrawRoutes
{
    /// <summary>The draw module's id: the Draw page's.</summary>
    public const string Module = "draw";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DrawFrame))]
public sealed partial class DrawJson : JsonSerializerContext;
