using System.Globalization;
using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Uptime in Settings: a box to add a watch by its address, then a section for each (its name, address, the text it must
/// have and how many days' warning its certificate gives, saved by its own Save; how often, at once; moved, checked or
/// removed). What's typed is never put to use until Save or Return.
/// </summary>
sealed class UptimePage : ChipSettingsPage
{
    readonly UptimeService uptime;
    readonly UptimePageLocalized l;
    /// <summary>The box a new watch's address is typed in, kept across rebuilds.</summary>
    static readonly SettingsForm adding = new();
    /// <summary>Each watch's form, by its id: kept across rebuilds, so a move or another watch's save keeps what's typed.</summary>
    static readonly Dictionary<string, SettingsForm> forms = [];
    /// <summary>Why the last address typed couldn't be used, by the watch it was for ("" for a new one).</summary>
    static readonly Dictionary<string, string> errors = [];
    SettingsPageHost page = null!;

    public UptimePage(UptimeService uptime, UptimePageLocalized l)
    {
        this.uptime = uptime;
        this.l = l;
    }

    public override string Id => UptimeService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override string? Symbol => "waveform.path.ecg";
    public override int Order => 105;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.AddSection());
        var all = this.uptime.Watches;
        for (var i = 0; i < all.Count; i++)
            sections.Add(this.WatchSection(all[i], i, all.Count));
    }

    /// <summary>What Uptime does, and the box to add a watch by its address.</summary>
    TableSection AddSection()
    {
        var section = Section(this.l.WatchesTitle, this.l.WatchesFooter);
        adding.Begin();
        section.Cells.Add(adding.Entry("address", this.l.AddWatch, "", this.l.AddressPlaceholder, typed =>
        {
            if (this.uptime.Add(typed, "", 5))
                errors.Remove("");
            else
                errors[""] = this.l.NotAnAddressFormat(typed);
        }));
        adding.AddSaveRow(section, this.page.RebuildPage);
        if (errors.TryGetValue("", out var error))
            section.Cells.Add(Problem(error));
        return section;
    }

    TableSection WatchSection(UptimeWatch watch, int index, int count)
    {
        var id = watch.Id;
        var assessment = this.uptime.Assess(watch);
        var section = Section(watch.Title, watch.Kind == UptimeKind.Certificate ? this.l.CertificateOnly : null);
        if (!forms.TryGetValue(id, out var form))
        {
            form = new SettingsForm();
            forms[id] = form;
        }
        form.Begin();
        section.Cells.Add(form.Entry("name", this.l.Name, watch.Name, watch.Host, name => this.uptime.Update(id, w => w with { Name = name })));
        section.Cells.Add(form.Entry("address", this.l.Address, watch.Target, this.l.AddressPlaceholder, typed =>
        {
            if (UptimeWatch.Normalise(typed) is { } target)
            {
                errors.Remove(id);
                this.uptime.Update(id, w => w with { Target = target });
            }
            else
            {
                errors[id] = this.l.NotAnAddressFormat(typed);
            }
        }));
        if (watch.Kind == UptimeKind.Page)
            section.Cells.Add(form.Entry("contains", this.l.MustContain, watch.Contains, this.l.MustContainPlaceholder, text => this.uptime.Update(id, w => w with { Contains = text })));
        if (watch.HasCertificate)
            section.Cells.Add(form.Entry("warn", this.l.WarnDays, watch.WarnDays.ToString(CultureInfo.CurrentCulture), UptimeWatch.DefaultWarnDays.ToString(CultureInfo.CurrentCulture), text =>
            {
                var days = Int32.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var n) ? Math.Clamp(n, 0, 365) : UptimeWatch.DefaultWarnDays;
                this.uptime.Update(id, w => w with { WarnDays = days });
            }));
        form.AddSaveRow(section, this.page.RebuildPage);
        if (errors.TryGetValue(id, out var error))
            section.Cells.Add(Problem(error));

        var intervals = UptimeWatch.Intervals.Select(m => (m, this.l.EveryMinutesFormat(m))).ToList();
        section.Cells.Add(ChoiceCell(this.l.HowOften, "clock", Ui.Blue, intervals, UptimeWatch.Interval(watch.EveryMinutes),
            minutes => this.Changed(() => this.uptime.Update(id, w => w with { EveryMinutes = minutes }))));

        var actions = new List<View>
        {
            Chip(this.l.CheckNow, () => this.uptime.CheckNow(id), false, UptimeTab.Tint(assessment.Health), "arrow.clockwise")
        };
        if (index > 0)
            actions.Add(Chip(this.l.MoveUp, () => this.Changed(() => this.uptime.Move(id, -1)), false, Ui.Blue, "chevron.up"));
        if (index < count - 1)
            actions.Add(Chip(this.l.MoveDown, () => this.Changed(() => this.uptime.Move(id, 1)), false, Ui.Blue, "chevron.down"));
        actions.Add(Chip(this.l.Remove, () => this.Changed(() =>
        {
            forms.Remove(id);
            errors.Remove(id);
            this.uptime.Remove(id);
        }), false, Ui.Red, "trash"));
        section.Cells.Add(new CustomCell { IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(0, 6), WidthRequest = CellContentWidth, Content = ChipRows(actions) } });
        return section;
    }

    static LabelCell Problem(string text)
        => new() { Title = text, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false };

    /// <summary>A change that adds, removes or moves sections, the page built again after (what's typed stays unsaved in its form).</summary>
    void Changed(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
