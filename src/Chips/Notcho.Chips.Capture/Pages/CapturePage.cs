using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>Capture's key: the key that takes a screenshot from any app, and what it takes. Only where the head can watch a key.</summary>
sealed class CapturePage : ChipSettingsPage
{
    readonly CaptureChoices settings;
    readonly CaptureKeyService keys;
    readonly CapturePageLocalized l;
    SettingsPageHost page = null!;

    public CapturePage(CaptureChoices settings, CaptureKeyService keys, Notcho.Pages.CapturePageLocalized l)
    {
        this.settings = settings;
        this.keys = keys;
        this.l = l;
    }

    public override string Id => "Capture";
    public override string Title => this.l.Capture;
    public override string Keywords => this.l.Keywords;
    public override int Order => 145;
    public override bool IsShown => this.keys.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // Accessibility may have been allowed since: watch for the key now if so.
        this.keys.Follow();
        sections.Add(this.KeySection());
    }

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
        _ => this.l.ActionArea
    };
}
