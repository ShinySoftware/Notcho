namespace Notcho.Chips;

/// <summary>
/// Translation, for the chips that have text worth translating (Capture's text off the screen) without referencing the
/// Translation chip: registered by it, and absent when it isn't running, so a chip resolves it when it's needed and
/// offers Translate only while there's one.
/// </summary>
public interface ITextTranslation
{
    /// <summary>The tab the translation shows on, to open once the text is handed over.</summary>
    string TabId { get; }

    /// <summary>Puts the text on the Translation tab, as a paste would, and translates it at once.</summary>
    void Translate(string text);
}
