namespace Notcho.Services;

/// <summary>What a key does in a slide show.</summary>
public enum ShowCommand { None, Next, Previous, First, Last, Black, White, GoTo, End }

/// <summary>
/// The slide show's keys, as PowerPoint has them and as a clicker sends them: → ↓ Space Page Down and Return for the next
/// click, ← ↑ Page Up and Backspace for the one before, Home and End, B (or .) for black and W (or ,) for white, a slide
/// number then Return to go there, and Esc to end. Shiny's slide view has no keys of its own on a Mac, so every one is
/// Notcho's.
/// </summary>
/// <remarks>Key names as <see cref="Platform.IShowWindows.BeginShow"/> gives them.</remarks>
public sealed class ShowKeys
{
    /// <summary>A slide number has at most this many digits; more starts it again.</summary>
    const int MaxDigits = 4;

    string digits = "";

    /// <summary>A slide number being typed, for the presenter window to show; empty when none.</summary>
    public string Typed => this.digits;

    /// <summary>
    /// What the key does. <see cref="ShowCommand.GoTo"/> comes with a one-based slide number; a digit is kept for the
    /// number and does nothing yet (<see cref="ShowCommand.None"/>, but used).
    /// </summary>
    /// <returns>The command, the slide number for GoTo, and whether the key was the show's at all.</returns>
    public (ShowCommand Command, int Slide, bool Used) Press(string key)
    {
        if (key.Length == 1 && Char.IsAsciiDigit(key[0]))
        {
            this.digits = this.digits.Length >= MaxDigits ? key : this.digits + key;
            return (ShowCommand.None, 0, true);
        }

        var typed = this.digits;
        this.digits = "";
        if (typed.Length > 0 && key is "Return" or "Enter")
            return Int32.TryParse(typed, out var number) && number > 0 ? (ShowCommand.GoTo, number, true) : (ShowCommand.None, 0, true);
        // Backspace takes a digit back while a number is being typed.
        if (typed.Length > 0 && key == "Backspace")
        {
            this.digits = typed[..^1];
            return (ShowCommand.None, 0, true);
        }

        var command = key switch
        {
            "Right" or "Down" or "Space" or "PageDown" or "Return" or "Enter" or "n" => ShowCommand.Next,
            "Left" or "Up" or "PageUp" or "Backspace" or "p" => ShowCommand.Previous,
            "Home" => ShowCommand.First,
            "End" => ShowCommand.Last,
            "b" or "." => ShowCommand.Black,
            "w" or "," => ShowCommand.White,
            "Escape" => ShowCommand.End,
            _ => ShowCommand.None
        };
        return (command, 0, command != ShowCommand.None);
    }
}
