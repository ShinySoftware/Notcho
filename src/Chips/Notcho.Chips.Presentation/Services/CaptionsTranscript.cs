namespace Notcho.Services;

/// <summary>
/// What live captions have heard, as the overlay shows it: the phrases already said and the one being said now. A
/// recognizer that follows along word by word (the computer's own) sends the phrase being said again and again as it
/// grows, each replacing the last, then once more as final, which commits it; one that hears a phrase at a time
/// (Parakeet, Whisper) sends only finals. Plain C#, so it's tested without a microphone.
/// </summary>
sealed class CaptionsTranscript
{
    /// <summary>
    /// How many phrases are kept: more than the most lines can show (four lines are a few phrases at most), so wrapping
    /// always has enough to fill them, and never a whole talk's worth.
    /// </summary>
    public const int KeptPhrases = 8;

    /// <summary>No words for this long and the lines go, so old words don't sit on the screen through a pause.</summary>
    public static readonly TimeSpan ClearAfter = TimeSpan.FromSeconds(8);

    readonly List<string> phrases = [];
    DateTimeOffset lastHeard;

    /// <summary>The phrases already said, oldest first.</summary>
    public IReadOnlyList<string> Phrases => this.phrases;

    /// <summary>The phrase being said now, growing in place; empty between phrases.</summary>
    public string Partial { get; private set; } = "";

    /// <summary>How many phrases have been committed since it was made: grows by one with each, so a listener tells one was.</summary>
    public long Said { get; private set; }

    /// <summary>Nothing to show.</summary>
    public bool IsEmpty => this.phrases.Count == 0 && this.Partial.Length == 0;

    /// <summary>
    /// Words heard: a partial replaces the phrase being said, a final commits it (or the partial it ends, when it comes
    /// without words of its own). Returns whether what shows changed.
    /// </summary>
    public bool Hear(string? text, bool isFinal, DateTimeOffset now)
    {
        var words = text?.Trim() ?? "";
        if (!isFinal)
        {
            if (words.Length > 0)
                this.lastHeard = now;
            if (words == this.Partial)
                return false;
            this.Partial = words;
            return true;
        }

        var said = words.Length > 0 ? words : this.Partial;
        var had = this.Partial.Length > 0;
        this.Partial = "";
        if (said.Length == 0)
            return had;
        this.lastHeard = now;
        this.phrases.Add(said);
        this.Said++;
        if (this.phrases.Count > KeptPhrases)
            this.phrases.RemoveRange(0, this.phrases.Count - KeptPhrases);
        return true;
    }

    /// <summary>The lines go once nothing's been heard for <see cref="ClearAfter"/>. Returns whether they went.</summary>
    public bool ClearIfQuiet(DateTimeOffset now)
    {
        if (this.IsEmpty || now - this.lastHeard < ClearAfter)
            return false;
        this.Clear();
        return true;
    }

    public void Clear()
    {
        this.phrases.Clear();
        this.Partial = "";
    }

    /// <summary>The last words heard, at most <paramref name="length"/> characters, cut at a word: for the closed notch.</summary>
    public string Latest(int length)
    {
        var all = String.Join(' ', this.phrases.Append(this.Partial).Where(p => p.Length > 0));
        if (all.Length <= length)
            return all;
        var tail = all[^length..];
        var space = tail.IndexOf(' ');
        return space >= 0 && space < tail.Length - 1 ? "…" + tail[(space + 1)..] : "…" + tail;
    }
}
