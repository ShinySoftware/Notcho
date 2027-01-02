using System.Globalization;
using System.Text.RegularExpressions;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>What a step of <c>screen_act</c> does.</summary>
public enum ScreenStepKind
{
    Press,
    Focus,
    Type,
    Pick,
    Scroll,
    Show,
    Increase,
    Decrease,
    Menu,
    Wait,
    /// <summary>The real mouse clicked, on a control's centre or at a place (Drive).</summary>
    Click,
    /// <summary>A double-click with the real mouse (Drive).</summary>
    DoubleClick,
    /// <summary>A right click with the real mouse (Drive).</summary>
    RightClick,
    /// <summary>A middle click with the real mouse (Drive).</summary>
    MiddleClick,
    /// <summary>The left button held from one place to another (Drive).</summary>
    Drag,
    /// <summary>The pointer put somewhere, nothing pressed (Drive): menus and tips that open on hover.</summary>
    Hover,
    /// <summary>The wheel turned with the pointer put at a place (Drive).</summary>
    ScrollAt,
    /// <summary>A key or a shortcut pressed through the keyboard (Drive).</summary>
    Key,
    /// <summary>Text typed through the keyboard into whatever has focus (Drive).</summary>
    Write,
    /// <summary>A modifier held down for the steps after it (Drive), let go of at the batch's end whatever happens.</summary>
    Hold,
    /// <summary>A modifier held with <see cref="Hold"/> let go of (Drive).</summary>
    LetGo
}

/// <summary>
/// How a batch is read: whether the real mouse and keyboard may be used (<see cref="Drive"/>, Settings ▸ Assistant ▸
/// Screen's Use the mouse and keyboard), and whether this is a Mac, where <c>cmd</c> is ⌘ (elsewhere it's Ctrl).
/// </summary>
public sealed record ScreenStepRules(bool Drive, bool Mac)
{
    /// <summary>Controls only: what a batch is without Drive.</summary>
    public static readonly ScreenStepRules ControlsOnly = new(false, OperatingSystem.IsMacOS());
}

/// <summary>
/// One step of a <c>screen_act</c> batch, as the model wrote it: what to do, to which control of the latest look (its id,
/// "e12"), and with what: the text to type, the option to pick, the way to scroll and how far, how long to wait.
/// </summary>
/// <param name="Line">The step as written, for saying which one stopped.</param>
/// <param name="At">A place of the latest look's picture, in its pixels, for a Drive step at a place rather than on a control.</param>
/// <param name="To">Where a drag ends: a place of the picture, or <see cref="ToElement"/>.</param>
/// <param name="ToElement">The control a drag ends on, by its id.</param>
/// <param name="Says">The words for what's at the place, as the model wrote them: for the gate and the pill.</param>
/// <param name="Combo">The key or shortcut of a <c>key</c>, <c>hold</c> or <c>let go</c> step.</param>
public sealed record ScreenStep(ScreenStepKind Kind, string? Element, string? Text, ScrollDirection Direction, int Amount, TimeSpan Wait, string Line,
    DrawPoint? At = null, DrawPoint? To = null, string? ToElement = null, string? Says = null, KeyCombo? Combo = null)
{
    /// <summary>What the platform is asked to do for it; null for a wait, which asks nothing.</summary>
    public ScreenAction? Action => this.Kind switch
    {
        ScreenStepKind.Press => new ScreenAction(ScreenActionKind.Press),
        ScreenStepKind.Focus => new ScreenAction(ScreenActionKind.Focus),
        ScreenStepKind.Type => new ScreenAction(ScreenActionKind.SetText, this.Text),
        ScreenStepKind.Pick => new ScreenAction(ScreenActionKind.Pick, this.Text),
        ScreenStepKind.Scroll => new ScreenAction(ScreenActionKind.Scroll, Direction: this.Direction, Amount: this.Amount),
        ScreenStepKind.Show => new ScreenAction(ScreenActionKind.Reveal),
        ScreenStepKind.Increase => new ScreenAction(ScreenActionKind.Increase, Amount: this.Amount),
        ScreenStepKind.Decrease => new ScreenAction(ScreenActionKind.Decrease, Amount: this.Amount),
        ScreenStepKind.Menu => new ScreenAction(ScreenActionKind.ShowMenu),
        _ => null
    };

    /// <summary>It changes nothing in the app: going to a control, scrolling, waiting. The person's being busy still stops it.</summary>
    public bool OnlyMoves => this.Kind is ScreenStepKind.Focus or ScreenStepKind.Scroll or ScreenStepKind.Show or ScreenStepKind.Wait or ScreenStepKind.Menu
        or ScreenStepKind.Hover or ScreenStepKind.ScrollAt or ScreenStepKind.Hold or ScreenStepKind.LetGo;

    /// <summary>It uses the real mouse or keyboard: only with Drive on.</summary>
    public bool Drives => this.Kind >= ScreenStepKind.Click;

    /// <summary>It presses keys (a key, typing, a held modifier): the focused control is asked first, and never a password field.</summary>
    public bool UsesKeys => this.Kind is ScreenStepKind.Key or ScreenStepKind.Write;

    /// <summary>It puts the pointer somewhere: at a control's centre or a place of the picture.</summary>
    public bool UsesPointer => this.Kind is ScreenStepKind.Click or ScreenStepKind.DoubleClick or ScreenStepKind.RightClick or ScreenStepKind.MiddleClick
        or ScreenStepKind.Drag or ScreenStepKind.Hover or ScreenStepKind.ScrollAt;
}

/// <summary>
/// Reads a <c>screen_act</c> batch: plain lines, one step each, so a model writes "type in the field, press Send" in one
/// call rather than a round trip a step. Without Drive every step names a control by its id from the latest look: there
/// are no points, no clicks at a place and no keys. With Drive (<see cref="ScreenStepRules.Drive"/>) the real mouse and
/// keyboard are there too: clicks on a control's centre or at a place of the picture (a place always saying what's
/// there, in quotes), drags, hovering, the wheel at a place, keys and shortcuts, typing, and a modifier held. A line that
/// can't be read stops the batch there, and the problem says which and why. Pure, so it's tested.
/// </summary>
/// <remarks>
/// <code>
/// press e12            (click, tap, toggle)
/// focus e7
/// type e7 "Thursday works"   (set, fill: the field's whole text; the rest of the line when it isn't quoted)
/// pick e5 "Large"      (select, choose)
/// scroll down 2        (up, down, left, right; pages, 1 to 10; on a control's scroll area with its id)
/// show e30             (scrolled into view)
/// increase e9 3        (decrease; steps, 1 to 20)
/// menu e4              (its menu, as a right click opens it)
/// wait 1s              (500ms; at most 5 s)
///
/// With Drive:
/// click e12                       (the mouse on the control's centre; without Drive, click is press)
/// click 812,340 "Send"            (a place of the picture, with what's there in quotes)
/// double 812,340 "photo.jpg"      right e4        middle 400,300 "tab"
/// drag 100,200 to 400,200 "slider"
/// hover e9
/// scroll 600,400 down 3           (the wheel with the pointer there, in notches)
/// key cmd+t      key return      key tab 3       (cmd is Ctrl on Windows and Linux)
/// write "Thursday works"          (typed into whatever has focus)
/// hold shift     let go shift
/// </code>
/// </remarks>
public static partial class ScreenSteps
{
    /// <summary>The most steps in one batch: past this the screen has changed too much for the look they were planned on.</summary>
    public const int MostSteps = 12;

    /// <summary>The longest a <c>wait</c> may be.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    /// <summary>The longest text a <c>write</c> types.</summary>
    public const int LongestWrite = 2000;

    const int MostPages = 10;
    const int MostSteppers = 20;
    const int MostNotches = 20;
    const int MostRepeats = 20;

    /// <summary>What's said for a step that needs the mouse or the keyboard while Drive is off.</summary>
    public const string DriveOff = "The mouse and keyboard aren't on for the Assistant: act on a control by its id (press, type, pick, scroll). " +
        "The user can turn on Use the mouse and keyboard in Settings ▸ Assistant ▸ Screen.";

    /// <summary>
    /// The steps, in order, or the problem with the first line that can't be read (and nothing to run). Blank lines and
    /// a leading "1." or "-" are passed over.
    /// </summary>
    public static (IReadOnlyList<ScreenStep> Steps, string? Problem) Parse(IEnumerable<string> lines, ScreenStepRules? rules = null)
    {
        var how = rules ?? ScreenStepRules.ControlsOnly;
        var steps = new List<ScreenStep>();
        foreach (var line in lines.SelectMany(l => l.Split('\n')).Select(Clean).Where(l => l.Length > 0))
        {
            var (step, problem) = One(line, how);
            if (problem != null)
                return ([], $"Step {steps.Count + 1} (\"{line}\"): {problem}");
            steps.Add(step!);
        }
        if (steps.Count == 0)
            return ([], "There were no steps.");
        if (steps.Count > MostSteps)
            return ([], $"That's {steps.Count} steps: send at most {MostSteps} at once, then look again.");
        return (steps, null);
    }

    static (ScreenStep? Step, string? Problem) One(string written, ScreenStepRules rules)
    {
        var line = JoinPlaces(written);
        var verb = line.Split(' ', 2)[0].ToLowerInvariant();
        var rest = line.Length > verb.Length ? line[verb.Length..].Trim() : "";
        // "let go shift" is two words for one step.
        if (verb == "let" && rest.StartsWith("go", StringComparison.OrdinalIgnoreCase))
        {
            verb = "letgo";
            rest = rest[2..].Trim();
        }
        var driving = verb is "double" or "doubleclick" or "right" or "rightclick" or "middle" or "middleclick" or "drag" or "hover" or "move"
            or "key" or "keys" or "hotkey" or "shortcut" or "write" or "hold" or "letgo" or "release";
        if (driving && !rules.Drive)
            return (null, DriveOff);
        return verb switch
        {
            "click" when rules.Drive => Pointer(ScreenStepKind.Click, rest, written),
            "click" when IsPlace(rest.Split(' ', 2)[0]) => (null, DriveOff),
            "press" or "click" or "tap" or "toggle" or "activate" => Plain(ScreenStepKind.Press, rest, written),
            "focus" => Plain(ScreenStepKind.Focus, rest, written),
            "show" or "reveal" => Plain(ScreenStepKind.Show, rest, written),
            "menu" => Plain(ScreenStepKind.Menu, rest, written),
            "type" or "set" or "fill" or "enter" => WithText(ScreenStepKind.Type, rest, written, allowEmpty: true),
            "pick" or "select" or "choose" => WithText(ScreenStepKind.Pick, rest, written, allowEmpty: false),
            "scroll" => Scroll(rest, written, rules),
            "increase" or "increment" => Stepper(ScreenStepKind.Increase, rest, written),
            "decrease" or "decrement" => Stepper(ScreenStepKind.Decrease, rest, written),
            "wait" => Wait(rest, written),
            "double" or "doubleclick" => Pointer(ScreenStepKind.DoubleClick, rest, written),
            "right" or "rightclick" => Pointer(ScreenStepKind.RightClick, rest, written),
            "middle" or "middleclick" => Pointer(ScreenStepKind.MiddleClick, rest, written),
            "hover" or "move" => Pointer(ScreenStepKind.Hover, rest, written, needsWords: false),
            "drag" => Drag(rest, written),
            "key" or "keys" or "hotkey" or "shortcut" => Key(rest, written, rules),
            "write" => Write(rest, written),
            "hold" => Modifier(ScreenStepKind.Hold, rest, written, rules),
            "letgo" or "release" => Modifier(ScreenStepKind.LetGo, rest, written, rules),
            _ => (null, rules.Drive
                ? "Unknown step. Steps are press, focus, type, pick, scroll, show, increase, decrease, menu, wait, click, double, right, middle, drag, hover, key, write, hold and let go."
                : "Unknown step. Steps are press, focus, type, pick, scroll, show, increase, decrease, menu and wait.")
        };
    }

    // ── the mouse and the keyboard (Drive) ──────────────────────────────────────

    /// <summary>
    /// A step at a control or a place: a control's id, or a place's pixels with what's there in quotes after it (which a
    /// place must have, unless <paramref name="needsWords"/> is false: a hover).
    /// </summary>
    static (ScreenStep?, string?) Pointer(ScreenStepKind kind, string rest, string line, bool needsWords = true)
    {
        if (Target(rest, out var id, out var at, out var after) is { } problem)
            return (null, problem);
        var says = Unquote(after);
        if (after.Length > 0 && says == after && id != null)
            return (null, "Only a control's id goes after the step, or a place and what's there in quotes.");
        if (at != null && needsWords && says.Length == 0)
            return (null, "Say what's at the place, in quotes after it, such as click 812,340 \"Send\".");
        return (new ScreenStep(kind, id, null, ScrollDirection.Down, 1, TimeSpan.Zero, line, At: at, Says: says.Length > 0 ? says : null), null);
    }

    /// <summary>A drag: from a control or a place, "to" another, and what's dragged in quotes.</summary>
    static (ScreenStep?, string?) Drag(string rest, string line)
    {
        var parts = ToPattern().Split(rest, 2);
        if (parts.Length < 2)
            return (null, "A drag goes from somewhere to somewhere: drag 100,200 to 400,200 \"slider\".");
        if (Target(parts[0].Trim(), out var fromId, out var from, out var between) is { } fromProblem)
            return (null, fromProblem);
        if (between.Length > 0)
            return (null, "A drag is where it starts, \"to\", where it ends, then what's dragged in quotes.");
        if (Target(parts[1].Trim(), out var toId, out var to, out var after) is { } toProblem)
            return (null, toProblem);
        var says = Unquote(after);
        if ((from != null || to != null) && says.Length == 0)
            return (null, "Say what's dragged, in quotes at the end, such as drag 100,200 to 400,200 \"slider\".");
        return (new ScreenStep(ScreenStepKind.Drag, fromId, null, ScrollDirection.Down, 1, TimeSpan.Zero, line, At: from, To: to, ToElement: toId, Says: says.Length > 0 ? says : null), null);
    }

    /// <summary>A key or a shortcut, and how many times.</summary>
    static (ScreenStep?, string?) Key(string rest, string line, ScreenStepRules rules)
    {
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return (null, "Say which key, such as key return or key cmd+t.");
        if (words.Length > 2)
            return (null, "A key step is a key or shortcut and how many times, such as key tab 3.");
        var times = 1;
        if (words.Length == 2 && !Int32.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out times))
            return (null, "How many times is a number.");
        if (Combo(words[0], rules.Mac) is not { } combo)
            return (null, $"\"{words[0]}\" isn't a key: name one such as return, esc, tab, a letter, or a shortcut such as cmd+t.");
        return (new ScreenStep(ScreenStepKind.Key, null, null, ScrollDirection.Down, Math.Clamp(times, 1, MostRepeats), TimeSpan.Zero, line, Combo: combo), null);
    }

    /// <summary>Text typed through the keyboard: quoted, or the rest of the line.</summary>
    static (ScreenStep?, string?) Write(string rest, string line)
    {
        var text = Unquote(rest);
        if (text.Length == 0)
            return (null, "Say what to type, in quotes.");
        if (text.Length > LongestWrite)
            return (null, $"That's {text.Length} characters: type at most {LongestWrite} at once.");
        return (new ScreenStep(ScreenStepKind.Write, null, text, ScrollDirection.Down, 1, TimeSpan.Zero, line), null);
    }

    /// <summary>A modifier held or let go of.</summary>
    static (ScreenStep?, string?) Modifier(ScreenStepKind kind, string rest, string line, ScreenStepRules rules)
    {
        var combo = Combo(rest.Trim(), rules.Mac);
        var modifier = combo == null ? null : InputKeys.ModifierOf(combo.Code) is { } own && combo.Modifiers.Count == 0 ? own : null;
        if (modifier == null)
            return (null, "Only a modifier is held: shift, ctrl, alt (option) or cmd.");
        return (new ScreenStep(kind, null, null, ScrollDirection.Down, 1, TimeSpan.Zero, line, Combo: new KeyCombo(InputKeys.Modifier(modifier).Code, [])), null);
    }

    /// <summary>
    /// A key or shortcut by name, <c>cmd</c> being ⌘ on a Mac and Ctrl elsewhere (<c>win</c> or <c>super</c> is the
    /// system key there). A modifier on its own is its key.
    /// </summary>
    internal static KeyCombo? Combo(string written, bool mac)
    {
        var parts = written.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => !mac && p.ToLowerInvariant() is "cmd" or "command" or "⌘" ? "ctrl" : p)
            .ToList();
        if (parts.Count == 0)
            return null;
        if (parts.Count == 1 && ModifierKey(parts[0]) is { } alone)
            return new KeyCombo(alone, []);
        return KeyCombo.Parse(String.Join("+", parts));
    }

    /// <summary>A modifier's own key by its name, or null for a name that isn't one.</summary>
    static string? ModifierKey(string name) => name.ToLowerInvariant() switch
    {
        "shift" or "⇧" => "ShiftLeft",
        "ctrl" or "control" or "⌃" => "ControlLeft",
        "alt" or "option" or "opt" or "⌥" => "AltLeft",
        "cmd" or "command" or "meta" or "super" or "win" or "windows" or "⌘" => "MetaLeft",
        _ => null
    };

    /// <summary>A control's id or a place at the start of <paramref name="rest"/>, and what's after it; or the problem.</summary>
    static string? Target(string rest, out string? id, out DrawPoint? at, out string after)
    {
        id = null;
        at = null;
        var first = rest.Split(' ', 2)[0];
        after = rest.Length > first.Length ? rest[first.Length..].Trim() : "";
        if (IsId(first))
        {
            id = first.ToLowerInvariant();
            return null;
        }
        if (Place(first) is { } place)
        {
            at = place;
            return null;
        }
        return "Name a control by its id from the latest screen_look (e12), or a place of its picture (812,340).";
    }

    static bool IsPlace(string word) => Place(word) != null;

    /// <summary>A place of the picture written "x,y", in its pixels.</summary>
    static DrawPoint? Place(string word)
    {
        var match = PlacePattern().Match(word);
        if (!match.Success)
            return null;
        return new DrawPoint(Double.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture), Double.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>"812, 340" as "812,340", before the first quote only, so typed text is left as written.</summary>
    static string JoinPlaces(string line)
    {
        var quote = line.IndexOfAny(['"', '“', '\'', '‘', '«']);
        var head = quote < 0 ? line : line[..quote];
        return SpacedPlacePattern().Replace(head, "$1,$2") + (quote < 0 ? "" : line[quote..]);
    }

    /// <summary>A step with a control and nothing else.</summary>
    static (ScreenStep?, string?) Plain(ScreenStepKind kind, string rest, string line)
    {
        if (Element(rest, out var id, out var after) is { } problem)
            return (null, problem);
        if (after.Length > 0)
            return (null, $"Only a control's id goes after \"{line.Split(' ')[0]}\".");
        return (new ScreenStep(kind, id, null, ScrollDirection.Down, 1, TimeSpan.Zero, line), null);
    }

    /// <summary>A step with a control and some text: quoted, or the rest of the line.</summary>
    static (ScreenStep?, string?) WithText(ScreenStepKind kind, string rest, string line, bool allowEmpty)
    {
        if (Element(rest, out var id, out var after) is { } problem)
            return (null, problem);
        var text = Unquote(after);
        if (text.Length == 0 && !allowEmpty)
            return (null, "Say which option to pick, in quotes.");
        return (new ScreenStep(kind, id, text, ScrollDirection.Down, 1, TimeSpan.Zero, line), null);
    }

    static (ScreenStep?, string?) Scroll(string rest, string line, ScreenStepRules rules)
    {
        string? id = null;
        DrawPoint? at = null;
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 0 && IsId(words[0]))
        {
            id = words[0].ToLowerInvariant();
            words.RemoveAt(0);
        }
        else if (words.Count > 0 && Place(words[0]) is { } place)
        {
            if (!rules.Drive)
                return (null, DriveOff);
            at = place;
            words.RemoveAt(0);
        }
        if (words.Count == 0)
            return (null, "Say which way to scroll: up, down, left or right.");
        ScrollDirection? direction = words[0].ToLowerInvariant() switch
        {
            "up" => ScrollDirection.Up,
            "down" => ScrollDirection.Down,
            "left" => ScrollDirection.Left,
            "right" => ScrollDirection.Right,
            _ => null
        };
        if (direction is not { } way)
            return (null, "Scrolling goes up, down, left or right.");
        var pages = 1;
        if (words.Count > 1 && !Int32.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out pages))
            return (null, "How far to scroll is a number of pages.");
        if (words.Count > 2)
            return (null, "A scroll is its way and how many pages.");
        if (at != null)
            return (new ScreenStep(ScreenStepKind.ScrollAt, null, null, way, Math.Clamp(pages, 1, MostNotches), TimeSpan.Zero, line, At: at), null);
        return (new ScreenStep(ScreenStepKind.Scroll, id, null, way, Math.Clamp(pages, 1, MostPages), TimeSpan.Zero, line), null);
    }

    static (ScreenStep?, string?) Stepper(ScreenStepKind kind, string rest, string line)
    {
        if (Element(rest, out var id, out var after) is { } problem)
            return (null, problem);
        var steps = 1;
        if (after.Length > 0 && !Int32.TryParse(after, NumberStyles.Integer, CultureInfo.InvariantCulture, out steps))
            return (null, "How far is a number of steps.");
        return (new ScreenStep(kind, id, null, ScrollDirection.Down, Math.Clamp(steps, 1, MostSteppers), TimeSpan.Zero, line), null);
    }

    static (ScreenStep?, string?) Wait(string rest, string line)
    {
        var match = WaitPattern().Match(rest);
        if (!match.Success)
            return (null, "Say how long to wait, such as 1s or 500ms.");
        var amount = Double.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
        var wait = match.Groups["unit"].Value.ToLowerInvariant() == "ms" ? TimeSpan.FromMilliseconds(amount) : TimeSpan.FromSeconds(amount);
        if (wait > LongestWait)
            wait = LongestWait;
        return (new ScreenStep(ScreenStepKind.Wait, null, null, ScrollDirection.Down, 1, wait, line), null);
    }

    /// <summary>The control's id at the start of <paramref name="rest"/>, and what's after it; or the problem.</summary>
    static string? Element(string rest, out string? id, out string after)
    {
        id = null;
        after = "";
        var first = rest.Split(' ', 2)[0];
        if (!IsId(first))
            return first.Length > 0 && (first.Contains(',') || Char.IsDigit(first[0]))
                ? "There are no clicks at a place: name a control by its id from the latest screen_look, such as e12."
                : "Name the control by its id from the latest screen_look, such as e12.";
        id = first.ToLowerInvariant();
        after = rest.Length > first.Length ? rest[first.Length..].Trim() : "";
        return null;
    }

    static bool IsId(string word) => ElementPattern().IsMatch(word);

    /// <summary>Text in straight or curly quotes, taken as it is between them; otherwise as written.</summary>
    static string Unquote(string text)
    {
        if (text.Length >= 2 && (text[0], text[^1]) is ('"', '"') or ('\'', '\'') or ('“', '”') or ('‘', '’') or ('«', '»'))
            return text[1..^1].Replace("\\n", "\n").Replace("\\\"", "\"");
        return text;
    }

    /// <summary>A line without the numbering or bullet a model may put before it.</summary>
    static string Clean(string line) => LeaderPattern().Replace(line.Trim(), "").Trim();

    [GeneratedRegex(@"^e\d{1,4}$", RegexOptions.IgnoreCase)]
    private static partial Regex ElementPattern();

    [GeneratedRegex(@"^(?<n>\d+(\.\d+)?)\s*(?<unit>ms|s|sec|secs|seconds?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex WaitPattern();

    [GeneratedRegex(@"^(\d+[.)]|[-*•])\s+")]
    private static partial Regex LeaderPattern();

    [GeneratedRegex(@"^\(?(?<x>\d+(\.\d+)?),(?<y>\d+(\.\d+)?)\)?$")]
    private static partial Regex PlacePattern();

    [GeneratedRegex(@"(\d),\s+(\d)")]
    private static partial Regex SpacedPlacePattern();

    [GeneratedRegex(@"\s+to\s+", RegexOptions.IgnoreCase)]
    private static partial Regex ToPattern();
}
