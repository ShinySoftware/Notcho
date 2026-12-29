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
/// Uptime in Settings: the kind of watch to add (a page, a port, a name, a ping or a certificate alone) and a box for its
/// address, then a section for each watch (its name, address, the text a page must have or the address a name must
/// resolve to, and how many days' warning its certificate gives, saved by its own Save; its kind and how often, at once;
/// moved, checked or removed). What's typed is never put to use until Save or Return.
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

    /// <summary>
    /// The kind a new watch is added as: picked here, or by the tab's chip for it before it opens this page. Kept while
    /// Notcho runs, as the boxes are; never a setting.
    /// </summary>
    internal static UptimeKind AddKind { get; set; } = UptimeKind.Page;

    readonly UptimeChipLocalized words;

    public UptimePage(UptimeService uptime, UptimePageLocalized l, UptimeChipLocalized words)
    {
        this.uptime = uptime;
        this.l = l;
        this.words = words;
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

    /// <summary>What Uptime does, the kind of watch to add, and the box for its address.</summary>
    TableSection AddSection()
    {
        var section = Section(this.l.WatchesTitle, this.l.WatchesFooter);
        section.Cells.Add(this.KindCell(this.l.AddKind, AddKind, kind => this.Changed(() =>
        {
            AddKind = kind;
            errors.Remove("");
        })));
        adding.Begin();
        var kind = AddKind;
        section.Cells.Add(adding.Entry("address", this.l.AddWatch, "", this.Placeholder(kind), typed =>
        {
            if (this.uptime.Add(typed, "", 5, kind))
                errors.Remove("");
            else
                errors[""] = this.NotUsable(typed, kind);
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
        var section = Section(watch.Title, this.Footer(watch.Kind));
        if (!forms.TryGetValue(id, out var form))
        {
            form = new SettingsForm();
            forms[id] = form;
        }
        // Its kind acts at once, as a choice does: the target is kept as the new kind has it (an address's host for a name),
        // or, when it can't be one, the kind stays and the page says why.
        section.Cells.Add(this.KindCell(this.l.Checks, watch.Kind, kind => this.Changed(() =>
        {
            if (UptimeWatch.Normalise(watch.Target, kind) is { } kept)
            {
                errors.Remove(id);
                forms.Remove(id);
                this.uptime.Update(id, w => w with { Kind = kind, Target = kept });
            }
            else
            {
                errors[id] = this.NotUsable(watch.Target, kind);
            }
        })));
        form.Begin();
        section.Cells.Add(form.Entry("name", this.l.Name, watch.Name, watch.Kind == UptimeKind.Tcp ? watch.Target : watch.Host, name => this.uptime.Update(id, w => w with { Name = name })));
        section.Cells.Add(form.Entry("address", this.l.Address, watch.Target, this.Placeholder(watch.Kind), typed =>
        {
            if (UptimeWatch.Normalise(typed, watch.Kind) is { } target)
            {
                errors.Remove(id);
                this.uptime.Update(id, w => w with { Target = target });
            }
            else
            {
                errors[id] = this.NotUsable(typed, watch.Kind);
            }
        }));
        if (watch.Kind == UptimeKind.Page)
            section.Cells.Add(form.Entry("contains", this.l.MustContain, watch.Contains, this.l.MustContainPlaceholder, text => this.uptime.Update(id, w => w with { Contains = text })));
        if (watch.Kind == UptimeKind.Dns)
            section.Cells.Add(form.Entry("expect", this.l.ResolvesTo, watch.Contains, this.l.ResolvesToPlaceholder, text =>
            {
                if (UptimeRules.IsExpectedAddress(text))
                {
                    errors.Remove(id);
                    this.uptime.Update(id, w => w with { Contains = text.Trim() });
                }
                else
                {
                    errors[id] = this.l.NotAnIpFormat(text.Trim());
                }
            }));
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

    /// <summary>A choice of every kind of watch, in <see cref="UptimeWatch.Kinds"/>' order, acting at once.</summary>
    CustomCell KindCell(string title, UptimeKind value, Action<UptimeKind> picked)
    {
        var kinds = UptimeWatch.Kinds.Select(k => (k, UptimeWords.KindName(this.words, k))).ToList();
        return ChoiceCell(title, UptimeWords.Symbol(value), Ui.Green, kinds, value, picked);
    }

    /// <summary>What the address box shows before anything's typed, for the kind.</summary>
    string Placeholder(UptimeKind kind) => kind switch
    {
        UptimeKind.Tcp => this.l.PortPlaceholder,
        UptimeKind.Certificate => this.l.CertificatePlaceholder,
        UptimeKind.Dns or UptimeKind.Ping => this.l.HostPlaceholder,
        _ => this.l.AddressPlaceholder
    };

    /// <summary>Why what's typed can't be a watch of the kind.</summary>
    string NotUsable(string typed, UptimeKind kind) => kind switch
    {
        UptimeKind.Tcp or UptimeKind.Certificate => this.l.NotAHostAndPortFormat(typed.Trim()),
        UptimeKind.Dns or UptimeKind.Ping => this.l.NotAHostFormat(typed.Trim()),
        _ => this.l.NotAnAddressFormat(typed.Trim())
    };

    /// <summary>What a watch of the kind checks, under its section; nothing for a page, which says it in its boxes.</summary>
    string? Footer(UptimeKind kind) => kind switch
    {
        UptimeKind.Certificate => this.l.CertificateOnly,
        UptimeKind.Tcp => this.l.PortFooter,
        UptimeKind.Dns => this.l.NameFooter,
        UptimeKind.Ping => this.l.PingFooter,
        _ => null
    };

    static LabelCell Problem(string text)
        => new() { Title = text, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false };

    /// <summary>A change that adds, removes or moves sections, the page built again after (what's typed stays unsaved in its form).</summary>
    void Changed(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
