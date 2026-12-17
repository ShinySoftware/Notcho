using System.Text;
using System.Text.RegularExpressions;

namespace Notcho.Services;

/// <summary>One word of the script: where it sits in its paragraph, and the form speech is matched against.</summary>
/// <param name="Paragraph">The script's line it is on (lines are split on newlines).</param>
/// <param name="Start">Its first character within that line.</param>
/// <param name="Length">Its length there, punctuation included.</param>
/// <param name="Key">Lower case, letters and digits only: "Don't," is "dont".</param>
public sealed record ScriptWord(int Paragraph, int Start, int Length, string Key);

/// <summary>
/// Follows the reader through the script from what speech recognition hears, word by word.
/// </summary>
/// <remarks>
/// Recognizers send an utterance's text again and again as it grows (and revise it as they go), then once
/// more as final; the next utterance starts afresh. So each result is aligned again from where its utterance
/// began, which makes revisions harmless, and a final result moves that starting point on.
///
/// Alignment walks the heard words, matching each a few words ahead of the last match, so a skipped or
/// misheard word doesn't lose the place. Short words ("a", "the") only match right where expected — they're
/// everywhere, and would drag the place forward. When the latest few heard words match nothing nearby the
/// reader has jumped (skipped a paragraph, gone back to repeat one), and the last three are looked for
/// elsewhere in the script.
/// </remarks>
public sealed partial class ScriptFollower
{
    /// <summary>How many words ahead of the expected one a heard word may match.</summary>
    const int Lookahead = 5;
    const int ShortWord = 3;
    const int JumpPhrase = 3;

    readonly string[] keys;
    /// <summary>The next word expected when the current utterance began.</summary>
    int anchor;

    public ScriptFollower(string script)
    {
        this.Paragraphs = script.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var words = new List<ScriptWord>();
        var pages = new List<int> { 0 };
        for (var p = 0; p < this.Paragraphs.Count; p++)
        {
            // A page break is a line of its own and never spoken: the next page starts at the next line.
            if (IsPageBreak(this.Paragraphs[p]))
            {
                if (p + 1 < this.Paragraphs.Count)
                    pages.Add(p + 1);
            }
            else
            {
                words.AddRange(WordPattern()
                    .Matches(this.Paragraphs[p])
                    .Select(m => new ScriptWord(p, m.Index, m.Length, Normalize(m.Value)))
                    .Where(w => w.Key.Length > 0));
            }
        }
        this.Words = words;
        this.PageStarts = pages;
        this.keys = words.Select(w => w.Key).ToArray();
        this.sentenceStarts = SentenceStarts(words, this.Paragraphs);
    }

    /// <summary>A line that starts a new page: three or more dashes and nothing else, as Markdown draws a rule.</summary>
    public static bool IsPageBreak(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length >= 3 && trimmed.All(c => c == '-');
    }

    /// <summary>The first line of each page, the first page's (0) included. A script without breaks is one page.</summary>
    public IReadOnlyList<int> PageStarts { get; }

    /// <summary>The words that start a sentence: the first of a line, or one after a word ending . ! ? or …</summary>
    readonly int[] sentenceStarts;

    static int[] SentenceStarts(List<ScriptWord> words, IReadOnlyList<string> paragraphs)
    {
        bool Ends(ScriptWord word)
        {
            var text = paragraphs[word.Paragraph].AsSpan(word.Start, word.Length).TrimEnd("\"')]”’»");
            return text.Length > 0 && text[^1] is '.' or '!' or '?' or '…';
        }
        return Enumerable.Range(0, words.Count)
            .Where(i => i == 0 || words[i].Paragraph != words[i - 1].Paragraph || Ends(words[i - 1]))
            .ToArray();
    }

    public IReadOnlyList<string> Paragraphs { get; }

    public IReadOnlyList<ScriptWord> Words { get; }

    /// <summary>The word last read, or -1 before the first.</summary>
    public int Current { get; private set; } = -1;

    /// <summary>The word marked when the current utterance began: where the reader was before they spoke again.</summary>
    int rest = -1;

    public void Reset()
    {
        this.Current = -1;
        this.anchor = 0;
        this.rest = -1;
    }

    /// <summary>The script's last word has been read: there's nothing left to follow.</summary>
    public bool IsAtEnd => this.Words.Count > 0 && this.Current >= this.Words.Count - 1;

    /// <summary>
    /// Puts the reader on a word (tapped, or reached by a key): it's marked, and it's the next one expected, so reading
    /// it aloud keeps the place rather than moving on. Kept to the script; false when nothing changed.
    /// </summary>
    public bool JumpTo(int word)
    {
        if (this.Words.Count == 0)
            return false;
        word = Math.Clamp(word, 0, this.Words.Count - 1);
        var moved = word != this.Current;
        this.Current = word;
        this.anchor = word;
        this.rest = word;
        return moved;
    }

    /// <summary>The page the word is on, from 0 (0 before the first word).</summary>
    public int PageOf(int word)
    {
        if (word < 0 || word >= this.Words.Count)
            return 0;
        var paragraph = this.Words[word].Paragraph;
        return this.PageStarts.Count(start => start <= paragraph) - 1;
    }

    /// <summary>The first word on or after a line, or -1 when there's none after it.</summary>
    public int FirstWordFrom(int paragraph)
    {
        for (var i = 0; i < this.Words.Count; i++)
        {
            if (this.Words[i].Paragraph >= paragraph)
                return i;
        }
        return -1;
    }

    /// <summary>The first word of a page, kept to the pages there are; -1 for a script with no words.</summary>
    public int PageStart(int page)
    {
        page = Math.Clamp(page, 0, this.PageStarts.Count - 1);
        var first = this.FirstWordFrom(this.PageStarts[page]);
        return first >= 0 ? first : this.Words.Count - 1;
    }

    /// <summary>
    /// The word a sentence away from <paramref name="from"/>: forward, the next sentence's first word; back, the start of
    /// the sentence it's in, or of the one before when it's already at a start (as a text editor's ⌥← does).
    /// </summary>
    public int SentenceFrom(int from, bool forward)
    {
        if (this.Words.Count == 0)
            return -1;
        if (forward)
        {
            var next = this.sentenceStarts.FirstOrDefault(s => s > from, -1);
            return next >= 0 ? next : this.Words.Count - 1;
        }
        var before = this.sentenceStarts.LastOrDefault(s => s < from, -1);
        return before >= 0 ? before : 0;
    }

    /// <summary>
    /// The word nearest a place on a line: <paramref name="share"/> is how far through the line's text, 0 to 1 (a tap's
    /// place among its wrapped rows). A line without words gives the next word after it, or the script's last.
    /// </summary>
    public int WordAt(int paragraph, double share)
    {
        if (this.Words.Count == 0 || paragraph < 0 || paragraph >= this.Paragraphs.Count)
            return -1;
        var on = Enumerable.Range(0, this.Words.Count).Where(i => this.Words[i].Paragraph == paragraph).ToList();
        if (on.Count == 0)
        {
            var after = this.FirstWordFrom(paragraph);
            return after >= 0 ? after : this.Words.Count - 1;
        }
        var at = Math.Clamp(share, 0, 1) * this.Paragraphs[paragraph].Length;
        // The word the place falls in, or the nearest by its middle.
        return on.MinBy(i =>
        {
            var w = this.Words[i];
            return at >= w.Start && at <= w.Start + w.Length ? 0 : Math.Abs(w.Start + w.Length / 2.0 - at);
        });
    }

    /// <summary>Takes the place on from a recognition result. True when the current word moved.</summary>
    public bool Hear(string text, bool isFinal)
    {
        var heard = Split(text);
        var before = this.Current;

        var next = this.anchor;
        var current = this.rest;
        var misses = 0;
        foreach (var word in heard)
        {
            var found = this.Find(word, next);
            if (found >= 0)
            {
                current = found;
                next = found + 1;
                misses = 0;
            }
            else
            {
                misses++;
            }
        }

        // Lost: the reader is somewhere else in the script. Find the phrase just said.
        if (misses >= JumpPhrase && heard.Length >= JumpPhrase)
        {
            var jumped = this.FindPhrase(heard[^JumpPhrase..], next);
            if (jumped >= 0)
            {
                current = jumped;
                next = jumped + 1;
            }
        }

        // With nothing matched yet this utterance, that is where the last one left off.
        this.Current = current;
        if (isFinal)
        {
            this.anchor = next;
            this.rest = current;
        }

        return this.Current != before;
    }

    int Find(string word, int from)
    {
        var reach = word.Length <= ShortWord ? 1 : Lookahead + 1;
        for (var i = from; i < Math.Min(from + reach, this.keys.Length); i++)
        {
            if (this.keys[i] == word)
                return i;
        }
        return -1;
    }

    /// <summary>The last word of the phrase's occurrence nearest <paramref name="near"/>, forward first.</summary>
    int FindPhrase(string[] phrase, int near)
    {
        var best = -1;
        var bestDistance = int.MaxValue;
        var starts = Enumerable.Range(0, Math.Max(0, this.keys.Length - phrase.Length + 1))
            .Where(i => phrase.Select((key, j) => this.keys[i + j] == key).All(same => same));
        foreach (var i in starts)
        {
            var end = i + phrase.Length - 1;
            // Going back costs double: re-reading happens, but less often than skipping on.
            var distance = end >= near ? end - near : (near - end) * 2;
            if (distance < bestDistance)
            {
                best = end;
                bestDistance = distance;
            }
        }
        return best;
    }

    static string[] Split(string text) => WordPattern()
        .Matches(text)
        .Select(m => Normalize(m.Value))
        .Where(k => k.Length > 0)
        .ToArray();

    static string Normalize(string word)
    {
        var sb = new StringBuilder(word.Length);
        foreach (var c in word.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"\S+")]
    private static partial Regex WordPattern();
}
