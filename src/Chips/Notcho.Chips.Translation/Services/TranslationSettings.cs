using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Translation's settings, under the names they always had.</summary>
public sealed class TranslationSettings : ChipSettings
{
    /// <summary>Backed up but never synced: the tab as it was last left here.</summary>
    static readonly HashSet<string> NotSynced = [nameof(TranslationFrom), nameof(TranslationTo)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>
    /// The Translation tab's languages, as last left, by <see cref="TranslationLanguage.Code"/>: from
    /// ("auto" works it out from the text) and into. The text itself is never kept.
    /// </summary>
    public string TranslationFrom
    {
        get => this.Text(nameof(this.TranslationFrom)) ?? TranslationLanguage.AutoCode;
        set => this.Set(nameof(this.TranslationFrom), value, notify: false);
    }

    /// <summary>Spanish until changed, or English for someone whose own language is Spanish.</summary>
    public string TranslationTo
    {
        get => this.Text(nameof(this.TranslationTo)) ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? "en" : "es");
        set => this.Set(nameof(this.TranslationTo), value, notify: false);
    }

    /// <summary>
    /// The Assistant's AI service translates, rather than DeepL or MyMemory. Kept while no service is ready, when the
    /// others translate as if it were off.
    /// </summary>
    public bool TranslationUsesAi
    {
        get => this.Bool(nameof(this.TranslationUsesAi), false);
        set => this.Set(nameof(this.TranslationUsesAi), value);
    }
}
