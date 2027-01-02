using System.Globalization;
using System.Text.Json;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>What a computer use action asks for: a look, where the pointer is, or steps to run.</summary>
public enum ComputerCallKind
{
    /// <summary>A screenshot: a <c>screen_look</c>, its picture given back.</summary>
    Look,
    /// <summary>Where the pointer is, in the picture's pixels, as text.</summary>
    Pointer,
    /// <summary>Drive steps, run as a <c>screen_act</c> batch is: the gate, the highlight, the pause and dry run apply.</summary>
    Steps
}

/// <summary>A computer use action read: what it is, the steps it's made of, or why it can't be done.</summary>
public sealed record ComputerCall(ComputerCallKind Kind, IReadOnlyList<ScreenStep> Steps, string? Problem)
{
    public static ComputerCall Refused(string problem) => new(ComputerCallKind.Steps, [], problem);
}

/// <summary>
/// Claude's computer use toolset (<c>computer_toolset_20260801</c>) turned into the Screen's own steps: each action the
/// model calls (<c>left_click</c>, <c>type</c>, <c>key</c>, <c>scroll</c>, <c>left_click_drag</c>, ...) becomes the
/// <see cref="ScreenStep"/>s <c>screen_act</c> would run for it, so the gate, the highlight, the person's hands, the
/// password rule, hidden apps and dry run hold unchanged; a screenshot is a <c>screen_look</c>. Pure, so it's tested.
/// </summary>
/// <remarks>
/// Places are the picture's pixels, as the toolset has them (the latest look's picture, at most
/// <see cref="ScreenMap.LongSide"/> along its long side, within the models' image limits). The toolset gives no words for
/// what's at a place, so a click is judged by the control the look has there (and the app), and the pill names that
/// control, or "here". <c>zoom</c>, <c>left_mouse_down</c> and <c>left_mouse_up</c> are switched off where the tool is
/// declared (<see cref="Off"/>): a zoom needs a sharper picture than a look takes, and a button held from one call to the
/// next would outlive the batch that lets everything go.
/// </remarks>
public static class ComputerUseSteps
{
    /// <summary>The function the toolset's calls arrive as (the library runs it); never sent to the model by this name.</summary>
    public const string ToolName = "screen_computer";

    /// <summary>The argument holding the action (the call's own name, on the wire).</summary>
    public const string ActionArgument = "action";

    /// <summary>The argument saying which reply a call came in, so a failure stops the rest of its batch.</summary>
    public const string BatchArgument = "batch";

    /// <summary>What every later action of a batch answers once one has failed, word for word as the toolset asks.</summary>
    public const string NotExecuted = "Not executed: an earlier computer action in this turn failed.";

    /// <summary>The toolset's members Notcho doesn't offer.</summary>
    public static readonly IReadOnlyList<string> Off = ["zoom", "left_mouse_down", "left_mouse_up"];

    /// <summary>The longest a <c>wait</c> or <c>hold_key</c> is let run: the toolset allows 300 s, the Screen a few.</summary>
    public static readonly TimeSpan LongestWait = ScreenSteps.LongestWait;

    /// <summary>
    /// One action and its input as steps. <paramref name="pointer"/> is where the pointer is now, in the picture's
    /// pixels, for a click without a <c>coordinate</c>; <paramref name="mac"/> says whether <c>super</c> and <c>cmd</c>
    /// are ⌘ (elsewhere they're Ctrl, as <c>screen_act</c> reads them).
    /// </summary>
    public static ComputerCall From(string action, IReadOnlyDictionary<string, object?> input, DrawPoint? pointer, bool mac)
    {
        switch (action)
        {
            case "screenshot":
                return new(ComputerCallKind.Look, [], null);
            case "cursor_position":
                return new(ComputerCallKind.Pointer, [], null);
            case "left_click":
                return Click(ScreenStepKind.Click, 1, action, input, pointer, mac);
            case "right_click":
                return Click(ScreenStepKind.RightClick, 1, action, input, pointer, mac);
            case "middle_click":
                return Click(ScreenStepKind.MiddleClick, 1, action, input, pointer, mac);
            case "double_click":
                return Click(ScreenStepKind.DoubleClick, 2, action, input, pointer, mac);
            case "triple_click":
                return Click(ScreenStepKind.DoubleClick, 3, action, input, pointer, mac);
            case "mouse_move":
                return Place(input, "coordinate") is { } to
                    ? Steps(new ScreenStep(ScreenStepKind.Hover, null, null, ScrollDirection.Down, 1, TimeSpan.Zero, Line(action, to), At: to))
                    : ComputerCall.Refused("mouse_move needs a coordinate.");
            case "left_click_drag":
                return Drag(action, input, mac);
            case "scroll":
                return Scroll(action, input, pointer, mac);
            case "type":
                return Text(input, "text") is { Length: > 0 } text
                    ? Steps(new ScreenStep(ScreenStepKind.Write, null, text.Length > ScreenSteps.LongestWrite ? text[..ScreenSteps.LongestWrite] : text,
                        ScrollDirection.Down, 1, TimeSpan.Zero, "type"))
                    : ComputerCall.Refused("type needs the text to type.");
            case "key":
                return Key(input, mac);
            case "hold_key":
                return HoldKey(input, mac);
            case "wait":
                var wait = Seconds(input, "duration");
                return Steps(new ScreenStep(ScreenStepKind.Wait, null, null, ScrollDirection.Down, 1, wait, $"wait {wait.TotalSeconds:0.#}s"));
            default:
                return ComputerUseSteps.Off.Contains(action)
                    ? ComputerCall.Refused($"{action} isn't offered here.")
                    : ComputerCall.Refused($"There's no computer action called {action}.");
        }
    }

    static ComputerCall Steps(params ScreenStep[] steps) => new(ComputerCallKind.Steps, steps, null);

    /// <summary>A click at a coordinate (or where the pointer is), with modifiers held round it.</summary>
    static ComputerCall Click(ScreenStepKind kind, int clicks, string action, IReadOnlyDictionary<string, object?> input, DrawPoint? pointer, bool mac)
    {
        var at = Place(input, "coordinate") ?? pointer;
        if (at is not { } place)
            return ComputerCall.Refused($"{action} needs a coordinate: where the pointer is isn't known yet.");
        if (Modifiers(input, mac, out var held) is { } problem)
            return ComputerCall.Refused(problem);
        var click = new ScreenStep(kind, null, null, ScrollDirection.Down, clicks, TimeSpan.Zero, Line(action, place), At: place);
        return new(ComputerCallKind.Steps, Around(held, click), null);
    }

    static ComputerCall Drag(string action, IReadOnlyDictionary<string, object?> input, bool mac)
    {
        if (Place(input, "start_coordinate") is not { } from || Place(input, "coordinate") is not { } to)
            return ComputerCall.Refused("left_click_drag needs start_coordinate and coordinate.");
        if (Modifiers(input, mac, out var held) is { } problem)
            return ComputerCall.Refused(problem);
        var drag = new ScreenStep(ScreenStepKind.Drag, null, null, ScrollDirection.Down, 1, TimeSpan.Zero,
            $"{action} {Written(from)} to {Written(to)}", At: from, To: to);
        return new(ComputerCallKind.Steps, Around(held, drag), null);
    }

    static ComputerCall Scroll(string action, IReadOnlyDictionary<string, object?> input, DrawPoint? pointer, bool mac)
    {
        var direction = Text(input, "scroll_direction")?.ToLowerInvariant() switch
        {
            "up" => ScrollDirection.Up,
            "down" => ScrollDirection.Down,
            "left" => ScrollDirection.Left,
            "right" => ScrollDirection.Right,
            _ => (ScrollDirection?)null
        };
        if (direction is not { } way)
            return ComputerCall.Refused("scroll needs a scroll_direction: up, down, left or right.");
        var at = Place(input, "coordinate") ?? pointer;
        if (at is not { } place)
            return ComputerCall.Refused("scroll needs a coordinate: where the pointer is isn't known yet.");
        if (Modifiers(input, mac, out var held) is { } problem)
            return ComputerCall.Refused(problem);
        var amount = Math.Clamp((int)Math.Round(Number(input, "scroll_amount") ?? 3), 1, 20);
        var scroll = new ScreenStep(ScreenStepKind.ScrollAt, null, null, way, amount, TimeSpan.Zero, Line(action, place), At: place);
        return new(ComputerCallKind.Steps, Around(held, scroll), null);
    }

    static ComputerCall Key(IReadOnlyDictionary<string, object?> input, bool mac)
    {
        var written = Text(input, "text");
        if (String.IsNullOrWhiteSpace(written) || Combo(written, mac) is not { } combo)
            return ComputerCall.Refused($"\"{written}\" isn't a key this computer knows: name one such as Return, Tab, ctrl+s or alt+Tab.");
        var repeat = Math.Clamp((int)Math.Round(Number(input, "repeat") ?? 1), 1, 20);
        return Steps(new ScreenStep(ScreenStepKind.Key, null, null, ScrollDirection.Down, repeat, TimeSpan.Zero, "key " + written, Combo: combo));
    }

    /// <summary>A key held for a while: down, a wait, up; the wait at most <see cref="LongestWait"/>.</summary>
    static ComputerCall HoldKey(IReadOnlyDictionary<string, object?> input, bool mac)
    {
        var written = Text(input, "text");
        if (String.IsNullOrWhiteSpace(written) || Combo(written, mac) is not { } combo)
            return ComputerCall.Refused($"\"{written}\" isn't a key this computer knows.");
        var keys = combo.Modifiers.Select(m => new KeyCombo(InputKeys.Modifier(m).Code, [])).Append(new KeyCombo(combo.Code, [])).ToList();
        var wait = Seconds(input, "duration");
        var steps = keys.Select(k => new ScreenStep(ScreenStepKind.Hold, null, null, ScrollDirection.Down, 1, TimeSpan.Zero, "hold " + written, Combo: k))
            .Append(new ScreenStep(ScreenStepKind.Wait, null, null, ScrollDirection.Down, 1, wait, $"wait {wait.TotalSeconds:0.#}s"))
            .Concat(Enumerable.Reverse(keys).Select(k => new ScreenStep(ScreenStepKind.LetGo, null, null, ScrollDirection.Down, 1, TimeSpan.Zero, "let go " + written, Combo: k)))
            .ToList();
        return new(ComputerCallKind.Steps, steps, null);
    }

    /// <summary>The steps with their modifiers held before and let go after.</summary>
    static IReadOnlyList<ScreenStep> Around(IReadOnlyList<KeyCombo> held, ScreenStep step) =>
    [
        .. held.Select(k => new ScreenStep(ScreenStepKind.Hold, null, null, ScrollDirection.Down, 1, TimeSpan.Zero, "hold", Combo: k)),
        step,
        .. Enumerable.Reverse(held).Select(k => new ScreenStep(ScreenStepKind.LetGo, null, null, ScrollDirection.Down, 1, TimeSpan.Zero, "let go", Combo: k))
    ];

    /// <summary>A click's <c>text</c>: modifier keys, <c>+</c>-joined (shift, ctrl, alt, super), as the keys to hold.</summary>
    static string? Modifiers(IReadOnlyDictionary<string, object?> input, bool mac, out IReadOnlyList<KeyCombo> held)
    {
        held = [];
        if (Text(input, "text") is not { Length: > 0 } text)
            return null;
        var keys = new List<KeyCombo>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (ScreenSteps.Combo(Plain(part, mac), mac) is not { Modifiers.Count: 0 } key || !IsModifier(key.Code))
                return $"\"{part}\" isn't a modifier key: shift, ctrl, alt or super.";
            keys.Add(key);
        }
        held = keys;
        return null;
    }

    static bool IsModifier(string code) => code is "ShiftLeft" or "ControlLeft" or "AltLeft" or "MetaLeft";

    /// <summary>A key as the toolset writes it (xdotool's names: Return, ctrl+s, alt+Tab, super) as <c>screen_act</c>'s.</summary>
    internal static KeyCombo? Combo(string written, bool mac)
    {
        var parts = written.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(p => Plain(p, mac));
        return ScreenSteps.Combo(String.Join("+", parts), mac);
    }

    /// <summary>One of the toolset's key names as one <c>screen_act</c> reads.</summary>
    static string Plain(string name, bool mac) => name.ToLowerInvariant() switch
    {
        // super is the ⌘ key on a Mac, where the toolset's models press it for shortcuts; elsewhere it's the Windows key.
        "super" => mac ? "cmd" : "meta",
        // cmd is read as screen_act reads it: ⌘ on a Mac, Ctrl elsewhere.
        "cmd" or "command" => "cmd",
        "return" or "kp_enter" => "Enter",
        "page_up" or "prior" => "PageUp",
        "page_down" or "next" => "PageDown",
        "backspace" => "Backspace",
        "delete" => "Delete",
        "escape" => "Escape",
        _ => name
    };

    static string Line(string action, DrawPoint at) => $"{action} {Written(at)}";

    static string Written(DrawPoint at) => $"{Math.Round(at.X).ToString(CultureInfo.InvariantCulture)},{Math.Round(at.Y).ToString(CultureInfo.InvariantCulture)}";

    static TimeSpan Seconds(IReadOnlyDictionary<string, object?> input, string name)
    {
        var seconds = Number(input, name) ?? 1;
        var wait = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return wait > LongestWait ? LongestWait : wait;
    }

    /// <summary>A place written <c>[x, y]</c>.</summary>
    static DrawPoint? Place(IReadOnlyDictionary<string, object?> input, string name)
    {
        if (!input.TryGetValue(name, out var value))
            return null;
        var numbers = value switch
        {
            JsonElement { ValueKind: JsonValueKind.Array } json => json.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Number).Select(e => e.GetDouble()).ToList(),
            IEnumerable<double> list => list.ToList(),
            _ => []
        };
        return numbers.Count == 2 ? new DrawPoint(numbers[0], numbers[1]) : null;
    }

    static string? Text(IReadOnlyDictionary<string, object?> input, string name) => input.TryGetValue(name, out var value)
        ? value switch
        {
            JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
            string text => text,
            _ => null
        }
        : null;

    static double? Number(IReadOnlyDictionary<string, object?> input, string name) => input.TryGetValue(name, out var value)
        ? value switch
        {
            JsonElement { ValueKind: JsonValueKind.Number } json => json.GetDouble(),
            JsonElement { ValueKind: JsonValueKind.String } json when Double.TryParse(json.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
            double d => d,
            int i => i,
            _ => null
        }
        : null;
}
