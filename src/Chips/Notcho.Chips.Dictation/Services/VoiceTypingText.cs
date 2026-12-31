using System.Text.RegularExpressions;

namespace Notcho.Services;

/// <summary>
/// Tidies dictated text before it's typed: filler words taken out ("um", "uh", "euh", "eh"), your replacements made
/// ("notcho" → "Notcho"), spaces put right, and a space after so the next sentence doesn't run on. Apart from the rest
/// so it's tested.
/// </summary>
public static partial class VoiceTypingText
{
    /// <summary>Hesitations in English, French and Spanish: whole words only, so "umbrella" and "euhm" in names stay.</summary>
    static readonly string[] Fillers = ["um", "umm", "uh", "uhh", "uhm", "ah", "er", "erm", "hmm", "mm", "euh", "heu", "bah", "eh", "ehm", "este"];

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s+([,.;:!?])")]
    private static partial Regex SpaceBeforePunctuation();

    [GeneratedRegex(@"([,;:])\1+")]
    private static partial Regex RepeatedPunctuation();

    /// <summary>A replacement: whole words or phrases, any case, written as given.</summary>
    public sealed record Replacement(string From, string To);

    /// <summary>Replacements as Settings keeps them, "from|to" a line; lines without both halves are skipped.</summary>
    public static IReadOnlyList<Replacement> ParseReplacements(IEnumerable<string> lines)
        => lines.Select(l => l.Split('|', 2))
            .Where(p => p.Length == 2 && p[0].Trim().Length > 0)
            .Select(p => new Replacement(p[0].Trim(), p[1].Trim()))
            .ToList();

    /// <summary>
    /// The loudest a stretch of speech is quieter than (as the RMS of its loudest 50 ms, from 0 to 1): about −50 dBFS, under
    /// any voice but over a microphone that hears nothing at all, or only the room.
    /// </summary>
    public const double SilentBelow = 0.003;

    /// <summary>
    /// Whether 16 kHz 16-bit mono audio has nothing in it worth sending to a model, as its loudest 50 ms is quieter than
    /// <see cref="SilentBelow"/>: Whisper writes words of its own for silence, and they'd be typed in.
    /// </summary>
    public static bool IsSilent(ReadOnlySpan<byte> pcm16)
    {
        const int Window = 16000 / 20;
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm16);
        var loudest = 0.0;
        for (var start = 0; start < samples.Length; start += Window)
        {
            var part = samples.Slice(start, Math.Min(Window, samples.Length - start));
            var sum = 0.0;
            foreach (var sample in part)
                sum += (double)sample * sample;
            loudest = Math.Max(loudest, Math.Sqrt(sum / part.Length) / 32768.0);
        }
        return loudest < SilentBelow;
    }

    public static string Format(Replacement replacement) => $"{replacement.From}|{replacement.To}";

    public static string Tidy(string? heard, bool removeFillers, IReadOnlyList<Replacement> replacements, bool spaceAfter)
    {
        if (String.IsNullOrWhiteSpace(heard))
            return "";
        var text = heard.Trim();

        if (removeFillers)
        {
            var pattern = $@"(?<![\p{{L}}'])(?:{String.Join('|', Fillers.Select(Regex.Escape))})(?![\p{{L}}'])[,.]?";
            text = Regex.Replace(text, pattern, "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        foreach (var replacement in replacements)
        {
            var pattern = $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(replacement.From)}(?![\p{{L}}\p{{N}}])";
            text = Regex.Replace(text, pattern, replacement.To.Replace("$", "$$"), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        text = Spaces().Replace(text, " ").Trim();
        text = SpaceBeforePunctuation().Replace(text, "$1");
        text = RepeatedPunctuation().Replace(text, "$1");
        text = text.TrimStart(',', ';', ':', ' ');
        if (text.Length == 0)
            return "";

        // A filler taken from the front can leave the sentence starting small.
        if (removeFillers && char.IsLower(text[0]) && heard.TrimStart().Length > 0 && char.IsUpper(heard.TrimStart()[0]))
            text = char.ToUpperInvariant(text[0]) + text[1..];

        return spaceAfter ? text + " " : text;
    }
}
