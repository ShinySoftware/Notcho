namespace Notcho.Services;

/// <summary>
/// The camera in a round window floated over every app (the Mirror's), as another feature offers it: On air puts it beside
/// its cards for streams. Only ever from a press; whether it's up is never a setting.
/// </summary>
public interface ICameraBubble
{
    /// <summary>This computer can float a bubble over its apps.</summary>
    bool IsSupported { get; }

    /// <summary>The bubble is up.</summary>
    bool IsOpen { get; }

    /// <summary>How big it is: one of <see cref="CameraBubbleSizes.All"/>.</summary>
    string Size { get; set; }

    /// <summary>Shows the bubble, or puts it away.</summary>
    void Toggle();

    /// <summary>The bubble came or went, or was made another size. On the main thread.</summary>
    event EventHandler? Changed;
}

/// <summary>The bubble's sizes, by name (stored: never renamed), smallest first.</summary>
public static class CameraBubbleSizes
{
    public const string Small = "Small";
    public const string Medium = "Medium";
    public const string Large = "Large";

    public static readonly IReadOnlyList<string> All = [Small, Medium, Large];
}
