using System.Globalization;
using Shiny;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using Notcho.Chips;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;
using TableView = Shiny.Maui.Controls.TableView;

namespace Notcho;

/// <summary>
/// The Settings window, kept only for a head whose notch can't take the keyboard (Linux on Wayland itself, which gives an
/// app no way to hand the keyboard back), where a page with a text box can't be in its panel. On a Mac, on Windows and on
/// Linux under X11 every page shows in the panel instead (<see cref="Views.PanelSettings"/>), and this is made only if
/// there's no notch to show one in.
/// </summary>
/// <remarks>
/// The page showing is a <see cref="ChipSettingsPage"/>, a feature's or Notcho's own (<see cref="CoreSettingsPage"/>), in a
/// grouped <see cref="TableView"/> beside the sidebar.
/// </remarks>
[Transient]
public sealed partial class SettingsPage : ContentPage
{
    // Kept across rebuilds of the page (see Rebuild): the AppKit head never realises rows added to a page
    // that is already on screen, so a changed list is a fresh page, and the search must survive that.
    /// <summary>The category showing; kept across rebuilds, so a change in it doesn't jump to another.</summary>
    static string category = CorePages.General;
    /// <summary>Where the page being replaced was scrolled to, for the fresh one to carry on from; null once used.</summary>
    static double? keptScroll;
    /// <summary>What's typed in the search, kept while its results are looked through (each one opens a fresh page).</summary>
    static string searchQuery = "";
    /// <summary>The result last opened, by name: the one marked among results opening the same page (Tabs).</summary>
    static string? searchPicked;
    /// <summary>Where the sidebar was scrolled to on the page being replaced, for the fresh one to carry on from.</summary>
    static double? keptSidebarScroll;
    /// <summary>The page's width when last laid out: what the next page is built for, before it has a width of its own.</summary>
    static double shownWidth;

    readonly UpdateService updates;
    /// <summary>The page's strings, in the language Notcho shows.</summary>
    readonly SettingsPageLocalized l;
    /// <summary>The platform has a plate (not Linux): Settings ▸ Plate is offered.</summary>
    readonly bool plateAvailable;
    /// <summary>Every running chip's page, in order, made fresh with this page.</summary>
    readonly IReadOnlyList<ChipSettingsPage> chipPages;

    /// <summary>Each chip page's symbol in the sidebar and over the page, by page id: its own, or its chip's tab's.</summary>
    readonly IReadOnlyDictionary<string, string> pageSymbols;
    /// <summary>The page showing: told when Settings shows and hides.</summary>
    ChipSettingsPage? chipPage;
    readonly SettingsPageHost host;
    /// <summary>The release the Update section was built for, so only a different one rebuilds the page.</summary>
    readonly string? shownUpdate;
    /// <summary>What an automatic update was waiting on when the page was built, so a change rebuilds it to say so.</summary>
    readonly string? shownWaiting;
    /// <summary>The page's table, under the header: what Rebuild reads the scroll position from.</summary>
    TableView table = default!;
    /// <summary>The header, table and toast on the right of the sidebar: all that changes when another page is picked.</summary>
    View pane = default!;
    /// <summary>
    /// The grid of the sidebar and the pane, which the pane is swapped in (see <see cref="SwapPane"/>). Kept rather than read
    /// from Content: the page's content can be wrapped in another grid once it's shown, and a pane added to that covered
    /// the whole window, sidebar and all.
    /// </summary>
    readonly Grid root;
    /// <summary>Builds the pane for the category showing (see <see cref="SwapPane"/>).</summary>
    readonly Func<View> buildPane;
    /// <summary>The pages Settings shows have changed since the sidebar was built, so it's out of date.</summary>
    readonly Func<bool> pagesChanged;
    /// <summary>A pane has been built: the next one makes its chip page fresh, as a page built from nothing does.</summary>
    bool paneBuilt;
    /// <summary>Everything the search can find, in the order results show.</summary>
    readonly IReadOnlyList<SettingsSearchEntry> searchEntries;
    /// <summary>Each chip page's sidebar group, by page id.</summary>
    readonly IReadOnlyDictionary<string, SettingsGroup> pageGroups;
    /// <summary>The window width the page was built for (see <see cref="OnSizeChanged"/>).</summary>
    double builtWidth;
    /// <summary>Counts resizes, so only the last of a drag builds the page again.</summary>
    int resizes;
    /// <summary>The sidebar's scroller: what Rebuild reads the sidebar's scroll position from.</summary>
    ScrollView? sidebarScroll;

    public SettingsPage(AppSettings settings, UpdateService updates, NotchoPlate plate, ChipRegistry chips, IServiceProvider services, Notcho.SettingsPageLocalized l)
    {
        this.l = l;
        this.plateAvailable = plate.IsSupported;
        this.updates = updates;
        this.chipPages = chips.SettingsPages().Where(p => p.IsShown).ToList();
        this.pageSymbols = this.chipPages.ToDictionary(p => p.Id, p => CoreSettingsPage.SymbolOf(chips, p));
        this.pageGroups = this.chipPages.ToDictionary(p => p.Id, p => p.Group);
        this.searchEntries = this.SearchEntries(chips, services);
        this.host = new SettingsPageHost(keep => this.Rebuild(keep), this.ShowCategory, this.Dispatcher, this) { ShowToast = this.toast.Raise };
        this.shownUpdate = updates.Available?.Version;
        this.shownWaiting = updates.WaitingOn;
        this.Title = "Notcho";
        this.BackgroundColor = Ui.Surface;

        // The sidebar lists the pages shown when it was built: Settings opened as Notcho starts can be built before every
        // chip's page is (none of them, at times), which only a whole page built again puts right.
        var listed = this.chipPages.Select(p => p.Id).ToList();
        this.pagesChanged = () => !chips.SettingsPages().Where(p => p.IsShown).Select(p => p.Id).SequenceEqual(listed);
        this.buildPane = () => this.Pane(settings, chips, services);
        this.pane = this.buildPane();

        // The sidebar on the left, scrolling on its own; the page's header and its table beside it, the table the page's
        // one scroller.
        var sidebar = this.Sidebar(updates.Available != null);
        this.Content = this.root = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(SettingsLayout.SidebarWidth), new ColumnDefinition(1), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                sidebar.At(column: 0),
                new BoxView { Color = SettingsLook.SidebarEdge, WidthRequest = 1 }.At(column: 1),
                this.pane.At(column: 2)
            }
        };
        this.SizeChanged += (_, _) => this.OnSizeChanged();
    }

    /// <summary>
    /// The pane for the category showing: its header, its table of sections laid out for the window's width, and the
    /// toast over them. Built with the page, and again on its own where the pane is swapped in place (see
    /// <see cref="SwapPane"/>).
    /// </summary>
    View Pane(AppSettings settings, ChipRegistry chips, IServiceProvider services)
    {
        var table = this.table = SettingsLook.NewTable(Ui.Surface);

        // Only the chosen page's sections, laid out for the width the window has now (see SettingsKit.PageWidth): a
        // resize that changes it builds the page again (see OnSizeChanged).
        var width = shownWidth > 0 ? shownWidth : SettingsLayout.Restore(settings.SettingsWindowSize).Width;
        this.builtWidth = width;
        var sections = table.Root.Sections;
        using (SettingsKit.LayoutFor(SettingsLayout.PageWidth(width)))
        {
            // Made fresh for each pane, as a page is for each window built: a second Build on the same instance isn't
            // something a chip's page expects. An unknown page (a feature that's gone) shows General.
            var listed = CorePages.Has(category) ? null : this.chipPages.FirstOrDefault(p => p.Id == category);
            var page = listed == null ? new CoreSettingsPage(category, services) : this.paneBuilt ? (ChipSettingsPage)services.GetRequiredService(listed.GetType()) : listed;
            this.chipPage = page;
            // What the chip needs the system to allow, first, when it asks to be shown with the chip.
            var shownPages = this.chipPages.Select(p => p.Id).ToList();
            if (listed != null && chips.PermissionsOn(page.Id, shownPages).Where(p => p.IsSupported).ToList() is { Count: > 0 } own)
                sections.Add(PermissionsSection(own, null, () => this.Rebuild()));
            page.Build(sections, this.host);
        }

        this.paneBuilt = true;
        var header = this.PageHeader();
        var pane = new Grid
        {
            BackgroundColor = Ui.Surface,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children = { header, table.At(row: 1), this.toast.At(row: 1) }
        };

        // The inset goes inside the scroller, not around it: the rows scroll right to the pane's edges, and the scroll
        // bar runs down the window's own edge. The header keeps the same inset, so its title lines up with the rows; a
        // wide window centres both at their widest.
        if (table.Content is ScrollView { Content: Layout rows } scroll)
        {
            scroll.SizeChanged += (_, _) =>
            {
                var side = SettingsLayout.SideInset(scroll.Width);
                rows.Padding = new Thickness(side, 4, side, 36);
                header.Padding = new Thickness(side + 2, 26, side, 18);
                // At least as tall as the scroller: AppKit pins content shorter than its scroller to the bottom, which
                // left a short page (Code) halfway down the window under an empty gap.
                rows.MinimumHeightRequest = scroll.Height;
            };
        }

        // The table renders its rows on the dispatcher, after the page has loaded (the window is made
        // hidden at startup). The AppKit head sizes the scroller from the first layout and doesn't grow it
        // when the rows arrive, so everything past the first few sections was cut off. Measuring again
        // once they're in, table and page both, fixes the scroll height. The header too: measured while the
        // window was still being laid out, its text wrapped as if the window were narrow, and the header kept
        // that height, leaving a gap above the table.
        table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() =>
        {
            SettingsLook.RoundSections(table);
            ((IView)header).InvalidateMeasure();
            ((IView)table).InvalidateMeasure();
            ((IView)this).InvalidateMeasure();
            // A page built again (see Rebuild) stays where the old one was, once its rows are in, but never past its own
            // end: a shorter page (Speech to Text going from Whisper's models to Apple's one row) left there showed nothing.
            if ((keptScroll != null || this.host.StartAt != null) && table.Content is ScrollView scroller)
            {
                var y = this.host.StartAt is { } start ? SettingsLook.TopOf(table, start) : keptScroll ?? 0;
                keptScroll = null;
                this.host.StartAt = null;
                this.Dispatcher.Dispatch(() => _ = scroller.ScrollToAsync(0, Math.Min(y, FurthestScroll(scroller)), false));
            }
        });
        return pane;
    }

    /// <summary>
    /// The window was resized: once it settles, a page whose rows would now be a different width is built again for it,
    /// so content made to <see cref="SettingsKit.PageWidth"/> fits (the AppKit head can't resize what's on screen in
    /// place). A resize past the rows' widest changes nothing, and isn't built again.
    /// </summary>
    void OnSizeChanged()
    {
        if (this.Width <= 0)
            return;
        shownWidth = this.Width;
        if (Math.Abs(SettingsLayout.RowsWidth(this.Width) - SettingsLayout.RowsWidth(this.builtWidth)) < RebuildAfterResize)
            return;
        var mine = ++this.resizes;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(350), () =>
        {
            if (mine == this.resizes && this.Window != null)
                this.Rebuild(paneOnly: true);
        });
    }

    /// <summary>How much wider or narrower the rows must get before the page is built again for them.</summary>
    const double RebuildAfterResize = 12;

    /// <summary>
    /// How far a scroller can scroll: its rows' height, measured now as they're laid out at its width, less its own. The
    /// AppKit head scrolls to whatever it's asked, past the end too, so a kept position is held to this.
    /// </summary>
    static double FurthestScroll(ScrollView scroller)
    {
        if (scroller.Content is not IView rows || scroller.Width <= 0 || scroller.Height <= 0)
            return 0;
        var height = rows.Measure(scroller.Width, double.PositiveInfinity).Height;
        return Math.Max(0, height - scroller.Height);
    }


    // ---------------------------------------------------------------------------------------------
    // Toasts
    // ---------------------------------------------------------------------------------------------

    /// <summary>The toast at the foot of the pane, over the rows.</summary>
    readonly SettingsToast toast = new();

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // A toast raised as the page before this one was being replaced: what's left of it.
        this.toast.Draw(fadeIn: false);
        this.updates.Changed += this.OnUpdatesChanged;
        this.chipPage?.Appearing(this.host);
        // Found while the page was away.
        this.OnUpdatesChanged(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        this.updates.Changed -= this.OnUpdatesChanged;
        this.chipPage?.Disappearing();
    }

    void OnUpdatesChanged(object? sender, EventArgs e)
    {
        // General builds itself again; on any other page it's the sidebar's dot that's out of date.
        if (CorePages.Page(category) != CorePages.General && (this.updates.Available?.Version != this.shownUpdate || this.updates.WaitingOn != this.shownWaiting))
            this.Dispatcher.Dispatch(() => this.Rebuild());
    }

    // ---------------------------------------------------------------------------------------------
    // Search
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Everything the search finds: Settings' own pages and every chip's, by title and keywords, then every tab this
    /// platform can show, by name and keywords, opening its chip's page, or Tabs (where it's turned on) for one without.
    /// Capture and Mirror have no page of their own, so they're found through their tabs.
    /// </summary>
    IReadOnlyList<SettingsSearchEntry> SearchEntries(ChipRegistry chips, IServiceProvider services)
    {
        var pages = this.CategoryInfo()
            .Append((Category: CorePages.Licenses, Name: this.l.Licenses))
            .Select(c => new SettingsSearchEntry(c.Name, c.Category, this.KeywordsOf(c.Category)));
        var tabs = chips.Tabs
            .Where(t => t.Options.IsAvailable(services))
            .Select(t => new SettingsSearchEntry(t.Options.Name(services), this.PageOf(chips, t.ChipId), t.Options.Keywords(services)));
        return SettingsSearch.Merge(pages.Concat(tabs));
    }

    /// <summary>The words a Settings page is found by, besides its title.</summary>
    string KeywordsOf(string page) => page switch
    {
        CorePages.General => this.l.GeneralKeywords + ", " + this.l.AboutKeywords,
        CorePages.Notch => this.l.NotchKeywords,
        CorePages.Tabs => this.l.TabsKeywords,
        CorePages.Plate => this.l.PlateKeywords,
        CorePages.Licenses => this.l.LicensesKeywords,
        _ => this.chipPages.FirstOrDefault(p => p.Id == page)?.Keywords ?? ""
    };

    /// <summary>The page a chip's tab opens from the search: the chip's own page, or Tabs where it has none.</summary>
    string PageOf(ChipRegistry chips, string chipId)
    {
        var types = chips.Running.Where(c => c.Id == chipId).SelectMany(c => c.SettingsPages).ToList();
        return this.chipPages.FirstOrDefault(p => types.Contains(p.GetType()))?.Id ?? CorePages.Tabs;
    }

    /// <summary>Opens a result's page, keeping the search so the other results are still there to look through.</summary>
    void OpenResult(SettingsSearchEntry entry)
    {
        searchPicked = entry.Name;
        category = CorePages.Page(entry.Page);
        Viewed();
        this.Rebuild(keepScroll: false, paneOnly: true);
    }

    /// <summary>Every category: Settings' own pages, then each feature's.</summary>
    IEnumerable<(string Category, string Name)> CategoryInfo() => this.CorePageInfo().Concat(this.FeaturePageInfo());

    /// <summary>
    /// Settings' own pages, always first and in this order: General (with what was About at its end), Notch, Tabs, and the
    /// Plate where the head has one. They're Notcho's, not a feature's, so no chip can push them about.
    /// </summary>
    IEnumerable<(string Category, string Name)> CorePageInfo() => new (string Category, string Name)[]
    {
        (CorePages.General, this.l.General),
        (CorePages.Notch, this.l.Notch),
        (CorePages.Tabs, this.l.Tabs),
        (CorePages.Plate, this.l.CategoryPlate)
    }.Where(c => c.Category != CorePages.Plate || this.plateAvailable);

    /// <summary>The features' pages under their sidebar groups, in the order the sidebar lists them (see <see cref="SettingsLayout.Groups"/>).</summary>
    IReadOnlyList<(SettingsGroup Group, IReadOnlyList<SettingsSidebarPage> Pages)> FeatureGroups()
        => SettingsLayout.Groups(this.chipPages.Select(p => new SettingsSidebarPage(p.Id, p.Title, p.Group)), CultureInfo.CurrentUICulture);

    /// <summary>Each feature's page, in the sidebar's order.</summary>
    IEnumerable<(string Category, string Name)> FeaturePageInfo()
        => this.FeatureGroups().SelectMany(g => g.Pages).Select(p => (p.Id, p.Title));

    /// <summary>The next Settings page opens on a category: for automation in debug builds.</summary>
    internal static void StartOn(string next) => category = CorePages.Page(next);

    /// <summary>Shows another category: a fresh page, from the top.</summary>
    void ShowCategory(string next)
    {
        next = CorePages.Page(next);
        if (next == category)
            return;
        category = next;
        Viewed();
        this.Rebuild(keepScroll: false, paneOnly: true);
    }

    /// <summary>Says which page Settings shows, for usage: when it opens, and when another page is picked.</summary>
    internal static void Viewed() => Usage.Screen($"settings/{category}");

    /// <param name="keepScroll">The fresh page carries on from where this one was scrolled to.</param>
    /// <param name="paneOnly">
    /// Only the pane can have changed (another page picked, the window resized), never the sidebar: where the head allows
    /// it (see <see cref="SwapsPaneInPlace"/>), only the pane is built again.
    /// </param>
    void Rebuild(bool keepScroll = true, bool paneOnly = false)
    {
        // The fresh page reads from settings, so an edit still in its debounce (a script) goes there first.
        this.chipPage?.Flush();
        keptScroll = null;
        if (keepScroll && this.table.Content is ScrollView scroller)
            keptScroll = scroller.ScrollY;
        if (paneOnly && SwapsPaneInPlace && this.Window != null && !this.pagesChanged())
        {
            this.SwapPane();
            return;
        }
        keptSidebarScroll = this.sidebarScroll?.ScrollY;
        if (this.Window is { } window && IPlatformApplication.Current?.Services.GetService<SettingsPage>() is { } fresh)
            window.Page = fresh;
    }

    /// <summary>
    /// The pane is built again in place, rather than the whole window, on Windows and macOS: a fresh page meant the
    /// sidebar's rows (every page and every search result, each a rounded border, a tile and its symbol) made, decoded and
    /// laid out again on every click, which was slow on Windows and blinked the whole window on a Mac. The AppKit head
    /// never realises rows added to a table already on screen, but a pane is a whole new table, which it does; GTK is untried.
    /// </summary>
    static readonly bool SwapsPaneInPlace = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>The longest an old pane covers the new one, should the new one's rows never say they're in.</summary>
    static readonly TimeSpan LongestCover = TimeSpan.FromMilliseconds(400);

    /// <summary>Takes away the old pane still covering the new one, while there is one (see <see cref="SwapPane"/>).</summary>
    Action? uncover;

    /// <summary>
    /// Puts a freshly built pane where the old one was, tells the chip pages it's going from and to, and marks the page
    /// showing in the sidebar. The table only draws its rows a moment after it's on screen, so the old pane stays over the
    /// new one until they're in: the rows change at once, rather than by way of an empty pane.
    /// </summary>
    void SwapPane()
    {
        this.chipPage?.Disappearing();
        // The toast is the page's, not the pane's: it moves to the new one (a view with a parent can't be added again).
        (this.toast.Parent as Layout)?.Remove(this.toast);
        var old = this.pane;
        this.pane = this.buildPane();
        // Picked again before the last swap was done: only the pane on top is needed to cover this one.
        this.uncover?.Invoke();
        old.InputTransparent = true;
        var uncovered = false;
        void Uncover()
        {
            if (uncovered)
                return;
            uncovered = true;
            this.uncover = null;
            this.root.Remove(old);
        }
        this.uncover = Uncover;
        // After the dispatches the pane makes itself once its rows are in: rounding, measuring and scrolling them.
        this.table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() => this.Dispatcher.Dispatch(() => this.Dispatcher.Dispatch(Uncover)));
        this.Dispatcher.DispatchDelayed(LongestCover, Uncover);
        this.root.Insert(0, this.pane.At(column: 2));
        this.chipPage?.Appearing(this.host);
        this.sidebarMarked?.Invoke();
    }
}
