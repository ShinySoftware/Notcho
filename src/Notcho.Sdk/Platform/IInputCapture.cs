using Notcho.Deck;

namespace Notcho.Platform;

/// <summary>What kind of input was taken while capturing.</summary>
public enum CapturedKind : byte
{
    /// <summary>The mouse or trackpad moved: <see cref="CapturedInput.X"/> and <see cref="CapturedInput.Y"/> are how far, in points.</summary>
    Move,
    /// <summary>A button went down or up: <see cref="CapturedInput.Button"/> (0 left, 1 right, 2 middle, 3 back, 4 forward).</summary>
    Button,
    /// <summary>A scroll, the way the page moves: by pixels (a trackpad), or by a wheel's notches (<see cref="CapturedInput.Lines"/>).</summary>
    Wheel,
    /// <summary>A key went down (again, when it repeats) or up: <see cref="CapturedInput.Key"/>.</summary>
    Key
}

/// <summary>One thing the keyboard, mouse or trackpad did while captured. Which fields mean anything depends on <see cref="Kind"/>.</summary>
public readonly record struct CapturedInput(CapturedKind Kind, double X = 0, double Y = 0, int Button = 0, bool Down = false, bool Lines = false, InputKey? Key = null)
{
    public static CapturedInput Move(double dx, double dy) => new(CapturedKind.Move, dx, dy);
    public static CapturedInput Click(int button, bool down) => new(CapturedKind.Button, Button: button, Down: down);
    public static CapturedInput Scroll(double dx, double dy, bool lines) => new(CapturedKind.Wheel, dx, dy, Lines: lines);
    public static CapturedInput Press(InputKey key, bool down) => new(CapturedKind.Key, Down: down, Key: key);
}

/// <summary>Where the pointer is, and how far it was pushed to get there (it may not have moved at all, held at an edge).</summary>
public readonly record struct PointerMove(Point At, double Dx, double Dy);

/// <summary>
/// The keyboard, mouse and trackpad taken from the whole computer, for the Keyboard and Mouse feature: while the pointer is
/// on another computer, every key, click, scroll and move is swallowed here and handed on, and this computer's own pointer
/// stays where it is. Also watches where the pointer goes (for the edges) and, on a computer being driven, whether
/// the person at it touches its own keyboard or mouse. One per head that can (macOS: event taps, under Accessibility;
/// Windows: low-level hooks and raw input).
/// </summary>
/// <remarks>
/// The head keeps its own hard limit (<see cref="Start"/>'s, pushed on with <see cref="Extend"/>) on its own thread, as
/// <see cref="IInputBlocker"/> does, so input comes back even if Notcho's main thread stops answering. Events are raised
/// on the head's own thread: a handler is quick, and never waits on the main thread.
/// </remarks>
public interface IInputCapture
{
    /// <summary>This head can capture at all.</summary>
    bool IsSupported { get; }

    /// <summary>The system lets Notcho capture now. Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>
    /// The system is keeping keys from every app now (a password field in front, on a Mac): a capture would get no keys,
    /// so the pointer doesn't cross while it's so.
    /// </summary>
    bool IsSecureInput => false;

    /// <summary>Starts or stops raising <see cref="PointerMoved"/>, taking nothing. False when it can't (not allowed).</summary>
    bool WatchPointer(bool on);

    /// <summary>The pointer moved, or was pushed against an edge, while watched and not capturing. On the head's thread.</summary>
    event Action<PointerMove>? PointerMoved;

    /// <summary>
    /// The stretches of this computer's outer edges another computer is beyond (<see cref="KvmLayout.Barriers"/>), told
    /// again whenever they change. A head that sees every move needs nothing of it; one where the system stops the pointer
    /// at an edge and only then says so (Linux under Wayland, the InputCapture portal's barriers) puts its barriers only
    /// there, so pushing anywhere else (a hot corner, a menu at the top) is left alone.
    /// </summary>
    void WatchEdges(IReadOnlyList<KvmBarrier> edges)
    {
    }

    /// <summary>
    /// The head can start capturing only once the pointer has been pushed over a watched edge (the system activates it):
    /// <see cref="Start"/> is refused at any other time, so Next from home has nothing to start. False where it can start
    /// whenever it's asked.
    /// </summary>
    bool StartsOnlyAtEdges => false;

    /// <summary>
    /// Starts or stops raising <see cref="OwnInput"/>: a key, click or move of the person's own on this computer (input
    /// Notcho itself posted is passed over). For a computer being driven from another. False when it can't.
    /// </summary>
    bool WatchOwnInput(bool on);

    /// <summary>
    /// <see cref="WatchOwnInput(bool)"/> for one of several owners (the KVM's guest, the Assistant driving): the person's
    /// own input is watched while any owner wants it, so one letting go never stops another's watch. False when it can't.
    /// <see cref="WatchOwnInput(bool)"/> is the KVM's own owner.
    /// </summary>
    bool WatchOwnInput(string owner, bool on) => false;

    /// <summary>
    /// The head can watch the person's own input at all (<see cref="WatchOwnInput(string, bool)"/>): false where the system
    /// shows no app another's input (Linux under Wayland).
    /// </summary>
    bool CanWatchOwnInput => false;

    /// <summary>The person at this computer used its own keyboard or mouse, while watched. On the head's thread.</summary>
    event Action? OwnInput;

    /// <summary>Whether capturing now.</summary>
    bool IsCapturing { get; }

    /// <summary>
    /// Starts capturing: from now every key, click, scroll and move is swallowed and raised as <see cref="Captured"/>, and
    /// the pointer stays put, hidden. False when it can't (not allowed, the system refused): nothing is taken then.
    /// </summary>
    /// <param name="limit">However the feature is getting on, the head stops by itself once this has passed without <see cref="Extend"/>.</param>
    bool Start(TimeSpan limit);

    /// <summary>Pushes the limit on to this much from now. From any thread.</summary>
    void Extend(TimeSpan limit);

    /// <summary>
    /// Stops capturing, with the pointer shown again at <paramref name="pointer"/> (this computer's global coordinates) or
    /// where it was. Safe to call when not capturing, and from any thread, the head's own included.
    /// </summary>
    void Stop(Point? pointer = null);

    /// <summary>Something taken while capturing. On the head's thread.</summary>
    event Action<CapturedInput>? Captured;

    /// <summary>The head stopped capturing by itself: its limit passed, or the system took the tap or hook away. On any thread.</summary>
    event EventHandler? Ended;
}
