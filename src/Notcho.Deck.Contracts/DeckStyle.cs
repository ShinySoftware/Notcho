namespace Notcho.Deck;

/// <summary>
/// The deck's look, in one place, so the notch (MAUI) and the phone (CSS) draw the same keys. Sizes are
/// points on the notch and CSS pixels on the phone, where the grid then scales to fit the screen.
/// </summary>
public static class DeckStyle
{
    /// <summary>A key's edge on the notch.</summary>
    public const double KeySize = 72;

    /// <summary>Between keys, and between the keys and the dials.</summary>
    public const double Gap = 10;

    /// <summary>A key's corner radius, as a share of its edge.</summary>
    public const double CornerRatio = 0.14;

    /// <summary>The icon's size, as a share of the key's edge.</summary>
    public const double IconRatio = 0.5;

    /// <summary>The icon's size when the key also has a label.</summary>
    public const double IconWithLabelRatio = 0.42;

    public const double LabelSize = 11;

    /// <summary>A live value's text height (see <c>KeyView.Value</c>), as a share of the key's edge, when it's short.</summary>
    public const double ValueRatio = 0.3;

    /// <summary>
    /// A live value's text height for its length: "21°" fills the key, "12:45 PM" is drawn smaller so it still fits
    /// across. The phone's CSS uses the same steps.
    /// </summary>
    public static double ValueSize(int length) => length switch
    {
        <= 4 => ValueRatio,
        <= 6 => 0.24,
        _ => 0.18
    };

    /// <summary>A dial tile's height; its width is two keys and the gap between.</summary>
    public const double DialHeight = 72;

    /// <summary>A held key's scale.</summary>
    public const double PressedScale = 0.94;

    /// <summary>How long a state change cross-fades, in milliseconds.</summary>
    public const int StateFadeMs = 150;

    /// <summary>The shortest time a press shows its Pressed face, in milliseconds.</summary>
    public const int MinPressedMs = 160;

    /// <summary>Behind the keys.</summary>
    public const string BezelColor = "#000000";

    /// <summary>An unset key face: near-black, so it reads as a key on the bezel.</summary>
    public const string KeyColor = "#1C1C1E";

    /// <summary>An empty slot: flatter and darker than a key.</summary>
    public const string EmptyColor = "#0D0D0E";

    /// <summary>The thin highlight along a key's top edge.</summary>
    public const string HighlightColor = "#FFFFFF";

    public const double HighlightOpacity = 0.10;

    /// <summary>A dial's slider, unless the dial sets its own.</summary>
    public const string DefaultTrackColor = "#0A84FF";

    /// <summary>A key that ran and failed.</summary>
    public const string FailureColor = "#FF453A";

    /// <summary>A key that ran.</summary>
    public const string SuccessColor = "#30D158";

    public const string LabelColor = "#FFFFFF";

    /// <summary>The preset colours offered for icons and backgrounds.</summary>
    public static readonly IReadOnlyList<string> Swatches =
    [
        "#FFFFFF", "#8E8E93", "#1C1C1E", "#000000",
        "#FF453A", "#FF9F0A", "#FFD60A", "#30D158",
        "#64D2FF", "#0A84FF", "#5E5CE6", "#BF5AF2",
        "#FF375F", "#AC8E68"
    ];
}
