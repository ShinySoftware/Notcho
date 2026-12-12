using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Translation for other chips (<see cref="ITextTranslation"/>): text handed over goes on the Translation tab as a paste
/// would, and is translated at once. Registered by the Translation chip, so a chip that hands text over never
/// references it.
/// </summary>
sealed class TranslationHandoff(TranslationService translation) : ITextTranslation
{
    public string TabId => "Translation";

    public void Translate(string text) => translation.SetText(text, now: true);
}
