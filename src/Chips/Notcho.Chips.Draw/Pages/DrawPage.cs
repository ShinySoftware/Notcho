using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Draw in Settings: tools added, a section for each (on or off, its colour, line, how long its drawings stay, its key,
/// and Remove for one that was added; a pointer tool's size instead of its line, nothing to keep, and whether its key is
/// held or pressed on and off; the magnifier's lens too; the ruler's line, and its key held or pressed as a pointer tool's), Clear with its one key, and showing keys and clicks.
/// </summary>
sealed class DrawPage : ChipSettingsPage
{
    readonly DrawService draw;
    readonly DrawPageLocalized l;
    SettingsPageHost page = null!;

    readonly DrawSettings settings;

    public DrawPage(DrawService draw, DrawSettings settings, DrawPageLocalized l)
    {
        this.draw = draw;
        this.settings = settings;
        this.l = l;
    }

    public override string Id => DrawService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    public override bool ShowsInPanel => true;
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
        sections.Add(this.ShowInputSection());
        sections.Add(this.PhonesSection());
    }

    /// <summary>The Deck's Draw page: paired phones drawing and pointing with these tools, or not.</summary>
    TableSection PhonesSection()
    {
        var section = Section(this.l.PhonesTitle, this.l.PhonesFooter);
        section.Cells.Add(Switch(this.l.On, "iphone", Ui.Blue, this.settings.DrawFromPhones, on => this.settings.DrawFromPhones = on));
        return section;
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
        var adds = this.draw.KindsHere
            .Select(k => Chip(this.KindName(k), () => this.Changed(() => this.draw.Add(k)), false, Ui.Blue, DrawTab.Symbol(k)))
            .ToList();
        section.Cells.Add(Captioned(this.l.AddTool, ChipRows(adds)));
        return section;
    }

    /// <summary>
    /// A tool: on or off, then while on its colour (where what it shows has one), its size, how long its drawings stay (a
    /// drawing tool's; a pointer tool or the ruler leaves nothing, and its footer says so), its key, and Remove.
    /// </summary>
    TableSection ToolSection(DrawToolEntry tool)
    {
        var id = tool.Id;
        var section = Section(this.draw.NameOf(tool, this.KindName), this.Note(tool));
        section.Cells.Add(Switch(this.l.On, DrawTab.Symbol(tool.Type), tool.Type.HasColour() ? tool.Colour : Ui.Blue, tool.On, on => this.Changed(() => this.draw.Update(id, t => t with { On = on }))));
        if (!tool.On)
        {
            this.AddRemove(section, tool);
            return section;
        }
        if (tool.Type.HasColour())
        {
            var (colour, _) = ColorCell(this.l.Colour, tool.Colour, c => this.Changed(() => this.draw.Update(id, t => t with { Colour = c })), this.l.HexHint, DrawTab.Swatches);
            section.Cells.Add(colour);
        }
        if (tool.Type.HasSize())
            section.Cells.Add(this.SizeCell(tool));
        if (tool.Type == DrawTool.Magnifier)
        {
            var lens = PointerTools.Lens;
            section.Cells.Add(StepperCell(this.l.Lens, "circle", Ui.Blue, tool.Style.Lens, lens.Min, lens.Max, lens.Step, this.l.Points, v => this.draw.Update(id, t => t with { Lens = v })));
        }
        if (!tool.LeavesNothing)
        {
            section.Cells.Add(ChoiceCell(this.l.Keep, "pin.fill", Ui.Orange,
                [(DrawKeep.UntilReleased, this.l.UntilReleased), (DrawKeep.UntilCleared, this.l.UntilCleared)], tool.Keep,
                v => this.Changed(() => this.draw.Update(id, t => t with { Keep = v }))));
        }
        if (tool.Type.SeesScreen() && !this.draw.CanMagnify)
            this.AddMagnifierAccess(section, tool.Type);
        if (this.draw.HasKeys)
        {
            this.AddKey(section, DrawService.KeyOwner(id));
            // Finding the pointer plays at each press: its key is never held or toggled.
            if (tool.LeavesNothing && !tool.Type.PlaysOnce())
            {
                section.Cells.Add(ChoiceCell(this.l.KeyPress, "keyboard", Ui.Blue,
                    [(false, this.l.KeyHeld), (true, this.l.KeyToggles)], tool.Toggles,
                    v => this.Changed(() => this.draw.Update(id, t => t with { Toggles = v }))));
            }
        }
        this.AddRemove(section, tool);
        return section;
    }

    /// <summary>
    /// What a pointer tool's section says beneath it: how it shows and that it leaves nothing, and for the magnifier, how
    /// scrolling zooms it and sizes it and how its key pins it (and on a Mac, that the app below may scroll as well). The
    /// ruler's says what it measures, in what, and that Shift keeps it level or upright.
    /// </summary>
    string? Note(DrawToolEntry tool)
    {
        if (tool.Type == DrawTool.Ruler)
            return this.l.RulerNote;
        if (tool.Type == DrawTool.Locate)
            return this.l.LocateNote;
        if (tool.Type.IsCelebration())
            return this.l.CelebrationNote;
        if (tool.Type == DrawTool.Steps)
            return this.l.StepsNote;
        if (tool.Type == DrawTool.Blur)
            return this.l.BlurNote;
        if (tool.Type == DrawTool.Text)
            return this.l.TextNote;
        if (tool.Type != DrawTool.Magnifier)
            return tool.FollowsPointer ? this.l.PointerNote : null;
        var mac = OperatingSystem.IsMacOS();
        var note = this.l.MagnifierNoteFormat(mac ? "⌥" : "Ctrl");
        return mac ? $"{note} {this.l.ScrollGoesThrough}" : note;
    }

    /// <summary>The zooms the magnifier offers: a few steps, rather than a stepper that shows only whole numbers. Scrolling over it reaches any between.</summary>
    static readonly double[] Zooms = [1.5, 2, 2.5, 3, 4, 5, 6];

    /// <summary>A tool's one size: a drawing tool's line (the ruler's too), the spotlight's radius, the magnifier's zoom, the laser's dot.</summary>
    CustomCell SizeCell(DrawToolEntry tool)
    {
        var id = tool.Id;
        var size = PointerTools.Size(tool.Type);
        var value = tool.Style.Width;
        void Set(double v) => this.draw.Update(id, t => t with { Width = v });
        return tool.Type switch
        {
            DrawTool.Magnifier => ChoiceCell(this.l.Zoom, "plus.magnifyingglass", Ui.Blue,
                Zooms.Select(z => (z, $"{z:0.#}×")).ToList(), Zooms.MinBy(z => Math.Abs(z - value)), Set),
            DrawTool.Spotlight => StepperCell(this.l.Radius, "circle", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set),
            DrawTool.Steps => StepperCell(this.l.Radius, "list.number", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set),
            DrawTool.Text => StepperCell(this.l.TextSize, "textformat.size", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set),
            DrawTool.Blur => StepperCell(this.l.PixelSize, "eye.slash", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set),
            DrawTool.Locate => StepperCell(this.l.Radius, "scope", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set),
            DrawTool.Laser => StepperCell(this.l.Dot, "circle", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set),
            _ => StepperCell(this.l.Width, "lineweight", Ui.Blue, value, size.Min, size.Max, size.Step, this.l.Points, Set)
        };
    }

    /// <summary>The magnifier can't see the screen yet: why, and the way to allow it.</summary>
    void AddMagnifierAccess(TableSection section, DrawTool tool)
    {
        var blur = tool == DrawTool.Blur;
        section.Cells.Add(new LabelCell { Title = blur ? this.l.BlurAccessTitle : this.l.MagnifierAccessTitle, Description = blur ? this.l.BlurAccess : this.l.MagnifierAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
        section.Cells.Add(Button(this.l.AllowScreen, () => _ = this.AllowScreenAsync()));
    }

    async Task AllowScreenAsync()
    {
        await this.draw.RequestMagnifierAccessAsync();
        // The system says nothing when it's allowed: look again in a moment.
        this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), this.page.RebuildPage);
    }

    /// <summary>Showing keys and clicks: one switch, not a tool, so no key; and why keys aren't shown yet when they aren't.</summary>
    TableSection ShowInputSection()
    {
        var section = Section(this.l.ShowInputTitle, this.l.ShowInputFooter);
        section.Cells.Add(Switch(this.l.On, "keyboard", Ui.Pink, this.draw.ShowInputOn, on => this.Changed(() => this.draw.SetShowInput(on))));
        if (this.draw.ShowInputOn && this.draw.HasKeys && !this.draw.IsShowingKeys)
            section.Cells.Add(new LabelCell { Title = this.l.KeysNotShown, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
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
        DrawTool.Spotlight => this.l.SpotlightKey,
        DrawTool.Magnifier => this.l.MagnifierKey,
        DrawTool.Laser => this.l.LaserKey,
        DrawTool.Ruler => this.l.RulerKey,
        DrawTool.Locate => this.l.LocateKey,
        DrawTool.Highlighter => this.l.HighlighterKey,
        DrawTool.Steps => this.l.StepsKey,
        DrawTool.Blur => this.l.BlurKey,
        DrawTool.Text => this.l.TextKey,
        DrawTool.Confetti => this.l.ConfettiKey,
        DrawTool.Nachos => this.l.NachosKey,
        DrawTool.Fireworks => this.l.FireworksKey,
        _ => this.l.RectangleKey
    };
}
