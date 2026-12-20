using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>Menu Bar in Settings: the dividers, the arrow, hiding again, the key, the colour behind it, and the space between items.</summary>
sealed class MenuBarPage : ChipSettingsPage
{
    static readonly double[] RehideChoices = [0, 5, 10, 15, 30, 60];
    static readonly double[] SpacingChoices = [-1, 0, 2, 4, 6, 8, 10, 12, 16];
    static readonly double[] OpacityChoices = [0.25, 0.4, 0.55, 0.7, 0.9, 1];
    /// <summary>Borders Settings offers: none, a faint white line, a bright one, and a dark one for light colours.</summary>
    static readonly string[] BorderChoices = ["", "#40FFFFFF", "#CCFFFFFF", "#33000000"];

    readonly MenuBarService menuBar;
    readonly MenuBarLookService look;
    readonly MenuBarSettings settings;
    readonly MenuBarPageLocalized l;
    SettingsPageHost page = null!;

    public MenuBarPage(MenuBarService menuBar, MenuBarLookService look, MenuBarSettings settings, MenuBarPageLocalized l)
    {
        this.menuBar = menuBar;
        this.look = look;
        this.settings = settings;
        this.l = l;
    }

    public override string Id => MenuBarService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override int Order => 95;
    /// <summary>Part of the plate: its sections go on Settings ▸ Plate, after the top of the screen's (Core's page id, stored).</summary>
    public override string? FoldsInto => "Plate";
    public override bool IsShown => this.menuBar.IsSupported || this.look.IsSupported;

    public override void Appearing(SettingsPageHost page)
    {
        // Accessibility may have been allowed since: the system says nothing when it is.
        this.menuBar.Follow();
        this.menuBar.Changed += this.OnChanged;
        this.menuBar.CoveredChanged += this.OnChanged;
        // A new wallpaper can turn the menu bar's text dark or light, and the look's readability with it.
        this.look.TextChanged += this.OnChanged;
    }

    public override void Disappearing()
    {
        this.menuBar.Changed -= this.OnChanged;
        this.menuBar.CoveredChanged -= this.OnChanged;
        this.look.TextChanged -= this.OnChanged;
    }

    void OnChanged(object? sender, EventArgs e) => this.page?.Dispatcher.Dispatch(() => this.page.RebuildPage());

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // A top plate over the menu bar is where its items and look are now: only the key is still the page's.
        if (this.menuBar.IsCovered)
        {
            sections.Add(this.CoveredSection());
            if (this.menuBar.HasKey)
                sections.Add(this.KeySection());
            return;
        }
        if (this.menuBar.IsSupported)
            sections.Add(this.HideSection());
        if (this.menuBar.IsSupported && this.menuBar.HasKey)
            sections.Add(this.KeySection());
        if (this.look.IsSupported)
            sections.Add(this.LookSection());
        if (this.menuBar.IsSupported)
            sections.Add(this.SpacingSection());
    }

    /// <summary>Says the top plate covers the menu bar, so what was this page's is the plate's above it.</summary>
    TableSection CoveredSection()
    {
        var section = Section(this.l.Title, this.l.CoveredFooter);
        section.Cells.Add(new LabelCell { Title = this.l.CoveredTitle, Description = this.l.Covered, IconSource = Ui.SymbolSource("menubar.rectangle", 16, Ui.Teal), IsSelectable = false });
        return section;
    }

    TableSection HideSection()
    {
        var s = this.settings;
        var section = Section(this.l.Title, this.l.HideFooter);
        if (!this.menuBar.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.menuBar.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                {
                    this.menuBar.Follow();
                    this.page.RebuildPage();
                });
            }));
        }
        section.Cells.Add(Switch(this.l.HideItems, "menubar.rectangle", Ui.Teal, s.MenuBarEnabled, v => s.MenuBarEnabled = v));
        section.Cells.Add(Switch(this.l.ShowArrow, "chevron.left", Ui.Blue, s.MenuBarShowArrow, v => s.MenuBarShowArrow = v));
        var rehide = RehideChoices
            .Select(v => Chip(v == 0 ? this.l.Never : this.l.SecondsFormat(v), () =>
            {
                s.MenuBarRehideSeconds = v;
                this.page.RebuildPage();
            }, Math.Abs(s.MenuBarRehideSeconds - v) < 0.5, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.HideAgain, ChipRows(rehide)));
        return section;
    }

    TableSection KeySection()
    {
        var section = Section(this.l.KeyTitle, this.l.KeyFooter);
        var mac = OperatingSystem.IsMacOS();
        var current = KeyBinding.Find(this.settings.MenuBarKey);
        var taken = this.menuBar.Taken;
        var offered = this.menuBar.Bindings.Where(b => b == current || !taken.Contains(b.Name));
        var chips = offered
            .Select(b => Chip(b.DisplayName(mac), () => this.PickKey(b.Name), b == current, Ui.Blue))
            .Prepend(Chip(this.l.KeyOff, () => this.PickKey(""), current == null, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.Key, ChipRows(chips)));
        if (current != null && taken.Contains(current.Name))
            section.Cells.Add(new LabelCell { Title = this.l.TakenFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
        return section;
    }

    void PickKey(string name)
    {
        this.settings.MenuBarKey = name;
        this.page.RebuildPage();
    }

    TableSection LookSection()
    {
        var s = this.settings;
        var text = this.look.TextIsLight switch
        {
            true => this.l.TextLight,
            false => this.l.TextDark,
            _ => ""
        };
        var section = Section(this.l.LookTitle, $"{this.l.LookFooter} {text}".Trim());
        section.Cells.Add(Switch(this.l.ColourMenuBar, "paintbrush.fill", Ui.Pink, s.MenuBarLookOn, v =>
        {
            s.MenuBarLookOn = v;
            this.page.RebuildPage();
        }));

        // The presets that suit the text macOS draws now come first.
        var matching = this.look.Matching;
        var presets = MenuBarLookService.Presets
            .OrderBy(p => this.look.TextIsLight is { } light && p.ForLightText != light)
            .Select(p => Chip(this.PresetName(p.Id), () =>
            {
                this.look.Use(p);
                this.page.RebuildPage();
            }, s.MenuBarLookOn && p == matching, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.Presets, ChipRows(presets)));
        if (!s.MenuBarLookOn)
            return section;

        if (this.look.IsHardToRead == true)
            section.Cells.Add(new LabelCell { Title = this.l.HardToReadTitle, Description = this.look.TextIsLight == true ? this.l.HardToReadLight : this.l.HardToReadDark, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });

        var fill = this.look.Fill;
        section.Cells.Add(ChoiceCell(this.l.Fill, "paintpalette.fill", Ui.Orange,
            [(MenuBarFill.Glass, this.l.FillGlass), (MenuBarFill.Colour, this.l.OneColour), (MenuBarFill.Gradient, this.l.Gradient), (MenuBarFill.Clear, this.l.FillClear)], fill, v =>
            {
                s.MenuBarLookFill = v.ToString();
                this.page.RebuildPage();
            }));
        // Clear has no colour, shape, border or shadow to choose: only what it needs to show the wallpaper as it is.
        if (fill == MenuBarFill.Clear)
        {
            section.Cells.Add(new LabelCell { Title = this.l.ClearTitle, Description = this.l.ClearNote, IconSource = Ui.SymbolSource("photo", 16, Ui.Teal), IsSelectable = false });
            return section;
        }
        var fromTitle = fill switch
        {
            MenuBarFill.Gradient => this.l.LeftColour,
            MenuBarFill.Glass => this.l.Tint,
            _ => this.l.Colour
        };
        var (from, _) = ColorCell(fromTitle, Hex(s.MenuBarLookFrom), c => this.SetColour(c, true), this.l.HexHint, MenuBarLookService.Swatches);
        section.Cells.Add(from);
        if (fill == MenuBarFill.Gradient)
        {
            var (to, _) = ColorCell(this.l.RightColour, Hex(s.MenuBarLookTo), c => this.SetColour(c, false), this.l.HexHint, MenuBarLookService.Swatches);
            section.Cells.Add(to);
        }
        var opacity = OpacityChoices
            .Select(v => Chip($"{v * 100:0}%", () =>
            {
                s.MenuBarLookOpacity = v;
                this.page.RebuildPage();
            }, Math.Abs(s.MenuBarLookOpacity - v) < 0.01, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.Opacity, ChipRows(opacity)));

        section.Cells.Add(ChoiceCell(this.l.Shape, "capsule.fill", Ui.Teal,
            [(nameof(MenuBarShape.Fit), this.l.ShapeFit), (nameof(MenuBarShape.Split), this.l.ShapeSplit), (nameof(MenuBarShape.Rounded), this.l.ShapeRounded), (nameof(MenuBarShape.Full), this.l.ShapeFull)],
            s.MenuBarLookShape, v =>
            {
                s.MenuBarLookShape = v;
                this.page.RebuildPage();
            }));
        section.Cells.Add(ChoiceCell(this.l.Border, "square.dashed", Ui.Indigo,
            BorderChoices.Zip([this.l.BorderNone, this.l.BorderSubtle, this.l.BorderBright, this.l.BorderDark]).Select(b => (b.First, b.Second)).ToList(),
            BorderChoices.FirstOrDefault(b => String.Equals(b, s.MenuBarLookBorder, StringComparison.OrdinalIgnoreCase)) ?? s.MenuBarLookBorder, v =>
            {
                s.MenuBarLookBorder = v;
                this.page.RebuildPage();
            }));
        section.Cells.Add(Switch(this.l.Shadow, "shadow", Ui.Purple, s.MenuBarLookShadow, v =>
        {
            s.MenuBarLookShadow = v;
            this.page.RebuildPage();
        }));
        return section;
    }

    void SetColour(Color colour, bool left)
    {
        var hex = colour.ToArgbHex();
        if (left)
            this.settings.MenuBarLookFrom = hex;
        else
            this.settings.MenuBarLookTo = hex;
        // The readability warning and the preset chips follow the colour.
        this.page.RebuildPage();
    }

    static Color Hex(string hex) => NotchFill.TryColor(hex, out var colour) ? colour : Colors.Black;

    string PresetName(string id) => id switch
    {
        "Clear" => this.l.PresetClear,
        "Glass" => this.l.PresetGlass,
        "Frost" => this.l.PresetFrost,
        "Black" => this.l.PresetBlack,
        "Midnight" => this.l.PresetMidnight,
        "Aurora" => this.l.PresetAurora,
        "Sunset" => this.l.PresetSunset,
        "Nacho" => this.l.PresetNacho,
        "Graphite" => this.l.PresetGraphite,
        "Paper" => this.l.PresetPaper,
        "Peach" => this.l.PresetPeach,
        _ => id
    };

    TableSection SpacingSection()
    {
        var s = this.settings;
        var section = Section(this.l.SpacingTitle, this.l.SpacingFooter);
        var chips = SpacingChoices
            .Select(v => Chip(v < 0 ? this.l.SpacingDefault : $"{v:0}", () =>
            {
                s.MenuBarSpacing = v;
                this.page.RebuildPage();
            }, Math.Abs(s.MenuBarSpacing - v) < 0.5, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(this.l.Spacing, ChipRows(chips)));
        return section;
    }
}
