using Notcho.Chips;
using Notcho.Services;
using TableView = Shiny.Maui.Controls.TableView;

namespace Notcho.Views;

/// <summary>
/// Settings in the open panel, in the tab's place: a feature's page while the gear is on, or Notcho settings, for what isn't
/// the open tab's (<see cref="CoreSettingsPage"/>, with a chip for each of its pages). A row over it goes back.
/// </summary>
/// <remarks>
/// Built again whole when the page asks (the AppKit head never realises rows added to a page
/// already on screen): the notch makes a new one of these, which starts where the last was scrolled to.
/// </remarks>
sealed class PanelSettings : Grid, IDisposable
{
    readonly ChipSettingsPage page;
    readonly TableView table;
    readonly SettingsToast toast = new() { Margin = new Thickness(24, 0, 24, 10) };
    bool disposed;
    /// <summary>The settings showing now, if any: what a toast raised from outside a page (a DevFlow action) shows on.</summary>
    static PanelSettings? onScreen;

    /// <summary>The page's id.</summary>
    public string PageId => this.page.Id;

    /// <summary>
    /// How far down its rows are scrolled, for the page built again to carry on from: where it's going while it's still
    /// scrolling back there, as a page can be built again twice in a row (a form's Revert on Windows), and the second
    /// came from a page that hadn't got back yet, which put it at its top.
    /// </summary>
    public double Scrolled => this.goingTo ?? (this.table.Content is ScrollView rows ? rows.ScrollY : 0);

    /// <summary>Where a page built again is scrolling back to, until it's there or gives up; null otherwise.</summary>
    double? goingTo;

    /// <summary>Shows a toast on the settings in the panel, if they're open: for DevFlow, to see one without a pairing to fail.</summary>
    internal static bool Toast(string text, SettingsToastKind kind)
    {
        onScreen?.toast.Raise(text, kind);
        return onScreen != null;
    }

    /// <param name="heading">What the page is called over its rows.</param>
    /// <param name="backTo">Where the way back goes, by name.</param>
    /// <param name="pages">The chips to Notcho's other pages, or null on a feature's.</param>
    /// <param name="permissions">What the page's chip needs the system to allow, when that's shown with the chip.</param>
    /// <param name="window">The page of the notch's window, for a dialog a Settings page opens.</param>
    /// <param name="scrolled">Where the rows start scrolled to.</param>
    /// <param name="rebuild">Builds this again, scrolled to there.</param>
    /// <param name="showPage">Opens another page of Settings, by its id.</param>
    public PanelSettings(ChipSettingsPage page, string heading, string backTo, View? pages, IReadOnlyList<IChipPermission> permissions, Page window, double scrolled, Action<double> rebuild, Action<string> showPage, Action back, PanelMenuLocalized l)
    {
        this.page = page;
        if (scrolled > 0)
            this.goingTo = scrolled;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];
        this.RowSpacing = 6;

        this.table = SettingsLook.NewTable(Colors.Transparent);
        var host = new SettingsPageHost(
            keep =>
            {
                // A search that comes back once the settings are put away has nothing to show it in.
                if (!this.disposed)
                    rebuild(keep ? this.Scrolled : 0);
            },
            showPage, window.Dispatcher, window) { ShowToast = this.toast.Raise };
        // Less what the scroll bar takes (see FitRows): a cell filled to its width, as the Deck's editor is, ran off its card.
        using (SettingsKit.LayoutFor(SettingsLayout.PanelPageWidth - Ui.Platform.ScrollBarRoom))
        {
            if (permissions.Count > 0)
                this.table.Root.Sections.Add(SettingsKit.PermissionsSection(permissions, null, host.RebuildPage));
            page.Build(this.table.Root.Sections, host);
        }

        var title = Ui.Label(heading, 14, bold: true);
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
        SemanticProperties.SetDescription(header, l.BackToFormat(backTo));
        ToolTipProperties.SetText(header, l.BackToFormat(backTo));
        this.Children.Add(header.At(row: 0));
        if (pages != null)
        {
            pages.Margin = new Thickness(0, 2, 0, 10);
            this.Children.Add(pages.At(row: 1));
        }
        this.Children.Add(this.table.At(row: 2));
        this.Children.Add(this.toast.At(row: 2));
        onScreen = this;

        // At least as tall as the scroller: AppKit pins rows shorter than their scroller to its bottom.
        if (this.table.Content is ScrollView { Content: Layout content } scroll)
        {
            scroll.SizeChanged += (_, _) =>
            {
                content.MinimumHeightRequest = scroll.Height;
                this.FitRows();
            };
            // Rows that come in, open up or wrap later can start needing the scroll bar.
            content.SizeChanged += (_, _) => this.FitRows();
        }

        // The rows come in after the table is on screen, and the AppKit head sized the scroller without them.
        var first = true;
        // GTK has the rows before the table is on screen, so no change comes to scroll back on: it's done as the scroller
        // is loaded instead, unless a change already did it.
        if (this.table.Content is ScrollView loading && (scrolled > 0 || host.StartAt != null))
        {
            loading.Loaded += (_, _) =>
            {
                if (first)
                    this.Dispatcher.Dispatch(() => this.ScrollBack(loading, host.StartAt is { } start ? SettingsLook.TopOf(this.table, start) : scrolled));
            };
        }
        this.table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() =>
        {
            SettingsLook.RoundSections(this.table);
            this.FitRows();
            if (this.table.Content is ScrollView rows)
            {
                ((IView)rows).InvalidateMeasure();
                if (rows.Content is IView inside)
                    inside.InvalidateMeasure();
                if (first && (scrolled > 0 || host.StartAt != null))
                {
                    this.Dispatcher.Dispatch(() => this.ScrollBack(rows, host.StartAt is { } start ? SettingsLook.TopOf(this.table, start) : scrolled));
                }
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

    /// <summary>
    /// Scrolls the rows of a page built again back to where the last one was. The rows come in over a few layouts, and a
    /// scroll asked for while they were still short was held to their height then (AppKit) or passed over before the
    /// scroller knew their height (GTK), which put a page built again for a change near its end back at its top; so until
    /// the rows are there, it's asked again every 50 ms, twenty times at most, then left wherever it got to.
    /// </summary>
    void ScrollBack(ScrollView rows, double to)
    {
        var left = 20;
        this.goingTo = to;
        void Try()
        {
            var most = Math.Max(0, this.FullHeight() - rows.Height);
            var target = Math.Min(to, most);
            _ = rows.ScrollToAsync(0, target, false);
            left--;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), () =>
            {
                var there = most >= to && Math.Abs(rows.ScrollY - target) < 1;
                if (!there && left > 0 && !this.disposed)
                    Try();
                else
                    this.goingTo = null;
            });
        }
        Try();
    }

    /// <summary>Keeps the rows clear of a scroll bar that's always shown when they scroll.</summary>
    void FitRows()
    {
        if (this.table.Content is ScrollView { Height: > 0 and var height, Content: Layout rows })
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
        if (onScreen == this)
            onScreen = null;
        this.page.Flush();
        this.page.Disappearing();
        Ui.Platform.AllowTyping(this, false);
    }
}
