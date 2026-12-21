using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>A feature's page as Settings' sidebar lists it.</summary>
/// <param name="Id">The page's id: what Settings opens on.</param>
/// <param name="Title">Its name, in the language Notcho shows.</param>
/// <param name="Group">The sidebar group it's listed under.</param>
public sealed record SettingsSidebarPage(string Id, string Title, SettingsGroup Group);

/// <summary>
/// The Settings window's shape, kept apart from its views so it can be tested: how big it opens, how small it may go, the
/// sidebar's width, and how wide the page beside it lays its rows out. And the order of the sidebar.
/// </summary>
public static class SettingsLayout
{
    /// <summary>How big Settings opens the first time, and whenever what was saved can't be read.</summary>
    public const double DefaultWidth = 1040;
    public const double DefaultHeight = 760;

    /// <summary>
    /// The smallest Settings may be made: the sidebar beside a page still wide enough for a row's title and its slider,
    /// pills or segmented control, in French and Spanish too.
    /// </summary>
    public const double MinWidth = 880;
    public const double MinHeight = 560;

    /// <summary>
    /// The largest size kept: a size saved on a bigger display than any connected now, or written by hand, opens no larger
    /// than this (the window system keeps it on screen from there).
    /// </summary>
    public const double MaxWidth = 2400;
    public const double MaxHeight = 1600;

    /// <summary>The sidebar's width, its own scroller included.</summary>
    public const double SidebarWidth = 256;

    /// <summary>The room either side of the page's rows, at the least: more once the rows reach <see cref="MaxRowsWidth"/>.</summary>
    public const double PaneInset = 32;

    /// <summary>
    /// The widest the page's rows grow: wider, a switch sits too far from its title to read as one row, so a big window
    /// centres the rows instead.
    /// </summary>
    public const double MaxRowsWidth = 860;

    /// <summary>
    /// What <see cref="SettingsKit.PageWidth"/> adds to the rows' width. The kit's widths count from a whole window
    /// (<see cref="SettingsKit.CellContentWidth"/> takes 110 off it for the table's insets, a cell's padding and its
    /// icon); with this, a cell's content made that wide starts where the rows' titles do.
    /// </summary>
    const double KitInsets = 50;

    /// <summary>The window's size from what was saved ("1040x760"): the default when nothing readable was, and never smaller than the least.</summary>
    public static Size Restore(string? saved)
    {
        var parts = (saved ?? "").Split('x');
        var read = parts.Length == 2
            && Double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
            && Double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var height)
            && Double.IsFinite(width) && Double.IsFinite(height)
                ? new Size(width, height)
                : new Size(DefaultWidth, DefaultHeight);
        return new Size(Math.Clamp(read.Width, MinWidth, MaxWidth), Math.Clamp(read.Height, MinHeight, MaxHeight));
    }

    /// <summary>A size as it's saved, in whole points: "1040x760".</summary>
    public static string Save(double width, double height)
        => String.Create(CultureInfo.InvariantCulture, $"{Math.Round(width):0}x{Math.Round(height):0}");

    /// <summary>The page's rows' width in a window this wide: the room beside the sidebar less the insets, up to the widest.</summary>
    public static double RowsWidth(double windowWidth)
        => Math.Clamp(windowWidth - SidebarWidth - 2 * PaneInset, 0, MaxRowsWidth);

    /// <summary>The room either side of the rows in a page this wide: the inset, or more to centre rows at their widest.</summary>
    public static double SideInset(double paneWidth)
        => Math.Max(PaneInset, (paneWidth - MaxRowsWidth) / 2);

    /// <summary>What <see cref="SettingsKit.PageWidth"/> is while a page is built in a window this wide.</summary>
    public static double PageWidth(double windowWidth) => RowsWidth(windowWidth) + KitInsets;

    /// <summary>What <see cref="SettingsKit.PageWidth"/> is while a page is built in the notch's panel, its rows as wide as a tab.</summary>
    public static double PanelPageWidth => Notcho.Views.Ui.ContentWidth + KitInsets;

    /// <summary>
    /// The features' pages by group, in the groups' order and leaving out those with none; in each, by name in the language
    /// shown, so a page is where the alphabet says rather than where its chip happened to be added.
    /// </summary>
    public static IReadOnlyList<(SettingsGroup Group, IReadOnlyList<SettingsSidebarPage> Pages)> Groups(IEnumerable<SettingsSidebarPage> pages, CultureInfo culture)
    {
        var byName = StringComparer.Create(culture, ignoreCase: true);
        return pages
            .GroupBy(p => Enum.IsDefined(p.Group) ? p.Group : SettingsGroup.Other)
            .OrderBy(g => g.Key)
            .Select(g => (g.Key, (IReadOnlyList<SettingsSidebarPage>)g.OrderBy(p => p.Title, byName).ToList()))
            .ToList();
    }
}
