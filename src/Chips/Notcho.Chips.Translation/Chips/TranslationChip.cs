using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Translation: text typed (in the panel or a popup) or spoken, translated by MyMemory, DeepL or the Assistant's AI service, and read aloud.</summary>
public sealed class TranslationChip : NotchoChip
{
    /// <summary>The Assistant's Settings page, where an AI service is set up: by its id, as no chip references another.</summary>
    internal const string AssistantPage = "Assistant";

    public override string Id => "translation";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Requires(ClipboardLibrary.ChipId);
        chip.Services.AddTranslationChipServices();
        // Other chips' text (Capture's, off the screen) handed over to translate, without their knowing this chip.
        chip.Services.AddSingleton<ITextTranslation>(sp => new TranslationHandoff(sp.GetRequiredService<TranslationService>()));
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TranslationSettings>();
        chip.Tab((sp, host) => new TranslationTab(sp.GetRequiredService<TranslationService>(), sp.GetRequiredService<TranslationEntry>().Show,
            () => host.OpenPage(AssistantPage), sp.GetRequiredService<TranslationTabLocalized>()), t =>
        {
            t.Id = "Translation";
            t.Symbol = "translate";
            t.Name = sp => sp.GetRequiredService<TranslationChipLocalized>().Translation;
            t.Keywords = sp => sp.GetRequiredService<TranslationChipLocalized>().TranslationKeywords;
            t.About = sp => sp.GetRequiredService<TranslationChipLocalized>().TranslationAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 5;
        });
        chip.SettingsPage<TranslationPage>();
        chip.Notch<TranslationNotch>();
        chip.DeckActions<RewriteDeckActions>();
    }
}

/// <summary>
/// While the text is typed in the panel (or spoken), the tab updates in place and the panel stays open; once it's done,
/// the tab is built again and the panel closes as it would have.
/// </summary>
sealed class TranslationNotch(TranslationService translation) : NotchBehaviour
{
    bool typed;

    public override void Attach(INotch notch) => this.On(h => translation.Changed += h, h => translation.Changed -= h, () =>
    {
        if (translation.IsTyping)
        {
            this.typed = true;
            return;
        }
        notch.Rebuild("Translation");
        if (this.typed && notch.IsOpen && !notch.IsPointerOver)
            notch.CloseSoon();
        this.typed = false;
    });

    public override bool HoldsOpen(INotch notch) => translation.IsTyping || translation.IsDictating;
}
