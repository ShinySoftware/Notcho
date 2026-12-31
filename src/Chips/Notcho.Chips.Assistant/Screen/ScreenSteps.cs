using System.Globalization;
using System.Text.RegularExpressions;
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
    Wait
}

/// <summary>
/// One step of a <c>screen_act</c> batch, as the model wrote it: what to do, to which control of the latest look (its id,
/// "e12"), and with what: the text to type, the option to pick, the way to scroll and how far, how long to wait.
/// </summary>
/// <param name="Line">The step as written, for saying which one stopped.</param>
public sealed record ScreenStep(ScreenStepKind Kind, string? Element, string? Text, ScrollDirection Direction, int Amount, TimeSpan Wait, string Line)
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
    public bool OnlyMoves => this.Kind is ScreenStepKind.Focus or ScreenStepKind.Scroll or ScreenStepKind.Show or ScreenStepKind.Wait or ScreenStepKind.Menu;
}

/// <summary>
/// Reads a <c>screen_act</c> batch: plain lines, one step each, so a model writes "type in the field, press Send" in one
/// call rather than a round trip a step. Every step names a control by its id from the latest look: there are no points,
/// no clicks at a place and no keys, as the Assistant never uses the mouse or the keyboard. A line that can't be read
/// stops the batch there, and the problem says which and why. Pure, so it's tested.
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
/// </code>
/// </remarks>
public static partial class ScreenSteps
{
    /// <summary>The most steps in one batch: past this the screen has changed too much for the look they were planned on.</summary>
    public const int MostSteps = 12;

    /// <summary>The longest a <c>wait</c> may be.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    const int MostPages = 10;
    const int MostSteppers = 20;

    /// <summary>
    /// The steps, in order, or the problem with the first line that can't be read (and nothing to run). Blank lines and
    /// a leading "1." or "-" are passed over.
    /// </summary>
    public static (IReadOnlyList<ScreenStep> Steps, string? Problem) Parse(IEnumerable<string> lines)
    {
        var steps = new List<ScreenStep>();
        foreach (var line in lines.SelectMany(l => l.Split('\n')).Select(Clean).Where(l => l.Length > 0))
        {
            var (step, problem) = One(line);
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

    static (ScreenStep? Step, string? Problem) One(string line)
    {
        var verb = line.Split(' ', 2)[0].ToLowerInvariant();
        var rest = line.Length > verb.Length ? line[verb.Length..].Trim() : "";
        return verb switch
        {
            "press" or "click" or "tap" or "toggle" or "activate" => Plain(ScreenStepKind.Press, rest, line),
            "focus" => Plain(ScreenStepKind.Focus, rest, line),
            "show" or "reveal" => Plain(ScreenStepKind.Show, rest, line),
            "menu" => Plain(ScreenStepKind.Menu, rest, line),
            "type" or "set" or "fill" or "enter" => WithText(ScreenStepKind.Type, rest, line, allowEmpty: true),
            "pick" or "select" or "choose" => WithText(ScreenStepKind.Pick, rest, line, allowEmpty: false),
            "scroll" => Scroll(rest, line),
            "increase" or "increment" => Stepper(ScreenStepKind.Increase, rest, line),
            "decrease" or "decrement" => Stepper(ScreenStepKind.Decrease, rest, line),
            "wait" => Wait(rest, line),
            "key" or "keys" or "hotkey" or "shortcut" or "double" or "right" or "drag" or "move" or "hover" or "doubleclick" or "rightclick"
                => (null, "The Assistant never uses the mouse or the keyboard: act on a control by its id (press, type, pick, scroll)."),
            _ => (null, "Unknown step. Steps are press, focus, type, pick, scroll, show, increase, decrease, menu and wait.")
        };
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

    static (ScreenStep?, string?) Scroll(string rest, string line)
    {
        string? id = null;
        var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 0 && IsId(words[0]))
        {
            id = words[0].ToLowerInvariant();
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
}
