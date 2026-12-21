using System.Globalization;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Decorations' page: when they're up and which, how they look, celebrations and their keys, and where on this
/// computer's screens.
/// </summary>
sealed class DecorPage : ChipSettingsPage
{
    readonly DecorSettings settings;
    readonly DecorService decor;
    readonly DecorPageLocalized l;
    SettingsPageHost page = null!;

    public DecorPage(DecorSettings settings, DecorService decor, DecorPageLocalized l)
    {
        this.settings = settings;
        this.decor = decor;
        this.l = l;
    }

    public const string PageId = "Decor";

    public override string Id => PageId;
    public override string Title => this.l.Decorations;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override bool ShowsInPanel => true;
    public override int Order => 90;
    public override string? Symbol => "sparkles";

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.WhenSection());
        sections.Add(this.LookSection());
        if (this.decor.CanCelebrate)
        {
            sections.Add(this.CelebrationsSection());
            if (this.decor.HasKeys && this.decor.CelebrationsOn.Count > 0)
                sections.Add(this.KeysSection());
        }
        sections.Add(this.ComputerSection());
    }

    string Name(DecorTheme theme) => ThemeName(this.l, theme);

    /// <summary>A theme's name, in the language Notcho shows: here and on the tab.</summary>
    internal static string ThemeName(DecorPageLocalized l, DecorTheme theme) => theme switch
    {
        DecorTheme.Notcho => l.Notcho,
        DecorTheme.NewYear => l.NewYear,
        DecorTheme.Spooky => l.Spooky,
        DecorTheme.Winter => l.Winter,
        DecorTheme.Hearts => l.Hearts,
        DecorTheme.Party => l.Party,
        _ => l.Holiday
    };

    string Season(DecorTheme theme) => theme switch
    {
        DecorTheme.Notcho => this.l.NotchoSeason,
        DecorTheme.NewYear => this.l.NewYearSeason,
        DecorTheme.Spooky => this.l.SpookySeason,
        DecorTheme.Winter => this.l.WinterSeason,
        DecorTheme.Hearts => this.l.HeartsSeason,
        DecorTheme.Party => this.l.PartySeason,
        _ => this.l.HolidaySeason
    };

    internal static string ThemeSymbol(DecorTheme theme) => theme switch
    {
        DecorTheme.Notcho => "drop.fill",
        DecorTheme.NewYear => "sparkles",
        DecorTheme.Spooky => "moon.fill",
        DecorTheme.Winter => "cloud.snow.fill",
        DecorTheme.Hearts => "heart",
        DecorTheme.Party => "star.fill",
        _ => "lightbulb.fill"
    };

    string Status() => StatusOf(this.decor, this.settings, this.l);

    /// <summary>What's up now, or why nothing is: here and on the tab.</summary>
    internal static string StatusOf(DecorService decor, DecorSettings settings, DecorPageLocalized l)
    {
        if (decor.Theme is not { } theme)
            return settings.DecorSchedule == DecorSchedule.Off ? "" : l.NothingInSeason;
        if (decor.SteppedAside)
            return l.SteppedAside;
        var up = l.NowUpFormat(ThemeName(l, theme));
        return decor.IsStill ? $"{up} {l.HeldStill}" : up;
    }

    TableSection WhenSection()
    {
        var footer = String.Join(" ", new[] { this.l.WhenFooter, this.Status() }.Where(s => s.Length > 0));
        var section = Section(this.l.When, footer);
        View Schedule(string name, DecorSchedule schedule, string symbol) => Chip(name, () => this.Set(() => this.settings.DecorSchedule = schedule), this.settings.DecorSchedule == schedule, Ui.Blue, symbol);
        section.Cells.Add(Captioned(this.l.When, ChipRows(
        [
            Schedule(this.l.Off, DecorSchedule.Off, "xmark"),
            Schedule(this.l.Seasons, DecorSchedule.Seasons, "calendar"),
            Schedule(this.l.Always, DecorSchedule.Always, "infinity")
        ])));

        if (this.settings.DecorSchedule == DecorSchedule.Always)
        {
            View Pick(DecorTheme theme) => Chip(this.Name(theme), () => this.Set(() => this.settings.DecorTheme = theme), this.settings.DecorTheme == theme, Ui.Green, ThemeSymbol(theme));
            section.Cells.Add(Captioned(this.l.Theme, ChipRows(Enum.GetValues<DecorTheme>().Select(Pick))));
        }
        else if (this.settings.DecorSchedule == DecorSchedule.Seasons)
        {
            var off = this.settings.DecorSeasonsOff;
            View Toggle(DecorTheme theme) => Chip($"{this.Name(theme)} · {this.Season(theme)}", () => this.Set(() =>
            {
                var now = this.settings.DecorSeasonsOff.ToHashSet();
                if (!now.Remove(theme))
                    now.Add(theme);
                this.settings.DecorSeasonsOff = now;
            }), !off.Contains(theme), Ui.Green, ThemeSymbol(theme));
            section.Cells.Add(Captioned(this.l.Themes, ChipRows(Enum.GetValues<DecorTheme>().Select(Toggle)), this.l.ThemesNote));
            section.Cells.Add(this.BirthdayCell());
        }
        return section;
    }

    /// <summary>The birthday the party comes out on: a month and a day, or none.</summary>
    CustomCell BirthdayCell()
    {
        var saved = DecorSettings.ReadBirthday(this.settings.DecorBirthday);
        var months = CultureInfo.CurrentUICulture.DateTimeFormat.MonthNames.Take(12).ToList();
        var month = new Picker { Title = this.l.Month, ItemsSource = months, TextColor = Ui.Text, TitleColor = Ui.Tertiary, WidthRequest = 140, VerticalOptions = LayoutOptions.Center };
        var day = new Picker { Title = this.l.Day, ItemsSource = Enumerable.Range(1, 31).Select(d => d.ToString(CultureInfo.CurrentUICulture)).ToList(), TextColor = Ui.Text, TitleColor = Ui.Tertiary, WidthRequest = 70, VerticalOptions = LayoutOptions.Center };
        if (saved is { } b)
        {
            month.SelectedIndex = b.Month - 1;
            day.SelectedIndex = b.Day - 1;
        }
        void Picked()
        {
            if (month.SelectedIndex < 0 || day.SelectedIndex < 0)
                return;
            var m = month.SelectedIndex + 1;
            // 30 February is the 29th: the last day the month has.
            var d = Math.Min(day.SelectedIndex + 1, DateTime.DaysInMonth(2024, m));
            this.settings.DecorBirthday = DecorSettings.WriteBirthday(m, d);
        }
        month.SelectedIndexChanged += (_, _) => Picked();
        day.SelectedIndexChanged += (_, _) => Picked();
        var none = Chip(this.l.NoBirthday, () => this.Set(() => this.settings.DecorBirthday = ""), saved == null, Ui.Blue);
        var row = new HorizontalStackLayout { Spacing = 8, Children = { month, day, none } };
        return Captioned(this.l.Birthday, row, this.l.BirthdayNote);
    }

    TableSection LookSection()
    {
        var section = Section(this.l.Look, this.decor.CanFall || !this.decor.IsSupported ? this.l.LookFooter : $"{this.l.LookFooter} {this.l.NoFalling}");
        View Bulbs(string name, DecorBulbs bulbs) => Chip(name, () => this.Set(() => this.settings.DecorBulbs = bulbs), this.settings.DecorBulbs == bulbs, Ui.Red);
        section.Cells.Add(Captioned(this.l.Lights, ChipRows(
        [
            Bulbs(this.l.Classic, DecorBulbs.Classic),
            Bulbs(this.l.Warm, DecorBulbs.Warm),
            Bulbs(this.l.CandyCane, DecorBulbs.CandyCane)
        ])));
        section.Cells.Add(ChoiceCell(this.l.Motion, "sparkles", Ui.Yellow,
            [(DecorBlinkKind.Twinkle, this.l.Twinkle), (DecorBlinkKind.Chase, this.l.Chase), (DecorBlinkKind.Steady, this.l.Steady)],
            this.settings.DecorMotion, m => this.settings.DecorMotion = m));
        section.Cells.Add(ChoiceCell(this.l.Style, "paintpalette.fill", Ui.Purple,
            [(DecorStyle.Smooth, this.l.Smooth), (DecorStyle.EightBit, this.l.EightBit)],
            this.settings.DecorStyle, s => this.settings.DecorStyle = s));
        if (this.decor.CanFall)
            section.Cells.Add(Switch(this.l.Falling, "cloud.snow.fill", Ui.Teal, this.settings.DecorFalling, on => this.settings.DecorFalling = on));
        section.Cells.Add(Switch(this.l.DressNotch, "star.fill", Ui.Orange, this.settings.DecorDressNotch, on => this.settings.DecorDressNotch = on));
        return section;
    }

    /// <summary>A celebration's name, in the language Notcho shows.</summary>
    internal static string CelebrationName(DecorPageLocalized l, DecorCelebrationKind kind) => kind switch
    {
        DecorCelebrationKind.Nachos => l.Nachos,
        DecorCelebrationKind.Fireworks => l.Fireworks,
        _ => l.Confetti
    };

    /// <summary>A celebration's symbol: here, on the tab and on its button.</summary>
    internal static string CelebrationSymbol(DecorCelebrationKind kind) => kind switch
    {
        DecorCelebrationKind.Nachos => "triangle.fill",
        DecorCelebrationKind.Fireworks => "fireworks",
        _ => "sparkles"
    };

    /// <summary>
    /// Celebrations: which are on, a button to try each, how long and how much, and whether a feature's celebrating
    /// (a timer ending, the year turning) plays one, and which.
    /// </summary>
    TableSection CelebrationsSection()
    {
        var section = Section(this.l.Celebrations, this.l.CelebrationsFooter);
        var off = this.settings.DecorCelebrationsOff;
        View Toggle(DecorCelebrationKind kind) => Chip(CelebrationName(this.l, kind), () => this.Set(() =>
        {
            var now = this.settings.DecorCelebrationsOff.ToHashSet();
            if (!now.Remove(kind))
                now.Add(kind);
            this.settings.DecorCelebrationsOff = now;
        }), !off.Contains(kind), Ui.Pink, CelebrationSymbol(kind));
        section.Cells.Add(Captioned(this.l.Celebrations, ChipRows(Enum.GetValues<DecorCelebrationKind>().Select(Toggle)), this.l.CelebrationsNote));

        var on = this.decor.CelebrationsOn;
        if (on.Count > 0)
        {
            View Try(DecorCelebrationKind kind) => Chip(CelebrationName(this.l, kind), () => this.decor.Play(kind), false, Ui.Orange, "play.fill");
            section.Cells.Add(Captioned(this.l.TryIt, ChipRows(on.Select(Try))));
        }
        section.Cells.Add(ChoiceCell(this.l.Length, "timer", Ui.Blue,
            [(DecorCelebrationLength.Short, this.l.Short), (DecorCelebrationLength.Medium, this.l.MediumLength), (DecorCelebrationLength.Long, this.l.Long)],
            this.settings.DecorCelebrationLength, length => this.settings.DecorCelebrationLength = length));
        section.Cells.Add(ChoiceCell(this.l.Amount, "sparkles", Ui.Yellow,
            [(DecorCelebrationAmount.Few, this.l.Few), (DecorCelebrationAmount.Some, this.l.Some), (DecorCelebrationAmount.Lots, this.l.Lots)],
            this.settings.DecorCelebrationAmount, amount => this.settings.DecorCelebrationAmount = amount));
        section.Cells.Add(Switch(this.l.Celebrate, "star.fill", Ui.Pink, this.settings.DecorCelebrate, value => this.Set(() => this.settings.DecorCelebrate = value)));
        if (this.settings.DecorCelebrate && on.Count > 1)
        {
            View With(DecorCelebrationKind kind)
                => Chip(CelebrationName(this.l, kind), () => this.Set(() => this.settings.DecorCelebrateWith = kind), this.settings.DecorCelebrateWith == kind, Ui.Pink, CelebrationSymbol(kind));
            section.Cells.Add(Captioned(this.l.CelebrateWith, ChipRows(on.Select(With))));
        }
        return section;
    }

    /// <summary>A key for each celebration that's on, tapped in any app to play it: offered only keys no other feature has.</summary>
    TableSection KeysSection()
    {
        // Tried again each time the page is built: Accessibility may have been allowed since.
        this.decor.FollowKeys();
        var section = Section(this.l.CelebrationKeys, this.l.CelebrationKeysFooter);
        var mac = OperatingSystem.IsMacOS();
        var on = this.decor.CelebrationsOn;
        var chosen = on.Where(k => this.decor.KeyFor(k) != null).ToList();
        if (chosen.Count > 0 && !this.decor.KeysTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NeedsAccessTitle, Description = this.l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.decor.RequestKeyTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                {
                    this.decor.FollowKeys();
                    this.page.Rebuild(true);
                });
            }));
        }
        foreach (var kind in on)
        {
            var current = this.decor.KeyFor(kind);
            var taken = this.decor.TakenFrom(kind);
            var name = CelebrationName(this.l, kind);
            if (current != null && taken.Contains(current.Name))
                section.Cells.Add(new LabelCell { Title = this.l.TakenFormat(current.DisplayName(mac)), IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
            // Another owner's key isn't offered; the one chosen stays, so it's seen chosen.
            var chips = this.decor.Bindings
                .Where(b => b == current || !taken.Contains(b.Name))
                .Select(b => Chip(b.DisplayName(mac), () => this.PickKey(kind, b.Name), b == current, Ui.Blue))
                .Prepend(Chip(this.l.KeyOff, () => this.PickKey(kind, ""), current == null, Ui.Blue))
                .ToList();
            section.Cells.Add(Captioned(this.l.KeyForFormat(name), ChipRows(chips)));
        }
        return section;
    }

    void PickKey(DecorCelebrationKind kind, string binding) => this.Set(() =>
    {
        this.settings.SetKey(kind, binding);
        this.decor.FollowKeys();
    });

    TableSection ComputerSection()
    {
        if (!this.decor.IsSupported)
            return Section(this.l.ThisComputer, this.l.NotOnThisComputer);

        var section = Section(this.l.ThisComputer, this.l.ThisComputerFooter);
        View Edges(string name, DecorEdges edges) => Chip(name, () => this.Set(() => this.settings.DecorEdges = edges), this.settings.DecorEdges == edges, Ui.Blue);
        section.Cells.Add(Captioned(this.l.Edges, ChipRows(
        [
            Edges(this.l.Top, DecorEdges.Top),
            Edges(this.l.Bottom, DecorEdges.Bottom),
            Edges(this.l.TopAndBottom, DecorEdges.TopAndBottom),
            Edges(this.l.AllAround, DecorEdges.AllAround)
        ])));
        section.Cells.Add(ChoiceCell(this.l.Size, "textformat.size", Ui.Blue,
            [(DecorSize.Small, this.l.Small), (DecorSize.Medium, this.l.Medium), (DecorSize.Large, this.l.Large)],
            this.settings.DecorSize, s => this.settings.DecorSize = s));
        var displays = this.decor.Displays;
        section.Cells.Add(Switch(this.l.AllDisplays, "display", Ui.Blue, this.settings.DecorAllDisplays, on => this.Set(() => this.settings.DecorAllDisplays = on)));
        if (!this.settings.DecorAllDisplays && displays.Count > 1)
        {
            foreach (var display in displays)
                section.Cells.Add(this.DisplaySwitch(displays, display));
        }
        section.Cells.Add(Switch(this.l.OverWindows, "macwindow", Ui.Blue, this.settings.DecorOverWindows, on => this.settings.DecorOverWindows = on));
        section.Cells.Add(Switch(this.l.StillOnBattery, "battery.50percent", Ui.Green, this.settings.DecorStillOnBattery, on => this.settings.DecorStillOnBattery = on));
        section.Cells.Add(Switch(this.l.InShares, "record.circle", Ui.Red, this.settings.DecorInShares, on => this.settings.DecorInShares = on));
        return section;
    }

    /// <summary>
    /// A switch for one display, with Every display off: they go on each one switched on. The last one on can't be
    /// turned off, as they'd otherwise go on the main display anyway.
    /// </summary>
    SwitchCell DisplaySwitch(IReadOnlyList<DecorDisplay> displays, DecorDisplay display)
    {
        var on = Chosen(displays, this.settings.DecorDisplays).Any(d => d.Id == display.Id);
        var cell = NewSwitchCell(display.Name, Ui.SymbolSource("display", 16, Ui.Blue), on);
        if (display.IsPrimary)
            cell.Description = this.l.MainDisplay;
        cell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != SwitchCell.OnProperty.PropertyName)
                return;
            var current = this.decor.Displays;
            var chosen = Chosen(current, this.settings.DecorDisplays).Select(d => d.Id).Where(id => id != display.Id).ToList();
            if (cell.On)
                chosen.Add(display.Id);
            // Picked displays that aren't plugged in now stay picked, for when they are again.
            var unplugged = this.settings.DecorDisplays.Where(id => current.All(d => d.Id != id));
            // The last one on stays on: the page is built again, showing it so.
            this.Set(() =>
            {
                if (chosen.Count > 0)
                    this.settings.DecorDisplays = unplugged.Concat(chosen).ToList();
            });
        };
        return cell;
    }

    static IReadOnlyList<DecorDisplay> Chosen(IReadOnlyList<DecorDisplay> displays, IReadOnlyList<string> picked)
        => DecorScene.Chosen(displays, picked, d => d.Id, d => d.IsPrimary);

    /// <summary>A chip acts at once, then the page shows it picked.</summary>
    void Set(Action change)
    {
        change();
        this.page.Rebuild(true);
    }
}
