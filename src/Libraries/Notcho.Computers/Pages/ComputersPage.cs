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
/// Settings ▸ Computers: Notcho pairing, for every feature that works between the person's computers. This computer (on
/// or off, its name), pairing one (a code shown here, or the code another shows typed beside its name), then each computer
/// paired, with a switch for each feature (<see cref="INotchoFeature"/>) and Remove; and Settings sync's chips, each with a
/// switch. Built again when what it lists changes; codes being typed survive that.
/// </summary>
sealed class ComputersPage : ChipSettingsPage
{
    public const string PageId = ComputersLibrary.PageId;

    readonly NotchoPairingService pairing;
    readonly ComputersSettings settings;
    readonly ISettingsSync? sync;
    readonly ComputersPageLocalized l;
    SettingsPageHost? page;
    /// <summary>The name box's form: saved by Save or Return, never as it's typed.</summary>
    static readonly SettingsForm form = new();
    IDispatcherTimer? clock;
    Label? countdown;

    // Settings makes this page afresh every time it's drawn again (a code appearing, a pairing under way), so what has to
    // outlive that is kept here rather than on the page: the codes being typed, and whether a pairing is under way.
    static readonly Dictionary<string, string> typed = [];
    static bool busy;

    /// <summary>
    /// How many of this page are showing. Drawing it again shows the fresh one and lets go of the old, in either order, so
    /// leaving the page is when this stays at none for a moment, not any one <see cref="Disappearing"/>.
    /// </summary>
    static int showing;

    /// <summary>
    /// The page showing now. A pairing outlives the page that started it (it draws the page again as it starts), so its
    /// result is shown on whichever is showing when it ends, not on the one that's gone.
    /// </summary>
    static SettingsPageHost? current;

    /// <summary>How long none may be showing before the page counts as left (well past a redraw).</summary>
    static readonly TimeSpan LeftAfter = TimeSpan.FromSeconds(1);

    public ComputersPage(NotchoPairingService pairing, ComputersSettings settings, IEnumerable<ISettingsSync> sync, ComputersPageLocalized l)
    {
        this.pairing = pairing;
        this.settings = settings;
        this.sync = sync.FirstOrDefault();
        this.l = l;
    }

    public override string Id => PageId;
    public override string Title => this.l.Computers;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Computers;
    public override string? Symbol => "laptopcomputer";
    public override int Order => 12;
    public override bool IsShown => this.pairing.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.ThisSection());
        if (this.pairing.IsOn)
            sections.Add(this.PairSection());
        sections.Add(this.PairedSection());
        if (this.sync != null && this.pairing.Computers.Count > 0)
            sections.Add(this.SyncSection(this.sync));
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        current = page;
        showing++;
        this.pairing.Changed += this.OnChanged;
        if (this.sync != null)
            this.sync.Changed += this.OnChanged;
        // The code's countdown, each second; a new code redraws the page through Changed.
        this.clock = page.Dispatcher.CreateTimer();
        this.clock.Interval = TimeSpan.FromSeconds(1);
        this.clock.Tick += (_, _) => this.ShowCountdown();
        this.clock.Start();
    }

    public override void Disappearing()
    {
        this.pairing.Changed -= this.OnChanged;
        if (this.sync != null)
            this.sync.Changed -= this.OnChanged;
        this.clock?.Stop();
        this.clock = null;
        showing = Math.Max(0, showing - 1);
        // Left for good (Settings closed, or another page opened), not just drawn again: a code nobody's looking at
        // shouldn't stay usable, and the next visit starts clean. Ending it on every Disappearing ended the code the moment
        // the page was drawn again to show it, and lost each pairing's result the same way.
        var pairing = this.pairing;
        this.page?.Dispatcher.DispatchDelayed(LeftAfter, () =>
        {
            if (showing > 0)
                return;
            pairing.EndPairing();
            typed.Clear();
            current = null;
        });
    }

    void OnChanged(object? sender, EventArgs e) => this.page?.RebuildPage();

    void ShowCountdown()
    {
        if (this.countdown == null)
            return;
        var left = this.pairing.CodeExpiresAt - DateTimeOffset.UtcNow;
        this.countdown.Text = left > TimeSpan.Zero ? this.l.WorksForFormat((int)left.TotalMinutes, left.Seconds.ToString("00")) : "";
    }

    /// <summary>This computer: on or off, the name the others see, and how it's going.</summary>
    TableSection ThisSection()
    {
        var section = Section(this.l.ThisTitle, this.l.ThisFooter);
        section.Cells.Add(Switch(this.l.On, "laptopcomputer", Ui.Blue, this.settings.ComputersEnabled, on => this.settings.ComputersEnabled = on).Tour(ComputersLibrary.OnTour));
        form.Begin();
        section.Cells.Add(form.Entry("name", this.l.Name, this.settings.ComputersName, NotchoPairingService.ComputerName, name => this.settings.ComputersName = name));
        form.AddSaveRow(section, () => this.page?.RebuildPage());
        section.Cells.Add(new LabelCell
        {
            Title = this.Status(),
            IconSource = Ui.SymbolSource("dot.radiowaves.left.and.right", 16, this.pairing.IsOn ? Ui.Green : Ui.Secondary),
            IsSelectable = false
        });
        return section;
    }

    string Status()
    {
        if (!this.settings.ComputersEnabled)
            return this.l.StatusOff;
        if (this.pairing.Error is { } error)
            return this.l.StatusErrorFormat(error);
        if (!this.pairing.IsOn)
            return this.l.StatusStarting;
        return this.l.StatusOnFormat(this.pairing.Name);
    }

    /// <summary>The code shown here (with its countdown), or the button that shows one; then the Notchos nearby, each with room for its code.</summary>
    TableSection PairSection()
    {
        var section = Section(this.l.PairTitle, this.l.PairFooter);
        this.countdown = null;
        if (this.pairing.Code is { } code)
        {
            this.countdown = Ui.Label("", 12, color: Ui.Secondary);
            this.ShowCountdown();
            this.countdown.HorizontalTextAlignment = TextAlignment.Center;
            // Centred across the whole cell: a custom cell's content otherwise sits on its value side, to the right.
            var words = new VerticalStackLayout
            {
                Spacing = 6,
                Padding = new Thickness(0, 12),
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    Ui.Label(this.l.CodeHint, 13, color: Ui.Secondary).Centered(),
                    Ui.Label($"{code[..3]} {code[3..]}", 30, bold: true).Centered(),
                    this.countdown
                }
            };
            section.Cells.Add(new CustomCell { CustomContent = words, UseFullSize = true, IsSelectable = false });
            section.Cells.Add(Button(this.l.StopPairing, this.pairing.EndPairing));
        }
        else
        {
            section.Cells.Add(Button(this.l.ShowCode, this.pairing.BeginPairing));
        }

        var nearby = this.pairing.Nearby.Where(n => !n.IsPaired).ToList();
        if (nearby.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoneNearby, TitleColor = Ui.Secondary, IsSelectable = false });
        foreach (var computer in nearby)
            section.Cells.Add(this.NearbyCell(computer));
        return section;
    }

    CustomCell NearbyCell(NearbyComputer computer)
    {
        var cell = new CustomCell
        {
            Title = computer.Name,
            Description = computer.Compatible ? "" : this.l.NeedsNewer,
            IconSource = Ui.SymbolSource(OsSymbol(computer.Os), 16, computer.Compatible ? Ui.Blue : Ui.Tertiary),
            IsSelectable = false
        };
        if (!computer.Compatible)
            return cell;

        var entry = new Entry
        {
            Placeholder = this.l.CodePlaceholder,
            Text = typed.GetValueOrDefault(computer.Key, ""),
            Keyboard = Keyboard.Numeric,
            MaxLength = 7,
            WidthRequest = 90,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
            IsEnabled = !busy
        };
        entry.TextChanged += (_, e) => typed[computer.Key] = e.NewTextValue ?? "";
        var pair = new Button
        {
            Text = busy ? this.l.Pairing : this.l.Pair,
            FontSize = 12,
            Padding = new Thickness(10, 2),
            VerticalOptions = LayoutOptions.Center,
            IsEnabled = !busy
        };
        pair.Clicked += async (_, _) => await this.PairAsync(computer, entry.Text ?? "");
        entry.Completed += async (_, _) => await this.PairAsync(computer, entry.Text ?? "");
        cell.CustomContent = new HorizontalStackLayout { Spacing = 6, Children = { entry, pair } };
        return cell;
    }

    async Task PairAsync(NearbyComputer computer, string code)
    {
        if (busy)
            return;
        busy = true;
        this.page?.RebuildPage();
        var reason = await this.pairing.PairAsync(computer.Key, code);
        busy = false;
        if (reason == null)
            typed.Remove(computer.Key);
        current?.RebuildPage();
        // How it went, as a toast: it outlives the page being drawn again, which an inline line didn't.
        if (reason == null)
            current?.Toast(this.l.PairedFormat(computer.Name), SettingsToastKind.Success);
        else
            current?.Toast(reason, SettingsToastKind.Error);
    }

    /// <summary>Each computer paired, on the network first, with a switch for each feature and Remove.</summary>
    TableSection PairedSection()
    {
        var computers = this.pairing.Computers;
        var section = Section(this.l.PairedTitle, computers.Count == 0 ? this.l.NoComputers : this.l.PairedFooter);
        var features = this.pairing.Features;
        foreach (var computer in computers.OrderByDescending(c => c.IsOnline))
        {
            var since = computer.PairedAt.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
            var synced = this.sync?.LastSynced(computer.Id) is { } at ? " · " + this.l.SyncedAtFormat(at.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)) : "";
            section.Cells.Add(new LabelCell
            {
                Title = computer.Name,
                Description = (computer.IsOnline ? this.l.OnlinePairedFormat(since) : this.l.OfflinePairedFormat(since)) + synced,
                IconSource = Ui.SymbolSource("laptopcomputer", 16, computer.IsOnline ? Ui.Green : Ui.Secondary),
                IsSelectable = false
            });
            foreach (var feature in features)
            {
                var cell = Switch(feature.Name, feature.Symbol, Ui.Blue, this.pairing.IsFeatureOn(computer.Id, feature.Id), on => this.pairing.Set(computer.Id, feature.Id, on));
                cell.Description = feature.Description;
                section.Cells.Add(cell);
            }
            var remove = Button(this.l.RemoveFormat(computer.Name), () => this.pairing.Remove(computer.Id));
            remove.ButtonTextColor = Ui.Red;
            section.Cells.Add(remove);
        }
        return section;
    }

    /// <summary>Settings sync: each chip's settings with its switch, and why one isn't syncing when it can't.</summary>
    TableSection SyncSection(ISettingsSync settingsSync)
    {
        var section = Section(this.l.SyncTitle, this.l.SyncFooter);
        foreach (var chip in settingsSync.Chips)
        {
            var cell = Switch(chip.Name, "arrow.triangle.2.circlepath", Ui.Purple, chip.IsOn, on => settingsSync.Set(chip.Id, on));
            if (chip.Problem is { } problem)
                cell.Description = problem;
            section.Cells.Add(cell);
        }
        return section;
    }

    static string OsSymbol(string? os) => os switch
    {
        "macos" => "laptopcomputer",
        "windows" or "linux" => "desktopcomputer",
        _ => "display"
    };
}
