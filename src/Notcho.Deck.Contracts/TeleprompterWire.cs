using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The teleprompter module's hub: the phone app's Prompter page (Script mode) reading the notch's script in step with it,
// and driving it (play, speed, seek...). Where the script is travels as progress, 0 to 1 through its height, never in
// points: the notch and the phone lay the words out at different sizes and widths, and each maps the fraction onto its own.

/// <summary>
/// The teleprompter as a phone reads and drives it, at <c>/api/p/teleprompter</c> (<see cref="TeleprompterRoutes.Module"/>).
/// The phone joins once connected; from then it hears <see cref="Changed"/> with everything (on joining, and whenever
/// anything but the place changes) and <see cref="Moved"/> with the place, at most ~15 a second while it moves.
/// </summary>
[UniversalHubContract]
public interface ITeleprompterHub
{
    /// <summary>Start hearing the teleprompter: the whole state comes at once, as <see cref="Changed"/>.</summary>
    Task Join();

    /// <summary>A command from the phone; one that doesn't check out (<see cref="TeleprompterCommand.Checked"/>) is ignored.</summary>
    Task Do(TeleprompterCommand command);

    /// <summary>
    /// The script rewritten on the phone. Taken only while the teleprompter is still (not rolling, not following the
    /// voice) and no longer than <see cref="TeleprompterScript.MaxLength"/>: false when it wasn't. Every phone then hears
    /// the new script in <see cref="Changed"/>.
    /// </summary>
    Task<bool> Edit(string script);

    /// <summary>Everything, the script included. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<TeleprompterView> Changed;

    /// <summary>Just where it is now, and the word. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<TeleprompterPlace> Moved;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(TeleprompterView))]
[JsonSerializable(typeof(TeleprompterPlace))]
[JsonSerializable(typeof(TeleprompterCommand))]
public sealed partial class TeleprompterJson : JsonSerializerContext;

/// <summary>Where the teleprompter module lives.</summary>
public static class TeleprompterRoutes
{
    /// <summary>The teleprompter module's id (the Prompter chip's), and its hub's name: one of the Prompter page's two modules.</summary>
    public const string Module = "teleprompter";
}

/// <summary>A script as a phone may send it.</summary>
public static class TeleprompterScript
{
    /// <summary>The longest script a phone may send: far beyond any talk, short of filling the computer's settings.</summary>
    public const int MaxLength = 200_000;

    /// <summary>The script as the computer keeps it (its line breaks as \n), or null when it's too long to take.</summary>
    public static string? Checked(string? script)
    {
        if (script == null)
            return null;
        var text = script.ReplaceLineEndings("\n");
        return text.Length <= MaxLength ? text : null;
    }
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

/// <summary>One command from a phone.</summary>
/// <param name="Progress">Where to go, 0 to 1, for <see cref="TeleprompterAction.Seek"/>.</param>
public readonly record struct TeleprompterCommand(TeleprompterAction Action, double Progress = 0)
{
    /// <summary>
    /// The command as the computer runs it: a seek's progress kept to 0..1; null for an action it doesn't know, or a seek
    /// to nowhere. What comes off the wire is whatever the phone sent.
    /// </summary>
    public TeleprompterCommand? Checked()
    {
        if (!Enum.IsDefined(this.Action))
            return null;
        if (this.Action != TeleprompterAction.Seek)
            return new TeleprompterCommand(this.Action);
        return Double.IsFinite(this.Progress) ? new TeleprompterCommand(this.Action, Math.Clamp(this.Progress, 0, 1)) : null;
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
/// <param name="Rate">Progress a second while running, for the phone to glide between places; 0 otherwise.</param>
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
    TeleprompterWord? Word)
{
    /// <summary>Just the place: what goes out many times a second while it moves.</summary>
    [JsonIgnore]
    public TeleprompterPlace Place => new(this.Progress, this.Rate, this.Word);
}

/// <summary>Where the script is, without the script: <see cref="ITeleprompterHub.Moved"/>.</summary>
/// <param name="Progress">How far through, 0 to 1.</param>
/// <param name="Rate">Progress a second while it scrolls on its own; 0 when it doesn't.</param>
/// <param name="Word">The word the voice is on, or null.</param>
public sealed record TeleprompterPlace(double Progress, double Rate, TeleprompterWord? Word);
