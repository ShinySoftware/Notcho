namespace Notcho.Platform;

/// <summary>Where live captions sit on their display: a row and a column of nine places. Stored by name, never renamed.</summary>
public enum CaptionPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    MiddleCenter,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

/// <summary>
/// The fonts live captions offer: a few that read well from the back of a room and that every Mac and Windows computer has,
/// so a style synced from one computer looks the same on another. Stored by name, never renamed.
/// </summary>
public enum CaptionFont
{
    /// <summary>The system's own interface font (San Francisco on a Mac, Segoe UI on Windows).</summary>
    System,
    Verdana,
    Georgia,
    Trebuchet
}

/// <summary>A display captions can go on.</summary>
/// <param name="Id">Spelt as the notch and the slide show spell a display's id, so it can be remembered.</param>
public sealed record CaptionDisplay(string Id, string Name, bool IsPrimary);

/// <summary>
/// How live captions look, everything the overlay draws them with: the font, its size in points, the colours (ARGB, the
/// background's alpha its opacity, 0 for none), where they sit and how many lines show at most.
/// </summary>
public sealed record CaptionStyle(
    CaptionFont Font,
    bool Bold,
    double Size,
    uint Text,
    uint Background,
    CaptionPosition Position,
    double Margin,
    int MaxLines)
{
    /// <summary>How much of the display's width the words may take before they wrap.</summary>
    public const double WidthShare = 0.8;

    /// <summary>The space round the words inside their background, in points: a share of the text size.</summary>
    public double Padding => Math.Round(this.Size * 0.35);

    /// <summary>The corners of the background, in points.</summary>
    public double CornerRadius => Math.Round(this.Size * 0.25);

    /// <summary>A background is drawn behind the words: without one they're drawn with a shadow to stand out.</summary>
    public bool HasBackground => this.Background >> 24 != 0;

    /// <summary>The font family's name as both systems know it; null for the system's own.</summary>
    public string? FamilyName => FamilyOf(this.Font);

    /// <summary>The font family's name as both systems know it; null for the system's own.</summary>
    public static string? FamilyOf(CaptionFont font) => font switch
    {
        CaptionFont.Verdana => "Verdana",
        CaptionFont.Georgia => "Georgia",
        CaptionFont.Trebuchet => "Trebuchet MS",
        _ => null
    };
}

/// <summary>
/// Live captions over everything on one display, for the people in the room who can't hear the presenter: the words as
/// they're said, the newest at the bottom, older lines moving up and off. It never takes the mouse or the keyboard, sits
/// above a slide show's audience window, and shows in shares and recordings (captions are meant to be seen). One per head
/// that can show it; a chip takes <c>IEnumerable&lt;ICaptionOverlay&gt;</c> and goes without where there's none (Linux).
/// </summary>
public interface ICaptionOverlay
{
    /// <summary>It can be shown on this computer now.</summary>
    bool IsSupported { get; }

    /// <summary>The connected displays, the main one first. Read on the main thread.</summary>
    IReadOnlyList<CaptionDisplay> Displays { get; }

    /// <summary>
    /// Puts the overlay up (or lays it out again) with a style, on a display by <see cref="CaptionDisplay.Id"/>; the main
    /// display when that's null or not connected. It's laid out again by itself when displays come and go.
    /// </summary>
    void Show(CaptionStyle style, string? displayId);

    /// <summary>
    /// The words to show: the phrases already said, oldest first, and the one being said now (empty when none), which
    /// follows on from them and changes in place. Wrapped and trimmed to the style's lines by <see cref="CaptionLayout"/>.
    /// </summary>
    void Update(IReadOnlyList<string> phrases, string partial);

    /// <summary>Takes the overlay away.</summary>
    void Hide();
}
