using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Translation for other chips (<see cref="ITextTranslation"/>): text handed over goes on the Translation tab as a paste
/// would, and is translated at once; or text is translated quietly for a chip that shows it itself (live captions on the
/// audience's phones), with the tab's choice of engine and none of its state. Registered by the Translation chip, so a
/// chip that hands text over never references it.
/// </summary>
sealed class TranslationHandoff(TranslationService translation) : ITextTranslation
{
    /// <summary>The languages offered, by their own names, made once.</summary>
    static readonly IReadOnlyList<TextLanguage> Offered = TranslationLanguage.All.Select(l => new TextLanguage(l.Code, l.Native)).ToList();

    public string TabId => "Translation";

    public IReadOnlyList<TextLanguage> Languages => Offered;

    public void Translate(string text) => translation.SetText(text, now: true);

    public Task<string?> TranslateAsync(string text, string? fromCode, string toCode, CancellationToken cancellationToken = default)
    {
        var to = TranslationLanguage.All.FirstOrDefault(l => String.Equals(l.Code, toCode, StringComparison.OrdinalIgnoreCase));
        if (to == null)
            return Task.FromResult<string?>(null);
        var from = fromCode == null ? TranslationLanguage.Auto : TranslationLanguage.Find(fromCode) ?? TranslationLanguage.Auto;
        return translation.TranslateQuietlyAsync(text, from, to, cancellationToken);
    }
}
