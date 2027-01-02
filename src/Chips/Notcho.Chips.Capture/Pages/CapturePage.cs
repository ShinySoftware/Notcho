using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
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
    readonly LandedService landed;
    readonly ISystemScreenshots? system;
    SettingsPageHost page = null!;

    public CapturePage(CaptureChoices settings, CaptureKeyService keys, CaptureService capture, LandedService landed, IEnumerable<ISystemScreenshots> system, Notcho.Pages.CapturePageLocalized l)
    {
        this.settings = settings;
        this.keys = keys;
        this.capture = capture;
        this.landed = landed;
        this.system = system.FirstOrDefault();
        this.l = l;
    }

    public override string Id => "Capture";
    public override string Title => this.l.Capture;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override bool ShowsInPanel => true;
    public override int Order => 145;
    public override bool IsShown => this.keys.IsSupported || this.capture.CanFreeze || this.capture.CanPickColour || this.landed.IsAvailable;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        if (this.keys.IsSupported)
        {
            // Accessibility may have been allowed since: watch for the key now if so.
            this.keys.Presses.Follow();
            sections.Add(this.KeySection());
        }
        if (this.capture.CanFreeze)
            sections.Add(this.FreezeSection());
        if (this.capture.CanPickColour)
            sections.Add(this.ColourSection());
        if (this.landed.IsAvailable)
            sections.Add(this.LandedSection());
    }

    /// <summary>
    /// The side's Landed shelf: whether it peeks out as something lands, whether Downloads is on it too, and, where the
    /// system's screenshots wait behind a thumbnail, whether they do.
    /// </summary>
    TableSection LandedSection()
    {
        var section = Section(this.l.LandedTitle, this.system == null ? this.l.LandedFooter : this.l.LandedFooter + " " + this.l.SkipThumbnailFooter);
        section.Cells.Add(Switch(this.l.LandedPeek, "sidebar.right", Ui.Teal, this.settings.CaptureLandedPeek, on => this.settings.CaptureLandedPeek = on));
        section.Cells.Add(Switch(this.l.LandedDownloads, "arrow.down.circle", Ui.Teal, this.settings.CaptureLandedDownloads, on => this.settings.CaptureLandedDownloads = on));
        // The system's own setting, read as the page is made.
        if (this.system is { } screenshots)
        {
            section.Cells.Add(Switch(this.l.SkipThumbnail, "bolt.fill", Ui.Teal, !screenshots.ShowsThumbnail, on =>
            {
                screenshots.ShowsThumbnail = !on;
                Usage.Action("capture.thumbnail", ("skip", on ? "true" : "false"));
            }));
        }
        return section;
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

    /// <summary>
    /// The key, from the one store of bindings (<see cref="KeysRow"/>): any of Capture's actions' keys, and what it
    /// takes. Watched by Notcho's presses; Accessibility asked for where it isn't allowed yet.
    /// </summary>
    TableSection KeySection()
    {
        var section = Section(this.l.KeyTitle, this.l.KeyFooter);
        var presses = this.keys.Presses;
        var current = this.keys.Binding;
        if (current != null && !presses.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                presses.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.page.RebuildPage());
            }));
        }
        else if (current != null && presses.IsWatching(current.Id))
        {
            section.Cells.Add(new LabelCell { Title = this.l.ReadyFormat(current.Label(OperatingSystem.IsMacOS())), IconSource = Ui.SymbolSource("checkmark.circle.fill", 16, Ui.Green), IsSelectable = false });
        }

        // The key's chips are for whatever it takes now (an area screenshot for a new one).
        section.Cells.Add(KeysRow.Picker(presses, this.l.Key, current?.ActionId ?? CaptureActions.Area, () => this.page.RebuildPage(), tint: Ui.Blue));

        var actions = this.keys.Actions;
        if (current != null && actions.Count > 1)
        {
            var choices = actions
                .Select(a => Chip(this.Name(a), () => this.Take(a), a == current.ActionId, Ui.Blue))
                .ToList();
            section.Cells.Add(Captioned(this.l.Takes, ChipRows(choices)));
        }
        return section;
    }

    void Take(string action)
    {
        this.keys.Take(action);
        this.page.RebuildPage();
    }

    string Name(string action) => action switch
    {
        CaptureActions.Window => this.l.ActionWindow,
        CaptureActions.Screen => this.l.ActionScreen,
        CaptureActions.Record => this.l.ActionRecord,
        CaptureActions.Text => this.l.ActionText,
        CaptureActions.Colour => this.l.ActionColour,
        _ => this.l.ActionArea
    };
}
