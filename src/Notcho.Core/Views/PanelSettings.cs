using Notcho.Chips;
using Notcho.Services;
using TableView = Shiny.Maui.Controls.TableView;

namespace Notcho.Views;

/// <summary>
/// A feature's Settings page in the open panel, in the tab's place while the gear is on: the same page the Settings window
/// shows (<see cref="ChipSettingsPage"/>), so a setting is written once and works in both. A row over it goes back to the tab.
/// </summary>
/// <remarks>
/// Built again whole when the page asks, as in the Settings window (the AppKit head never realises rows added to a page
/// already on screen): the notch makes a new one of these, which starts where the last was scrolled to.
/// </remarks>
sealed class PanelSettings : Grid, IDisposable
{
    /// <summary>The rows' height until they've been measured, and the most they take by themselves: more scroll, unless the panel is taller.</summary>
    const double FirstHeight = 240;
    const double TallestRows = 440;
    /// <summary>How much taller the rows may want to be, until they've been laid out and can be measured.</summary>
    const double MostExtra = 400;

    readonly ChipSettingsPage page;
    readonly TableView table;
    readonly SettingsToast toast = new() { Margin = new Thickness(24, 0, 24, 10) };
    /// <summary>The rows' own height, before the panel gives them more.</summary>
    double rowsHeight = FirstHeight;
    double extra;
    bool disposed;

    /// <param name="tab">The tab's name, which the way back says.</param>
    /// <param name="permissions">What the page's chip needs the system to allow, when that's shown with the chip.</param>
    /// <param name="window">The page of the notch's window, for a dialog a Settings page opens.</param>
    /// <param name="scrolled">Where the rows start scrolled to.</param>
    /// <param name="rebuild">Builds this again, scrolled to there.</param>
    /// <param name="showAll">Opens the Settings window on a page, by its id.</param>
    /// <param name="showPage">Opens another page of Settings, by its id.</param>
    public PanelSettings(ChipSettingsPage page, string tab, IReadOnlyList<IChipPermission> permissions, Page window, double scrolled, Action<double> rebuild, Action<string> showPage, Action<string> showAll, Action back, PanelMenuLocalized l)
    {
        this.page = page;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        this.RowSpacing = 6;

        this.table = SettingsLook.NewTable(Colors.Transparent);
        var host = new SettingsPageHost(
            keep =>
            {
                // A search that comes back once the settings are put away has nothing to show it in.
                if (!this.disposed)
                    rebuild(keep && this.table.Content is ScrollView rows ? rows.ScrollY : 0);
            },
            showPage, window.Dispatcher, window) { ShowToast = this.toast.Raise };
        using (SettingsKit.LayoutFor(SettingsLayout.PanelPageWidth))
        {
            if (permissions.Count > 0)
                this.table.Root.Sections.Add(SettingsKit.PermissionsSection(permissions, null, host.RebuildPage));
            page.Build(this.table.Root.Sections, host);
        }

        var title = Ui.Label(l.SettingsOfFormat(page.Title), 14, bold: true);
        title.VerticalOptions = LayoutOptions.Center;
        var chevron = Ui.Symbol("chevron.left", 12, Ui.Secondary);
        chevron.VerticalOptions = LayoutOptions.Center;
        var header = new Border
        {
            AutomationId = "panel-settings-back",
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(2, 4),
            HorizontalOptions = LayoutOptions.Start,
            Content = new HorizontalStackLayout { Spacing = 8, Children = { chevron, title } }
        };
        header.Pressable(back);
        SemanticProperties.SetDescription(header, l.BackToFormat(tab));
        ToolTipProperties.SetText(header, l.BackToFormat(tab));
        this.Children.Add(header.At(row: 0));
        // The gear is the feature's now, so what isn't any one feature's (the notch's look, the plate) is a press from here.
        var all = Ui.Chip(l.AllSettings, () => showAll(page.Id), symbol: "gearshape.fill", id: "panel-settings-all");
        all.HorizontalOptions = LayoutOptions.End;
        this.Children.Add(all.At(row: 0));

        this.table.HeightRequest = this.rowsHeight;
        this.Children.Add(this.table.At(row: 1));
        this.Children.Add(this.toast.At(row: 1));
        GrowingList.Attach(this, this.RowsExtra, more =>
        {
            this.extra = more;
            this.FitRows();
            return more;
        });

        // At least as tall as the scroller: AppKit pins rows shorter than their scroller to its bottom.
        if (this.table.Content is ScrollView { Content: Layout content } scroll)
        {
            scroll.SizeChanged += (_, _) => content.MinimumHeightRequest = scroll.Height;
            // Rows that come in, open up or wrap later can start needing the scroll bar.
            content.SizeChanged += (_, _) => this.FitRows();
        }

        // The rows come in after the table is on screen, and the AppKit head sized the scroller without them.
        var first = true;
        this.table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() =>
        {
            SettingsLook.RoundSections(this.table);
            if (this.FullHeight() is > 0 and var full)
            {
                // What the panel had already given them counts towards it: added on top, the panel opened too tall and shrank.
                var given = this.rowsHeight + this.extra;
                this.rowsHeight = Math.Min(Math.Ceiling(full), TallestRows);
                this.extra = Math.Max(0, given - this.rowsHeight);
            }
            this.FitRows();
            if (this.table.Content is ScrollView rows)
            {
                ((IView)rows).InvalidateMeasure();
                if (rows.Content is IView inside)
                    inside.InvalidateMeasure();
                if (first && scrolled > 0)
                    this.Dispatcher.Dispatch(() => _ = rows.ScrollToAsync(0, Math.Min(scrolled, Math.Max(0, this.FullHeight() - rows.Height)), false));
            }
            first = false;
            ((IView)this.table).InvalidateMeasure();
            ((IView)this).InvalidateMeasure();
        });

        // Its text boxes can be typed in. Unlike a tab's buttons, nothing here acts on the app in front, so the panel may
        // have the keyboard all the while.
        this.Loaded += (_, _) => Ui.Platform.AllowTyping(this, true, () => Unfocus(this));
        this.Unloaded += (_, _) => Ui.Platform.AllowTyping(this, false);
        page.Appearing(host);
        // One raised as the page before this was being replaced: what's left of it.
        this.toast.Draw(fadeIn: false);
    }

    /// <summary>As tall as the rows are to be now, and clear of a scroll bar that's always shown when they scroll.</summary>
    void FitRows()
    {
        var height = this.rowsHeight + this.extra;
        this.table.HeightRequest = height;
        if (this.table.Content is ScrollView { Content: Layout rows })
        {
            var room = new Thickness(0, 0, this.FullHeight() > height + 1 ? Ui.Platform.ScrollBarRoom : 0, 0);
            if (rows.Padding != room)
                rows.Padding = room;
        }
    }

    /// <summary>The rows' whole height, measured without the least height they're given to fill their scroller; 0 until they're laid out.</summary>
    double FullHeight()
    {
        if (this.table.Content is not ScrollView { Content: Layout rows })
            return 0;
        var least = rows.MinimumHeightRequest;
        rows.MinimumHeightRequest = -1;
        var full = rows.Measure(this.table.Width > 0 ? this.table.Width : Ui.ContentWidth, Double.PositiveInfinity).Height;
        rows.MinimumHeightRequest = least;
        return full;
    }

    double RowsExtra() => this.FullHeight() is > 0 and var full ? Math.Ceiling(full - this.rowsHeight) : MostExtra;

    /// <summary>The window lost the keyboard, which a text box isn't always told.</summary>
    static void Unfocus(IVisualTreeElement view)
    {
        foreach (var child in view.GetVisualChildren())
        {
            if (child is InputView { IsFocused: true } box)
                box.Unfocus();
            Unfocus(child);
        }
    }

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        this.page.Flush();
        this.page.Disappearing();
        Ui.Platform.AllowTyping(this, false);
    }
}
