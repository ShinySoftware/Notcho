using System.Text.Json.Serialization;

namespace Notcho.Deck;

// The teleprompter module's socket: the phone app's Prompter page (Script mode) reading the notch's script in step with it, and
// driving it (play, speed, seek...). JSON text frames, one object each, "t" first, like the gamepad socket; the token
// frame before them is the server's (DeckSockets.Auth), not the module's. Where the script is
// travels as progress, 0 to 1 through its height, never in points: the notch and the phone lay the words out at
// different sizes and widths, and each maps the fraction onto its own.

/// <summary>A frame on the teleprompter socket, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="TeleprompterMessages"/>.</param>
/// <param name="Do">The command, in <see cref="TeleprompterMessages.Do"/>: one of <see cref="TeleprompterCommands"/>.</param>
/// <param name="P">Progress through the script, 0 to 1: where it is (state, pos), or where to go (a seek).</param>
/// <param name="Rate">Progress a second while it scrolls on its own, for the phone to glide between frames; 0 when it doesn't.</param>
/// <param name="Script">The whole script, in <see cref="TeleprompterMessages.State"/>.</param>
/// <param name="Running">Scrolling at its speed, in <see cref="TeleprompterMessages.State"/>.</param>
/// <param name="Listening">Following the reader's voice, in <see cref="TeleprompterMessages.State"/>.</param>
/// <param name="CanListen">Following the voice is offered, in <see cref="TeleprompterMessages.State"/>.</param>
/// <param name="Speed">Points a second on the notch, in <see cref="TeleprompterMessages.State"/>.</param>
/// <param name="FontSize">The notch's text size, in <see cref="TeleprompterMessages.State"/>.</param>
/// <param name="W">The word the voice is on, by index; absent when there's none.</param>
/// <param name="WLine">That word's line (the script split on newlines).</param>
/// <param name="WStart">Its first character in the line.</param>
/// <param name="WLength">Its length in characters.</param>
public sealed record TeleprompterFrame(
    string T,
    string? Do = null,
    double P = 0,
    double Rate = 0,
    string? Script = null,
    bool Running = false,
    bool Listening = false,
    bool CanListen = false,
    double Speed = 0,
    double FontSize = 0,
    int? W = null,
    int? WLine = null,
    int? WStart = null,
    int? WLength = null)
{
    /// <summary>The whole state, for a phone that just connected or a change it has to redraw for.</summary>
    public static TeleprompterFrame State(TeleprompterView view) => new(
        TeleprompterMessages.State,
        P: view.Progress,
        Rate: view.Rate,
        Script: view.Script,
        Running: view.Running,
        Listening: view.Listening,
        CanListen: view.CanListen,
        Speed: view.Speed,
        FontSize: view.FontSize,
        W: view.Word?.Index,
        WLine: view.Word?.Line,
        WStart: view.Word?.Start,
        WLength: view.Word?.Length);

    /// <summary>Just where it is: sent many times a second while it moves.</summary>
    public static TeleprompterFrame Position(TeleprompterView view) => new(
        TeleprompterMessages.Pos,
        P: view.Progress,
        Rate: view.Rate,
        W: view.Word?.Index,
        WLine: view.Word?.Line,
        WStart: view.Word?.Start,
        WLength: view.Word?.Length);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(TeleprompterFrame))]
public sealed partial class TeleprompterJson : JsonSerializerContext;

/// <summary>Where the teleprompter module lives.</summary>
public static class TeleprompterRoutes
{
    /// <summary>The teleprompter module's id (the Prompter chip's): one of the Prompter page's two modules.</summary>
    public const string Module = "teleprompter";

    /// <summary>Its socket: a WebSocket on the Deck's port, the module's route.</summary>
    public const string Socket = DeckRoutes.ModulePrefix + Module;
}

/// <summary>The kinds of frame on the teleprompter socket.</summary>
public static class TeleprompterMessages
{
    /// <summary>Phone to computer: a command (<see cref="TeleprompterFrame.Do"/>).</summary>
    public const string Do = "do";

    /// <summary>Computer to phone: everything, the script included. On connecting, and whenever anything but the place changes.</summary>
    public const string State = "state";

    /// <summary>Computer to phone: where it is now, and the word. At most ~15 a second.</summary>
    public const string Pos = "pos";
}

/// <summary>What a phone can ask the teleprompter to do.</summary>
public static class TeleprompterCommands
{
    public const string Toggle = "toggle";
    public const string Restart = "restart";
    public const string Faster = "faster";
    public const string Slower = "slower";
    public const string Bigger = "bigger";
    public const string Smaller = "smaller";
    public const string Back = "back";
    public const string Forward = "forward";
    /// <summary>Go to <see cref="TeleprompterFrame.P"/>.</summary>
    public const string Seek = "seek";
    public const string Listen = "listen";
}

/// <summary>The commands, as the computer runs them.</summary>
public enum TeleprompterAction
{
    Toggle,
    Restart,
    Faster,
    Slower,
    /// <summary>The notch's text bigger.</summary>
    Bigger,
    Smaller,
    /// <summary>A nudge back up the script.</summary>
    Back,
    Forward,
    /// <summary>To <see cref="TeleprompterCommand.Progress"/>.</summary>
    Seek,
    /// <summary>Follow the voice, or stop following it.</summary>
    ToggleListening
}

/// <summary>One command from a phone, checked: a seek's progress is kept to 0..1.</summary>
public readonly record struct TeleprompterCommand(TeleprompterAction Action, double Progress = 0)
{
    /// <summary>A do frame as a command; null for anything else, an unknown command, or a seek to nowhere.</summary>
    public static TeleprompterCommand? From(TeleprompterFrame frame)
    {
        if (frame.T != TeleprompterMessages.Do)
            return null;
        TeleprompterAction? action = frame.Do switch
        {
            TeleprompterCommands.Toggle => TeleprompterAction.Toggle,
            TeleprompterCommands.Restart => TeleprompterAction.Restart,
            TeleprompterCommands.Faster => TeleprompterAction.Faster,
            TeleprompterCommands.Slower => TeleprompterAction.Slower,
            TeleprompterCommands.Bigger => TeleprompterAction.Bigger,
            TeleprompterCommands.Smaller => TeleprompterAction.Smaller,
            TeleprompterCommands.Back => TeleprompterAction.Back,
            TeleprompterCommands.Forward => TeleprompterAction.Forward,
            TeleprompterCommands.Seek => TeleprompterAction.Seek,
            TeleprompterCommands.Listen => TeleprompterAction.ToggleListening,
            _ => null
        };
        if (action is not { } known)
            return null;
        if (known != TeleprompterAction.Seek)
            return new TeleprompterCommand(known);
        return Double.IsFinite(frame.P) ? new TeleprompterCommand(known, Math.Clamp(frame.P, 0, 1)) : null;
    }
}

/// <summary>The word the reader's voice is on.</summary>
/// <param name="Index">Its place among the script's words.</param>
/// <param name="Line">The line it's on (the script split on newlines).</param>
/// <param name="Start">Its first character in that line.</param>
/// <param name="Length">Its length in characters.</param>
public sealed record TeleprompterWord(int Index, int Line, int Start, int Length);

/// <summary>The teleprompter as a phone sees it.</summary>
/// <param name="Script">The script's text.</param>
/// <param name="Running">Scrolling at its speed.</param>
/// <param name="Progress">How far through the script, 0 to 1, as a share of its scrollable height.</param>
/// <param name="Rate">Progress a second while running; 0 otherwise.</param>
/// <param name="Speed">Points a second on the notch.</param>
/// <param name="FontSize">The notch's text size.</param>
/// <param name="CanListen">Following the voice is offered.</param>
/// <param name="Listening">Following it now.</param>
/// <param name="Word">The word being followed, or null.</param>
public sealed record TeleprompterView(
    string Script,
    bool Running,
    double Progress,
    double Rate,
    double Speed,
    double FontSize,
    bool CanListen,
    bool Listening,
    TeleprompterWord? Word);
