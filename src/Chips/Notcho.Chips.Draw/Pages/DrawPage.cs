using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Draw in Settings: tools added, a section for each (on or off, its colour, line, how long its drawings stay, its key,
/// and Remove for one that was added), and Clear with its one key.
/// </summary>
sealed class DrawPage : ChipSettingsPage
{
    readonly DrawService draw;
    readonly DrawPageLocalized l;
    SettingsPageHost page = null!;

    public DrawPage(DrawService draw, DrawPageLocalized l)
    {
        this.draw = draw;
        this.l = l;
    }

    public override string Id => DrawService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override int Order => 96;
    public override bool IsShown => this.draw.IsSupported;

    // Accessibility may have been allowed since: the system says nothing when it is.
    public override void Appearing(SettingsPageHost page) => this.draw.FollowKeys();

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.ToolsSection());
        foreach (var tool in this.draw.Tools)
            sections.Add(this.ToolSection(tool));
        sections.Add(this.ClearSection());
    }

    /// <summary>What tools are, Accessibility when keys need it, and a chip to add each kind.</summary>
    TableSection ToolsSection()
    {
        var section = Section(this.l.ToolsTitle, this.l.ToolsFooter);
        if (this.draw.HasKeys && !this.draw.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.draw.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                {
                    this.draw.FollowKeys();
                    this.page.RebuildPage();
                });
            }));
        }
        var adds = DrawService.Kinds
            .Select(k => Chip(this.KindName(k), () => this.Changed(() => this.draw.Add(k)), false, Ui.Blue, DrawTab.Symbol(k)))
            .ToList();
        section.Cells.Add(Captioned(this.l.AddTool, ChipRows(adds)));
        return section;
    }

    TableSection ToolSection(DrawToolEntry tool)
    {
        var id = tool.Id;
        var section = Section(this.draw.NameOf(tool, this.KindName), null);
        section.Cells.Add(Switch(this.l.On, DrawTab.Symbol(tool.Type), tool.Colour, tool.On, on => this.Changed(() => this.draw.Update(id, t => t with { On = on }))));
        if (!tool.On)
        {
            this.AddRemove(section, tool);
            return section;
        }
        var (colour, _) = ColorCell(this.l.Colour, tool.Colour, c => this.Changed(() => this.draw.Update(id, t => t with { Colour = c })), this.l.HexHint, DrawTab.Swatches);
        section.Cells.Add(colour);
        section.Cells.Add(StepperCell(this.l.Width, "lineweight", Ui.Blue, tool.Style.Width, DrawStyle.MinWidth, DrawStyle.MaxWidth, 1, this.l.Points, v => this.draw.Update(id, t => t with { Width = v })));
        section.Cells.Add(ChoiceCell(this.l.Keep, "pin.fill", Ui.Orange,
            [(DrawKeep.UntilReleased, this.l.UntilReleased), (DrawKeep.UntilCleared, this.l.UntilCleared)], tool.Keep,
            v => this.Changed(() => this.draw.Update(id, t => t with { Keep = v }))));
        if (this.draw.HasKeys)
            this.AddKey(section, DrawService.KeyOwner(id));
        this.AddRemove(section, tool);
        return section;
    }

    /// <summary>Remove, for a tool that was added: the four first ones are only turned off.</summary>
    void AddRemove(TableSection section, DrawToolEntry tool)
    {
        if (!tool.IsDefault)
            section.Cells.Add(Button(this.l.Remove, () => this.Changed(() => this.draw.Remove(tool.Id))));
    }

    /// <summary>Clear: only ever one, with one key.</summary>
    TableSection ClearSection()
    {
        var section = Section(this.l.ClearTitle, this.l.ClearFooter);
        section.Cells.Add(Switch(this.l.On, "trash", Ui.Red, this.draw.ClearOn, on => this.Changed(() => this.draw.SetClearOn(on))));
        if (this.draw.ClearOn && this.draw.HasKeys)
            this.AddKey(section, DrawService.ClearOwner);
        return section;
    }

    /// <summary>An owner's key: None, then every key the head offers that nobody else has.</summary>
    void AddKey(TableSection section, string owner)
    {
        var mac = OperatingSystem.IsMacOS();
        var current = KeyBinding.Find(this.draw.KeyFor(owner));
        var taken = this.draw.TakenFrom(owner);
        var chips = this.draw.Bindings
            .Where(b => b == current || !taken.Contains(b.Name))
            .Select(b => Chip(b.DisplayName(mac), () => this.Changed(() => this.draw.SetKey(owner, b.Name)), b == current, Ui.Blue))
            .Prepend(Chip(this.l.KeyOff, () => this.Changed(() => this.draw.SetKey(owner, "")), current == null, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.Key, ChipRows(chips)));
        if (current != null && taken.Contains(current.Name))
            section.Cells.Add(new LabelCell { Title = this.l.TakenFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
    }

    /// <summary>A change that adds, removes or reshapes cells: the page is built again after it.</summary>
    void Changed(Action change)
    {
        change();
        this.page.RebuildPage();
    }

    string KindName(DrawTool tool) => tool switch
    {
        DrawTool.Arrow => this.l.ArrowKey,
        DrawTool.Pen => this.l.PenKey,
        DrawTool.Circle => this.l.CircleKey,
        _ => this.l.RectangleKey
    };
}
