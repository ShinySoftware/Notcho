namespace Notcho.Platform;

/// <summary>
/// The drawing the notch's views can't do in plain MAUI on every head: icons, text measuring, hover,
/// and reading pixels out of an image.
/// </summary>
public interface IPlatformUi
{
    /// <summary>
    /// An icon by its SF Symbol name - the app's icon vocabulary on every platform - fitted to a square
    /// of <c>Ui.SymbolBox(size)</c> points. Null when there is nothing for that name. Each result is
    /// cached by the caller, so this can be slow.
    /// </summary>
    /// <param name="multicolor">The symbol's own colours (weather), rather than <paramref name="ink"/>.</param>
    ImageSource? Symbol(string name, double size, Color ink, bool multicolor, bool bold);

    /// <summary>
    /// An icon as <see cref="Symbol"/> draws it, but with every layer at full strength: the symbol's first layer (the
    /// arrow in <c>arrow.down.circle.fill</c>) in <paramref name="ink"/> and the rest (the circle) in
    /// <paramref name="fill"/>. Passing the same colour for both draws the whole symbol flat in it. The closed notch
    /// draws its icons this way, because the default's fainter outer layers turn to murk at its size. A head whose
    /// icons are one layer draws the whole icon in <paramref name="fill"/>.
    /// </summary>
    ImageSource? PaletteSymbol(string name, double size, Color ink, Color fill, bool bold) => this.Symbol(name, size, fill, false, bold);

    /// <summary>
    /// Whether a Border marked with <see cref="Views.Frost"/> is backed by a real blur of what's behind the
    /// window. Without one, frosted glass is just its tint.
    /// </summary>
    bool CanFrost => false;

    /// <summary>
    /// Whether a Border given a <see cref="Views.Frost.LiquidTintProperty"/> is backed by the system's Liquid Glass
    /// (macOS 26 and later). Without it, a Liquid Glass fill is painted black.
    /// </summary>
    bool CanLiquidGlass => false;

    /// <summary>
    /// The person asked the system for less motion (Reduce Motion on a Mac, animations off in Windows): what Notcho moves on
    /// its own (a side pouring out, the panel's rows dripping in) is shown at once instead. Asked each time, as it's changed
    /// in the system's settings while Notcho runs.
    /// </summary>
    bool PrefersReducedMotion => false;

    /// <summary>The width, in points, of <paramref name="text"/> in the system font as the platform draws it.</summary>
    double TextWidth(string text, double fontSize, bool bold);

    /// <summary>Reports the pointer entering and leaving <paramref name="view"/>, for its hover highlight.</summary>
    void TrackHover(View view, Action<bool> changed);

    /// <summary>
    /// Reports the mouse wheel or the trackpad scrolling while the pointer is over <paramref name="view"/>, in notches of a
    /// wheel (a trackpad's points over <see cref="PointerTools.PointsPerNotch"/>), positive forward: the page moving down
    /// or right under it. The scroll is the view's, so nothing behind it scrolls too. For the deck's jog dials; a head
    /// that can't does nothing, and they're dragged instead.
    /// </summary>
    void TrackScroll(View view, Action<double> scrolled) { }

    /// <summary>
    /// Where the pointer is on screen, top to bottom, in points: only the change between two readings means
    /// anything. Null where the head can't say (Wayland keeps the pointer to itself), and drags use the
    /// gesture's own offsets.
    /// </summary>
    double? PointerY() => null;

    /// <summary>
    /// How much of a scrolling list's width its vertical scroll bar covers, in points: none where the bar floats over
    /// the content and fades (a Mac with a trackpad), a bar's width where it's always shown (a Mac with a mouse, or
    /// System Settings saying always). A list keeps its content clear of it, or what's at the end of its rows is
    /// hidden under the bar. Read each time a list is built, since plugging in a mouse changes it.
    /// </summary>
    double ScrollBarRoom => 0;

    /// <summary>
    /// A text box in the panel can be typed in. The notch never takes the keyboard otherwise, so it never takes
    /// focus from the app in front; where this is false, text is typed in the quick entry popup instead.
    /// </summary>
    bool CanTypeInPanel => false;

    /// <summary>
    /// The system's Dictation is off, which its speech recognition won't run without (macOS); null where the head
    /// can't tell or there's no such switch. Read each time it's asked.
    /// </summary>
    bool? IsDictationOff => null;

    /// <summary>The head can open the setting Dictation is turned on in.</summary>
    bool CanOpenDictationSettings => false;

    /// <summary>Opens the setting Dictation is turned on in (System Settings ▸ Keyboard, on a Mac).</summary>
    void OpenDictationSettings()
    {
    }

    /// <summary>
    /// Lets the window holding <paramref name="view"/> take the keyboard while it shows, or stops it. Called when
    /// the text box is loaded and unloaded. <paramref name="lost"/> is called when the window loses the keyboard
    /// (another app was clicked), since a text box isn't always told.
    /// </summary>
    void AllowTyping(View view, bool allow, Action? lost = null)
    {
    }

    /// <summary>
    /// Puts the keyboard in a text box the person didn't click: the panel opened to type in. Its window has to be allowed it
    /// (<see cref="AllowTyping"/>) first. A head where focus is enough does that.
    /// </summary>
    void TakeKeyboard(View textBox) => textBox.Focus();

    /// <summary>
    /// Reports keys pressed while the window holding <paramref name="view"/> has the keyboard (which the notch's has only
    /// after <see cref="AllowTyping"/>), for the teleprompter's keys while reading. Named as
    /// <see cref="IShowWindows.BeginShow"/> names them, with "Shift+" and "Primary+" (⌘ on a Mac, Ctrl on Windows) before
    /// them when held: "Space", "Shift+Left", "Primary+Up", "Escape". <paramref name="key"/> says whether it used the key;
    /// one it didn't goes on as usual. A head that can't does nothing.
    /// </summary>
    void TrackKeys(View view, Func<string, bool> key)
    {
    }

    /// <summary>The head can keep a window out of screen shares and recordings (<see cref="HideFromCapture"/>).</summary>
    bool CanHideFromCapture => false;

    /// <summary>
    /// Keeps the window holding <paramref name="view"/> out of screen shares and recordings, or lets it be seen again:
    /// the teleprompter, which a recording shouldn't show. Only where the system allows (a Mac's recent capture may show
    /// it anyway). A head that can't does nothing.
    /// </summary>
    void HideFromCapture(View view, bool hide)
    {
    }

    /// <summary>
    /// Draws <paramref name="view"/> mirrored left to right, upside down, or both, about its middle: the teleprompter
    /// screen, for a teleprompter's glass. Called again when the view is resized. By default the view's own scale is
    /// turned over; a head whose views don't scale around their centre (AppKit) does it its own way.
    /// </summary>
    void Flip(View view, bool horizontal, bool vertical)
    {
        view.AnchorX = 0.5;
        view.AnchorY = 0.5;
        view.ScaleX = horizontal ? -1 : 1;
        view.ScaleY = vertical ? -1 : 1;
    }

    /// <summary>
    /// An encoded image (PNG/JPEG) shrunk to <paramref name="size"/>×<paramref name="size"/> RGBA pixels,
    /// for picking a colour out of it. Null when it can't be decoded.
    /// </summary>
    byte[]? Pixels(byte[] encoded, int size);

    /// <summary>The file manager's icon for a file, as PNG bytes, or null.</summary>
    byte[]? FileIcon(string path, int size);

    /// <summary>
    /// Shows a camera preview flipped left to right, like a mirror, whichever way the camera says it
    /// faces. Called again after every camera switch. By default the view itself is flipped; a head
    /// whose views don't flip around their centre does it its own way.
    /// </summary>
    void MirrorCamera(View camera)
    {
        camera.AnchorX = 0.5;
        camera.ScaleX = -1;
    }
}
