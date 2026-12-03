namespace Notcho.Deck.Server;

/// <summary>Whether a phone may move the pointer and type right now, and if not, why.</summary>
public enum InputAccess
{
    Allowed,
    /// <summary>Mouse and keyboard are turned off on the computer.</summary>
    Off,
    /// <summary>This phone hasn't been given mouse and keyboard.</summary>
    NotAllowed,
    /// <summary>The system hasn't allowed Notcho to control the computer (Accessibility, on a Mac).</summary>
    NeedsPermission,
    /// <summary>This computer can't be driven this way.</summary>
    Unsupported
}

/// <summary>Something a phone sent on the input socket, checked and clamped.</summary>
public abstract record InputCommand
{
    public sealed record Move(double Dx, double Dy) : InputCommand;

    /// <param name="Which">0 left, 1 right.</param>
    public sealed record Button(int Which, bool Down) : InputCommand;

    public sealed record Wheel(double Dx, double Dy) : InputCommand;

    /// <summary>A key pressed and let go, with its modifiers held around it.</summary>
    public sealed record Key(InputKey Target, IReadOnlyList<string> Modifiers) : InputCommand;

    public sealed record Text(string Value) : InputCommand;
}

/// <summary>
/// The computer's side of mouse and keyboard: who may drive it, and doing what they send. Its calls come on
/// the sockets' threads, one socket at a time each.
/// </summary>
public interface IDeckInput
{
    InputAccess Access(string deviceId);

    /// <summary>What the computer is, for the phone's keyboard strip: <c>mac</c>, <c>windows</c> or <c>linux</c>.</summary>
    string System { get; }

    /// <summary>A sentence for a refusal, saying what to do on the computer.</summary>
    string Explain(InputAccess access);

    void Apply(string deviceId, InputCommand command);

    /// <summary>Something <see cref="Access"/> depends on changed. May be raised on any thread.</summary>
    event EventHandler? AccessChanged;
}

/// <summary>
/// The mouse buttons one socket holds down, so they can be let go however the socket ends. A phone that drops
/// mid-drag must not leave the computer's button pressed for whoever is sitting at it.
/// </summary>
public sealed class InputLatch
{
    readonly HashSet<int> held = [];

    /// <summary>Notes what a command holds or lets go. Returns false for one that changes nothing (a second down).</summary>
    public bool Track(InputCommand command)
    {
        if (command is not InputCommand.Button button)
            return true;
        return button.Down ? this.held.Add(button.Which) : this.held.Remove(button.Which);
    }

    /// <summary>The ups for everything still held, which are then forgotten.</summary>
    public IReadOnlyList<InputCommand> Release()
    {
        var ups = this.held.Order().Select(b => (InputCommand)new InputCommand.Button(b, false)).ToList();
        this.held.Clear();
        return ups;
    }
}

/// <summary>
/// The click count a button press carries: macOS only sees a double-click when the second down says it's the
/// second. The same button again soon enough, with the pointer not having wandered, counts up.
/// </summary>
public sealed class ClickCounter
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    /// <summary>How far, in pixels, the pointer may move between clicks that still count together.</summary>
    public const double Reach = 6;

    int button = -1;
    long lastDown = long.MinValue / 2;
    double travelled;
    int count;

    /// <summary>The pointer moved: far enough, and the next press starts over.</summary>
    public void Moved(double dx, double dy) => this.travelled += Math.Sqrt(dx * dx + dy * dy);

    /// <summary>The count for a press (1, 2, 3...), at <paramref name="milliseconds"/> on any steady clock.</summary>
    public int Down(int which, long milliseconds)
    {
        var again = which == this.button && milliseconds - this.lastDown <= Interval.TotalMilliseconds && this.travelled <= Reach;
        this.count = again ? this.count + 1 : 1;
        this.button = which;
        this.lastDown = milliseconds;
        this.travelled = 0;
        return this.count;
    }

    /// <summary>The count the matching up carries: the same as its down.</summary>
    public int Up(int which) => which == this.button ? Math.Max(1, this.count) : 1;
}

/// <summary>
/// Whether a WebSocket upgrade came from a page this computer served. A browser applies no CORS to an
/// upgrade, so without this any page open in the phone's browser could open the socket. A browser always
/// sends <c>Origin</c> on an upgrade and a page can't forge it, so a missing one is refused too.
/// </summary>
public static class InputOrigin
{
    public static bool IsSameOrigin(string? origin, string? host)
    {
        if (String.IsNullOrWhiteSpace(origin) || String.IsNullOrWhiteSpace(host))
            return false;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        // Authority leaves out a scheme's default port, and so does a browser's Host header.
        return String.Equals(uri.Authority, host.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Turns a frame from the phone into a command, or nothing for one that isn't valid.</summary>
public static class InputParser
{
    /// <summary>The furthest one frame may move or scroll, in pixels.</summary>
    public const double MaxDelta = 4000;

    public const int MaxText = 256;

    public static InputCommand? Parse(InputFrame frame)
    {
        switch (frame.T)
        {
            case InputMessages.Move when Finite(frame):
                return new InputCommand.Move(Clamp(frame.Dx), Clamp(frame.Dy));
            case InputMessages.Wheel when Finite(frame):
                return new InputCommand.Wheel(Clamp(frame.Dx), Clamp(frame.Dy));
            case InputMessages.Button when frame.B is 0 or 1:
                return new InputCommand.Button(frame.B, frame.Down);
            case InputMessages.Key when InputKeys.Find(frame.Code) is { } key:
                var mods = InputModifiers.All.Where(m => frame.Mods?.Contains(m) == true).ToList();
                return new InputCommand.Key(key, mods);
            case InputMessages.Text when !String.IsNullOrEmpty(frame.S):
                var text = new string(frame.S.Where(c => !Char.IsControl(c) || c is '\n' or '\t').ToArray());
                if (text.Length > MaxText)
                    text = text[..MaxText];
                return text.Length == 0 ? null : new InputCommand.Text(text);
            default:
                return null;
        }
    }

    static bool Finite(InputFrame frame) => Double.IsFinite(frame.Dx) && Double.IsFinite(frame.Dy);

    static double Clamp(double value) => Math.Clamp(value, -MaxDelta, MaxDelta);

    public static string Denial(InputAccess access) => access switch
    {
        InputAccess.Off => InputDenials.Off,
        InputAccess.NotAllowed => InputDenials.NotAllowed,
        InputAccess.NeedsPermission => InputDenials.NeedsPermission,
        _ => InputDenials.Unsupported
    };
}
