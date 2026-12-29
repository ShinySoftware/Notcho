namespace Notcho.Chips;

/// <summary>
/// Translation, for the chips that have text worth translating (Capture's text off the screen, live captions on the
/// audience's phones) without referencing the Translation chip: registered by it, and absent when it isn't running, so a
/// chip resolves it when it's needed and offers Translate only while there's one.
/// </summary>
public interface ITextTranslation
{
    /// <summary>The tab the translation shows on, to open once the text is handed over.</summary>
    string TabId { get; }

    /// <summary>Puts the text on the Translation tab, as a paste would, and translates it at once.</summary>
    void Translate(string text);

    /// <summary>Every language text can be translated into, in the Translation tab's order, each by its code and its own name.</summary>
    IReadOnlyList<TextLanguage> Languages { get; }

    /// <summary>
    /// Translates text quietly, for another feature: with whichever engine the Translation tab would use for these
    /// languages (the AI service when it's picked and ready, else DeepL with a key, else MyMemory), without touching the
    /// tab's text, translation or state. The text goes to that engine and nowhere else, and isn't kept.
    /// </summary>
    /// <param name="fromCode">The language it's in, by one of <see cref="Languages"/>' codes; null to have it worked out.</param>
    /// <param name="toCode">The language wanted, by one of <see cref="Languages"/>' codes.</param>
    /// <returns>The translation, or null when there's none: a language not offered, the same language, or the engine
    /// couldn't (out of allowance, unreachable, no answer).</returns>
    Task<string?> TranslateAsync(string text, string? fromCode, string toCode, CancellationToken cancellationToken = default);
}

/// <summary>A language text can be translated into.</summary>
/// <param name="Code">Its code, as <see cref="ITextTranslation.TranslateAsync"/> takes it ("fr", "pt-BR", "zh-CN"): never renamed.</param>
/// <param name="Name">Its name in itself ("Français", "日本語"), so whoever reads it finds their own language whatever the computer's is.</param>
public sealed record TextLanguage(string Code, string Name);
