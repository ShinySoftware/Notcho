using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The Teleprompter: a script rolling under the camera, at its own width and height (set in Settings, or by dragging its
/// bottom edge), following your voice where there's a recognizer. Rolling shows on the closed notch and the plate.
/// </summary>
public sealed class PrompterChip : NotchoChip
{
    public override string Id => "prompter";

    public override void Configure(ChipBuilder chip)
    {
        // Presentation mode's switch is on its tab.
        chip.Requires("presentation");
        chip.Requires(SpeechChip.ChipId);
        chip.Services.AddPrompterChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<PrompterSettings>();
        chip.Tab((sp, host) => new PrompterTab(sp.GetRequiredService<TeleprompterService>(), sp.GetRequiredService<PrompterSettings>(), sp.GetRequiredService<PrompterScreens>(), sp.GetRequiredService<IPresentationMode>(), host.OpenSettings, sp.GetRequiredService<PrompterTabLocalized>()), t =>
        {
            t.Id = "Prompter";
            t.Symbol = "text.alignleft";
            t.Name = sp => sp.GetRequiredService<PrompterChipLocalized>().Prompter;
            t.Keywords = sp => sp.GetRequiredService<PrompterChipLocalized>().PrompterKeywords;
            t.About = sp => sp.GetRequiredService<PrompterChipLocalized>().PrompterAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 4;
            t.CanBeWidget = false;
            // Sized in Settings, so it grows the panel for itself, sideways and down; dragging its edge changes its own height.
            t.Width = sp => sp.GetRequiredService<TeleprompterService>().Width;
            t.ResizeBy = (sp, by) =>
            {
                var settings = sp.GetRequiredService<PrompterSettings>();
                settings.TeleprompterHeight += by;
            };
            // Presentation mode's switch is on the tab.
            t.RebuildOn<IPresentationMode>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The screen's button says whether it's up.
            t.RebuildOn<PrompterScreens>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // Only the settings the tab draws with; the speed (say) changes nothing on screen.
            t.RebuildOnSettings<PrompterSettings>(
                nameof(PrompterSettings.TeleprompterScript), nameof(PrompterSettings.TeleprompterFontSize), nameof(PrompterSettings.TeleprompterWidth),
                nameof(PrompterSettings.TeleprompterHeight), nameof(PrompterSettings.TeleprompterFollowVoice), nameof(PrompterSettings.TeleprompterGuidance),
                nameof(PrompterSettings.TeleprompterFont), nameof(PrompterSettings.TeleprompterHighlight), nameof(PrompterSettings.TeleprompterHideFromShare));
        });
        chip.SettingsPage<PrompterPage>();
        chip.Notch<PrompterNotch>();
        chip.Item<TeleprompterItem>();
        chip.DeckActions<PrompterDeckActions>();
        // The phone's Prompter page, Script mode: the script on the phone in step with the notch, and its controls.
        chip.DeckPage<TeleprompterModule>();
    }
}

/// <summary>
/// Starting and stopping builds the tab again, and once it's stopped, the panel goes back to closing on its own. The
/// highlighted word, the scroll and the voice-activated dot move in place, many times a second.
/// </summary>
sealed class PrompterNotch(TeleprompterService prompter) : NotchBehaviour
{
    public override void Attach(INotch notch)
    {
        this.On(h => prompter.StateChanged += h, h => prompter.StateChanged -= h, () =>
        {
            notch.Rebuild("Prompter");
            if (!prompter.IsRunning && !prompter.IsListening)
                notch.CloseSoon();
        });
        this.On(h => prompter.WordChanged += h, h => prompter.WordChanged -= h, () =>
        {
            if (notch.Body is PrompterTab tab)
                tab.ShowWord();
        });
        this.On(h => prompter.Scrolled += h, h => prompter.Scrolled -= h, () =>
        {
            if (notch.Body is PrompterTab tab)
                tab.Scroll();
        });
        this.On(h => prompter.SpeakingChanged += h, h => prompter.SpeakingChanged -= h, () =>
        {
            if (notch.Body is PrompterTab tab)
                tab.SpeakingChanged();
        });
    }

    public override bool HoldsOpen(INotch notch) => prompter.IsRunning || prompter.IsListening;
}

/// <summary>The teleprompter rolling or listening: on the plate with play and pause.</summary>
sealed class TeleprompterItem : NotchItem
{
    readonly TeleprompterService prompter;
    readonly PrompterChipLocalized l;

    public TeleprompterItem(TeleprompterService prompter, PrompterChipLocalized l)
    {
        this.prompter = prompter;
        this.l = l;
        prompter.StateChanged += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Teleprompter";
    public override string Name => this.l.ItemTeleprompter;
    public override string Symbol => "text.alignleft";
    public override Color Color => Ui.Orange;
    public override string Tab => "Prompter";
    public override int? PeekSettingsOrder => 12;
    public override int PeekOrder => 70;
    public override int? PlateSettingsOrder => 12;

    bool Prompting => this.prompter.IsRunning || this.prompter.IsListening;

    public override string Key => this.Prompting.ToString();

    public override PeekPart? Peek(PeekKit kit) => this.Prompting ? PeekKit.GlyphPart("text.alignleft", Ui.Orange) : null;

    public override View? Plate(PlateKit kit)
    {
        if (!this.Prompting)
            return null;
        var running = this.prompter.IsRunning;
        var body = kit.Row(kit.Symbol(this.Symbol, this.Color), kit.Lines(kit.Main(this.Name), kit.Sub(running ? this.l.Rolling : this.l.Listening)));
        var button = Ui.SymbolButton(running ? "pause.fill" : "play.fill", this.prompter.Toggle, kit.M.Symbol * 0.7, Ui.Text, this.l.PlayPause);
        return kit.Tile(this, body, null, button);
    }
}
