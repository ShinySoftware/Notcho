namespace Notcho.Platform;

/// <summary>What a touch surface is: a trackpad (built in or not) or a Magic Mouse's back.</summary>
public enum TouchPadKind
{
    Trackpad,
    MagicMouse
}

/// <summary>One finger on a pad, where it is in the pad's own unit square: x from the left, y from the bottom, 0 to 1.</summary>
/// <param name="Id">The finger's id, the same from the frame it lands to the one it lifts in.</param>
/// <param name="Size">How big the contact is across, in millimetres: a palm resting on the pad's edge is much bigger than a fingertip.</param>
/// <param name="Touching">It's on the pad; false in the frame it lifts.</param>
public readonly record struct TouchContact(int Id, double X, double Y, double Size, bool Touching);

/// <summary>Every finger on one pad at one moment, as the head reads them.</summary>
/// <param name="Aspect">The pad's width over its height, so a corner can be made square on it.</param>
/// <param name="Time">The pad's own clock, only ever compared with its other frames.</param>
public sealed record TouchFrame(string PadId, TouchPadKind Kind, double Aspect, TimeSpan Time, IReadOnlyList<TouchContact> Contacts);

/// <summary>The modifiers a slide reads as it moves: the fine one, and the one a slide may be kept for.</summary>
[Flags]
public enum TouchModifiers
{
    None = 0,
    /// <summary>⇧⌥ (Shift Alt on Windows) held together: quarter steps.</summary>
    Fine = 1,
    /// <summary>Fn or Control held: what a slide waits for where Settings says so.</summary>
    Gate = 2
}

/// <summary>
/// Every finger on this computer's trackpads (and, where the head can, a Magic Mouse's back), read without taking
/// anything from the system: the frames are handed over on a thread of the head's, and what they come to is
/// <see cref="Notcho.Services.Deck.TouchGestures"/>' to say. macOS reads them through MultitouchSupport, Windows a
/// precision touchpad's contacts through Raw Input; Linux has none.
/// </summary>
public interface ITouchSource
{
    bool IsSupported { get; }

    /// <summary>A Magic Mouse's back can be read here (a Mac's).</summary>
    bool ReadsMagicMouse => false;

    /// <summary>
    /// A tap on the trackpad clicks (the system's Tap to click): a tap in a corner would also click where the pointer is,
    /// so corners are offered only while it's off.
    /// </summary>
    bool TapsClick { get; }

    /// <summary>The modifiers held now.</summary>
    TouchModifiers Modifiers { get; }

    /// <summary>
    /// Hands every frame of every pad to <paramref name="frame"/>, on a thread of the head's, until disposed. Pads plugged
    /// in meanwhile are read too.
    /// </summary>
    IDisposable Watch(Action<TouchFrame> frame);

    /// <summary>
    /// Keeps the pointer where it is while true (a slide is under way), and lets it follow the pad again when false. Never
    /// moves it.
    /// </summary>
    void HoldPointer(bool hold);

    /// <summary>
    /// Keeps scrolls from reaching apps while true (a slide along a Magic Mouse's back, whose finger also scrolls), and
    /// lets them through when false. Nothing where the head can't.
    /// </summary>
    void HoldScroll(bool hold)
    {
    }
}
