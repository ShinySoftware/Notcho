using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Capture's key (the key that takes a screenshot from any app, and what it takes), where the head can watch a key;
/// whether an area screenshot freezes the screen, where the head can; and how the colour picker copies a colour,
/// where the head has one.
/// </summary>
sealed class CapturePage : ChipSettingsPage
{
    /// <summary>The colour the format's example is written with: the notch's own blue.</summary>
    static readonly ScreenColour Sample = new(10, 132, 255);

    readonly CaptureChoices settings;
    readonly CaptureKeyService keys;
    readonly CaptureService capture;
    readonly CapturePageLocalized l;
    SettingsPageHost page = null!;

    public CapturePage(CaptureChoices settings, CaptureKeyService keys, CaptureService capture, Notcho.Pages.CapturePageLocalized l)
    {
        this.settings = settings;
        this.keys = keys;
        this.capture = capture;
        this.l = l;
    }

    public override string Id => "Capture";
    public override string Title => this.l.Capture;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override bool ShowsInPanel => true;
    public override int Order => 145;
    public override bool IsShown => this.keys.IsSupported || this.capture.CanFreeze || this.capture.CanPickColour;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        if (this.keys.IsSupported)
        {
            // Accessibility may have been allowed since: watch for the key now if so.
            this.keys.Follow();
            sections.Add(this.KeySection());
        }
        if (this.capture.CanFreeze)
            sections.Add(this.FreezeSection());
        if (this.capture.CanPickColour)
            sections.Add(this.ColourSection());
    }

    /// <summary>Whether an area screenshot is picked on the screen held still, or on the live screen.</summary>
    TableSection FreezeSection()
    {
        var section = Section(this.l.FreezeTitle, this.l.FreezeFooter);
        section.Cells.Add(Switch(this.l.Freeze, "camera.viewfinder", Ui.Blue, this.capture.Freeze, on => this.capture.Freeze = on));
        return section;
    }

    /// <summary>The format a picked colour is copied in, each chip a format's name, with an example of the one chosen.</summary>
    TableSection ColourSection()
    {
        var section = Section(this.l.ColourTitle, this.l.ColourFooter);
        var chosen = this.capture.ColourFormat;
        var chips = Enum.GetValues<ColourFormat>()
            .Select(f => Chip(this.Name(f), () => this.Use(f), f == chosen, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.ColourFormat, ChipRows(chips), this.l.ExampleFormat(ColourFormats.Format(Sample, chosen))));
        return section;
    }

    void Use(ColourFormat format)
    {
        this.settings.CaptureColourFormat = format.ToString();
        this.page.RebuildPage();
    }

    string Name(ColourFormat format) => format switch
    {
        ColourFormat.Rgb => this.l.FormatRgb,
        ColourFormat.Hsl => this.l.FormatHsl,
        ColourFormat.SwiftUI => this.l.FormatSwiftUI,
        ColourFormat.Xaml => this.l.FormatXaml,
        ColourFormat.DotNet => this.l.FormatDotNet,
        _ => this.l.FormatHex
    };

    TableSection KeySection()
    {
        var section = Section(this.l.KeyTitle, this.l.KeyFooter);
        var mac = OperatingSystem.IsMacOS();
        var current = this.keys.Binding;
        if (current != null && !this.keys.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.keys.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.page.RebuildPage());
            }));
        }
        else if (current != null && this.keys.IsTaken)
        {
            section.Cells.Add(new LabelCell { Title = this.l.TakenFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
        }
        else if (current != null && this.keys.IsWatching)
        {
            section.Cells.Add(new LabelCell { Title = this.l.ReadyFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("checkmark.circle.fill", 16, Ui.Green), IsSelectable = false });
        }

        // Another owner's key (Dictation's) isn't offered; the one chosen stays, so it's seen chosen.
        var taken = this.keys.Taken;
        var offered = this.keys.Bindings.Where(b => b == current || !taken.Contains(b.Name));
        var chips = offered
            .Select(b => Chip(b.DisplayName(mac), () => this.Pick(b.Name), b == current, Ui.Blue))
            .Prepend(Chip(this.l.KeyOff, () => this.Pick(""), current == null, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.Key, ChipRows(chips)));

        var actions = this.keys.Actions;
        if (current != null && actions.Count > 1)
        {
            var action = this.keys.Action;
            var choices = actions
                .Select(a => Chip(this.Name(a), () => this.Take(a), a == action, Ui.Blue))
                .ToList();
            section.Cells.Add(Captioned(this.l.Takes, ChipRows(choices)));
        }
        return section;
    }

    void Pick(string binding)
    {
        this.settings.ScreenshotKey = binding;
        this.page.RebuildPage();
    }

    void Take(CaptureKeyAction action)
    {
        this.settings.ScreenshotKeyAction = action.ToString();
        this.page.RebuildPage();
    }

    string Name(CaptureKeyAction action) => action switch
    {
        CaptureKeyAction.Window => this.l.ActionWindow,
        CaptureKeyAction.Screen => this.l.ActionScreen,
        CaptureKeyAction.Record => this.l.ActionRecord,
        CaptureKeyAction.Text => this.l.ActionText,
        CaptureKeyAction.Colour => this.l.ActionColour,
        _ => this.l.ActionArea
    };
}
