namespace Notcho.Platform;

/// <summary>
/// The keyboard's own backlight, for a dial (<c>media.keylight</c>): a Mac's through CoreBrightness, a Linux laptop's
/// through UPower. None on Windows, where each maker's keyboard has a tool of its own and the system none.
/// </summary>
public interface IKeyboardLight
{
    /// <summary>This computer has a keyboard whose light can be read and set.</summary>
    bool IsSupported { get; }

    /// <summary>How bright it is, 0 to 1; null when it can't be read now.</summary>
    double? Level { get; }

    /// <summary>Sets it, 0 to 1 (turning the system's own automatic dimming off, as its keys do).</summary>
    void SetLevel(double level);
}
