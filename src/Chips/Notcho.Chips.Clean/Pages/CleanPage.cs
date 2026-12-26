using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Clean in Settings: Accessibility while a Mac hasn't allowed it (nothing can be blocked without), a button for each mode
/// (there's no tab), and how long a clean lasts, with what can't be blocked on this computer beneath.
/// </summary>
sealed class CleanPage : ChipSettingsPage
{
    readonly CleanService clean;
    readonly CleanPageLocalized l;
    readonly CleanChipLocalized names;

    public CleanPage(CleanService clean, CleanPageLocalized l, CleanChipLocalized names)
    {
        this.clean = clean;
        this.l = l;
        this.names = names;
    }

    public override string Id => CleanService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override bool ShowsInPanel => true;
    public override int Order => 97;
    public override bool IsShown => this.clean.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        if (!this.clean.IsTrusted)
            sections.Add(this.AccessSection(page));
        sections.Add(this.StartSection());
        sections.Add(this.LengthSection());
    }

    /// <summary>A button for each mode, starting that clean at once, as its quick tool and its deck key do.</summary>
    TableSection StartSection()
    {
        var section = Section(this.l.StartTitle, this.l.StartFooter);
        foreach (var mode in CleanModes.All)
            section.Cells.Add(Button(CleanLook.Name(mode, this.names), () => this.clean.Toggle(mode)).Named($"clean.{mode.ToString().ToLowerInvariant()}"));
        return section;
    }

    /// <summary>Why Accessibility is needed, and the way to allow it; the page looks again a moment later, as the system says nothing.</summary>
    TableSection AccessSection(SettingsPageHost page)
    {
        var section = Section(this.l.AccessTitle, null);
        section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
        section.Cells.Add(Button(this.l.AllowAccess, () =>
        {
            this.clean.RequestTrust();
            page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), page.RebuildPage);
        }));
        return section;
    }

    /// <summary>How long a clean lasts: the tab's lengths, the nearest picked when what's stored isn't one of them.</summary>
    TableSection LengthSection()
    {
        var section = Section(this.l.CleanTitle, OperatingSystem.IsMacOS() ? this.l.FooterMac : this.l.FooterWindows);
        var current = this.clean.Duration;
        var picked = CleanSession.Durations.MinBy(d => Math.Abs((d - current).TotalSeconds));
        var choices = CleanSession.Durations.Select(d => (d, this.Length(d))).ToList();
        section.Cells.Add(ChoiceCell(this.l.Length, "timer", Ui.Blue, choices, picked, d => this.clean.Duration = d));
        return section;
    }

    string Length(TimeSpan length) => length.TotalSeconds < 60
        ? this.l.SecondsFormat(length.TotalSeconds)
        : this.l.MinutesFormat(length.TotalMinutes);
}
