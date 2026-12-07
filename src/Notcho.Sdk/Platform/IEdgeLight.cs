namespace Notcho.Platform;

/// <summary>How the edge light looks.</summary>
/// <param name="Brightness">0.1 to 1: how strong the glow is.</param>
/// <param name="Warmth">0 to 1: from a cool daylight white to a warm candle white.</param>
/// <param name="Width">How far the glow reaches in from the edges, in points: 40 to 160.</param>
/// <param name="AllDisplays">Every display, rather than only the main one (the one with the menu bar or taskbar).</param>
public sealed record EdgeLightLook(double Brightness, double Warmth, double Width, bool AllDisplays)
{
    public const double MinBrightness = 0.1;
    public const double MinWidth = 40;
    public const double MaxWidth = 160;

    public static readonly EdgeLightLook Default = new(0.8, 0.35, 80, false);

    /// <summary>The glow's colour at its brightest, as red, green and blue from 0 to 1: a lerp from cool to warm white.</summary>
    public (double Red, double Green, double Blue) Colour
    {
        get
        {
            var w = Math.Clamp(this.Warmth, 0, 1);
            return (Lerp(220, 255, w) / 255, Lerp(235, 214, w) / 255, Lerp(255, 170, w) / 255);
        }
    }

    /// <summary>The same look, kept to what the overlay can draw.</summary>
    public EdgeLightLook Clamped() => this with
    {
        Brightness = Math.Clamp(this.Brightness, MinBrightness, 1),
        Warmth = Math.Clamp(this.Warmth, 0, 1),
        Width = Math.Clamp(this.Width, MinWidth, MaxWidth)
    };

    static double Lerp(double from, double to, double t) => from + (to - from) * t;
}

/// <summary>
/// Notcho's own edge light: a soft white glow around the edges of the screen that lights a face for a video call or a
/// talk on camera, the way a ring light does, lit only by presentation mode. Over everything (full screen apps too),
/// never focused, every click going through it, and asking to be left out of screen captures and shares (Windows
/// honours that; recent macOS lets ScreenCaptureKit see it anyway). On macOS, Windows, and Linux under X11; none under
/// Wayland, which lets no app keep a click-through window over the others.
/// </summary>
/// <remarks>
/// On a Mac with an Edge Light of its own (<see cref="ISystemEdgeLight"/>), this one steps aside while the Mac's is showing.
/// </remarks>
public interface IEdgeLight
{
    /// <summary>Shows the light, or changes how it looks while it's showing. Any thread.</summary>
    void Show(EdgeLightLook look);

    /// <summary>Takes the light away. Any thread.</summary>
    void Hide();
}
