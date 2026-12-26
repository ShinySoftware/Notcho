using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A tab with parts (Calculator with Units and Currency; see <see cref="TabOptions.PartOf"/>) as the panel shows it: a
/// switch along the top, a segment for the host and each part, over the one that's open. Pressing a segment opens that tab,
/// so each part is built, rebuilt, refreshed and given its gear as a tab of its own; this only puts the switch over it.
/// </summary>
sealed class TabFamilyView : Grid, ILiveView, IShownView, IDisposable
{
    readonly View body;

    /// <param name="family">The host first, then its parts in order.</param>
    /// <param name="open">The tab that's open, and under the switch.</param>
    public TabFamilyView(IReadOnlyList<NotchTabInfo> family, string open, View body, Action<string> openTab)
    {
        this.body = body;
        var group = family[0].Group;
        var parts = new HorizontalStackLayout { Spacing = 6, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var tab in family)
        {
            var id = tab.Id;
            var chip = Ui.Chip(tab.PartName ?? tab.Name, () =>
            {
                if (id != open)
                    openTab(id);
            }, selected: id == open, tint: HostTabs.GroupColor(group), symbol: tab.Symbol, id: $"part-{id}");
            parts.Children.Add(chip.Named($"panel.part.{id}"));
        }
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
        this.Children.Add(parts.At(row: 0));
        this.Children.Add(body.At(row: 1));
        // The tab's list, fitted to the panel, is still the panel's to grow.
        GrowingList.Carry(body, this);
    }

    /// <summary>The open tab's own view, under the switch.</summary>
    public View Tab => this.body;

    public void Tick() => (this.body as ILiveView)?.Tick();

    public void Shown() => (this.body as IShownView)?.Shown();

    public void Dispose() => (this.body as IDisposable)?.Dispose();
}
