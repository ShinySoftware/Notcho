using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Whether a push against an edge crosses, as <see cref="KvmCross"/> says: fed every push the edge watch sees, with how
/// far out it pushed (points) and when (milliseconds on a steady clock). Pushes no more than a moment apart on the same
/// edge are one push; a pause, or another edge, starts the next.
/// </summary>
public sealed class KvmPush(Func<KvmCross> when)
{
    /// <summary>Pushes closer together than this are one push.</summary>
    public const long Gap = 150;

    /// <summary>How far a short push goes on against the edge, in points.</summary>
    public const double Distance = 40;

    /// <summary>How soon the second of two pushes has to start after the first ends.</summary>
    public const long Twice = 700;

    /// <summary>The push going on: its edge, when it was last fed, and how far it's gone.</summary>
    (KvmEdge Edge, long Last, double Distance)? push;
    /// <summary>The push before it, for Twice: its edge and when it ended.</summary>
    (KvmEdge Edge, long Ended)? before;

    /// <summary>A push: true when it crosses (and the next starts over).</summary>
    public bool Pushed(KvmEdge at, double outward, long milliseconds)
    {
        var mode = when();
        if (this.push is { } going && going.Edge == at && milliseconds - going.Last <= Gap)
        {
            this.push = (at, milliseconds, going.Distance + Math.Abs(outward));
            return this.Crossed(mode == KvmCross.Push && this.push.Value.Distance >= Distance);
        }

        // A new push: the second, if the one before it was on this edge and ended just now.
        if (this.push is { } ended)
            this.before = (ended.Edge, ended.Last);
        this.push = (at, milliseconds, Math.Abs(outward));
        var second = this.before is { } first && first.Edge == at && milliseconds - first.Ended <= Twice;
        return this.Crossed(mode switch
        {
            KvmCross.Straight => true,
            KvmCross.Twice => second,
            _ => Math.Abs(outward) >= Distance
        });
    }

    bool Crossed(bool crossed)
    {
        if (crossed)
            this.Reset();
        return crossed;
    }

    public void Reset()
    {
        this.push = null;
        this.before = null;
    }
}

/// <summary>What a key does on its way to another computer: one of the feature's own shortcuts, or a key to hand on.</summary>
public enum KvmKeyAction
{
    /// <summary>Handed on (perhaps swapped).</summary>
    Send,
    /// <summary>The shortcut home: the pointer comes back.</summary>
    Home,
    /// <summary>The shortcut to the next computer along.</summary>
    Next,
    /// <summary>The shortcut that keeps the pointer on one computer.</summary>
    Lock
}

/// <summary>
/// The keys on their way from home to a guest: the modifiers held (left and right apart), the feature's own shortcuts
/// caught before anything is sent, and ⌘ swapped with Ctrl for a computer that wants it. Used on the capture's thread,
/// one key at a time.
/// </summary>
public sealed class KvmKeys
{
    readonly HashSet<string> held = [];

    /// <summary>The modifiers held now, by DOM code.</summary>
    public IReadOnlyCollection<string> Held => this.held;

    /// <summary>
    /// A key went down or up at home: which of the shortcuts it completes, if any (its down only; the shortcut's own key
    /// is then never sent, so the guest doesn't see half of it), else Send.
    /// </summary>
    public KvmKeyAction Pressed(InputKey key, bool down, string homeKey, string nextKey, string lockKey)
    {
        if (InputKeys.ModifierOf(key.Code) != null)
        {
            if (down)
                this.held.Add(key.Code);
            else
                this.held.Remove(key.Code);
            return KvmKeyAction.Send;
        }
        if (!down || ShortcutOf(this.held, key) is not { } stroke)
            return KvmKeyAction.Send;
        var written = KeyShortcuts.Format(stroke);
        return written == KeyShortcuts.Normalise(homeKey) ? KvmKeyAction.Home
            : written == KeyShortcuts.Normalise(nextKey) ? KvmKeyAction.Next
            : written == KeyShortcuts.Normalise(lockKey) ? KvmKeyAction.Lock
            : KvmKeyAction.Send;
    }

    public void Clear() => this.held.Clear();

    /// <summary>A key with the modifiers held, as a shortcut is written; null for a key no shortcut can be made with.</summary>
    public static KeyStroke? ShortcutOf(IEnumerable<string> heldModifiers, InputKey key)
    {
        var name = NameOf(key.Code);
        if (name == null)
            return null;
        var modifiers = heldModifiers.Select(InputKeys.ModifierOf).Aggregate(KeyStrokeModifiers.None, (all, m) => all | m switch
        {
            InputModifiers.Control => KeyStrokeModifiers.Control,
            InputModifiers.Alt => KeyStrokeModifiers.Option,
            InputModifiers.Shift => KeyStrokeModifiers.Shift,
            InputModifiers.Meta => KeyStrokeModifiers.Command,
            _ => KeyStrokeModifiers.None
        });
        return KeyShortcuts.IsShortcut(modifiers) ? new KeyStroke(modifiers, name) : null;
    }

    /// <summary>A DOM code as <see cref="KeyShortcuts.Keys"/> names it, or null for a key that isn't one of them.</summary>
    static string? NameOf(string code)
    {
        var name = code switch
        {
            _ when code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4 => code[3..],
            _ when code.StartsWith("Digit", StringComparison.Ordinal) && code.Length == 6 => code[5..],
            "ArrowLeft" => "Left",
            "ArrowRight" => "Right",
            "ArrowUp" => "Up",
            "ArrowDown" => "Down",
            "Enter" => "Return",
            "Backspace" => "Delete",
            "BracketLeft" => "[",
            "BracketRight" => "]",
            "Minus" => "-",
            "Equal" => "=",
            "Comma" => ",",
            "Period" => ".",
            _ => code
        };
        return KeyShortcuts.Keys.Contains(name) ? name : null;
    }

    /// <summary>
    /// The key the guest is sent: ⌘ for Ctrl and Ctrl for ⌘, each side kept, when swapped; anything else as it is. Done
    /// at home, so the guest presses what it's told.
    /// </summary>
    public static InputKey Swap(InputKey key, bool swapped) => !swapped ? key : key.Code switch
    {
        "MetaLeft" => InputKeys.Find("ControlLeft")!,
        "MetaRight" => InputKeys.Find("ControlRight")!,
        "ControlLeft" => InputKeys.Find("MetaLeft")!,
        "ControlRight" => InputKeys.Find("MetaRight")!,
        _ => key
    };

    /// <summary>
    /// Whether ⌘ and Ctrl are swapped for a computer until it's set: between a Mac and a computer that isn't one, where ⌘C
    /// copies on one and Ctrl+C on the other; never between two of a kind.
    /// </summary>
    public static bool SwapsByDefault(string? homeOs, string? guestOs)
        => homeOs != null && guestOs != null && homeOs != guestOs && (homeOs == "macos" || guestOs == "macos");
}
