using System.Globalization;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Settings' window: the size it opens at and keeps, the width its page lays rows out for, and the sidebar's order.</summary>
public sealed class SettingsLayoutTests
{
    [Theory]
    [InlineData(null, SettingsLayout.DefaultWidth, SettingsLayout.DefaultHeight)]
    [InlineData("", SettingsLayout.DefaultWidth, SettingsLayout.DefaultHeight)]
    [InlineData("wide", SettingsLayout.DefaultWidth, SettingsLayout.DefaultHeight)]
    [InlineData("1200x900", 1200, 900)]
    [InlineData("300x200", SettingsLayout.MinWidth, SettingsLayout.MinHeight)]
    [InlineData("90000x90000", SettingsLayout.MaxWidth, SettingsLayout.MaxHeight)]
    [InlineData("NaNx800", SettingsLayout.DefaultWidth, SettingsLayout.DefaultHeight)]
    public void RestoresASizeWithinTheWindowsBounds(string? saved, double width, double height)
    {
        var size = SettingsLayout.Restore(saved);

        Assert.Equal(width, size.Width);
        Assert.Equal(height, size.Height);
    }

    [Fact]
    public void SavesWholePointsWhateverTheCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr");
        try
        {
            Assert.Equal("1041x760", SettingsLayout.Save(1040.6, 759.7));
            Assert.Equal(new Size(1041, 760), SettingsLayout.Restore(SettingsLayout.Save(1040.6, 759.7)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void RowsFollowTheWindowUpToTheirWidest()
    {
        var atDefault = SettingsLayout.RowsWidth(SettingsLayout.DefaultWidth);
        var atLeast = SettingsLayout.RowsWidth(SettingsLayout.MinWidth);

        Assert.Equal(SettingsLayout.DefaultWidth - SettingsLayout.SidebarWidth - 2 * SettingsLayout.PaneInset, atDefault);
        Assert.True(atLeast < atDefault);
        Assert.Equal(SettingsLayout.MaxRowsWidth, SettingsLayout.RowsWidth(SettingsLayout.MaxWidth));
    }

    [Fact]
    public void AWideWindowCentresTheRows()
    {
        Assert.Equal(SettingsLayout.PaneInset, SettingsLayout.SideInset(600));
        Assert.Equal(170, SettingsLayout.SideInset(SettingsLayout.MaxRowsWidth + 340));
    }

    [Fact]
    public void TheNarrowestPageStillFitsARowsTitleAndItsControls()
    {
        // A title, and a 220 point slider with its value beside it, after the cell's icon and padding.
        Assert.True(SettingsLayout.PageWidth(SettingsLayout.MinWidth) - 110 >= 400);
    }

    [Fact]
    public void GroupsPagesInTheGuidesOrderAndEachByName()
    {
        SettingsSidebarPage[] pages =
        [
            new("Weather", "Weather", SettingsGroup.Glance),
            new("Lights", "Lights", SettingsGroup.Other),
            new("Teleprompter", "Teleprompter", SettingsGroup.Presenting),
            new("Calendar", "Calendar", SettingsGroup.Glance),
            new("Draw", "Draw", SettingsGroup.Presenting),
            new("Phones", "Phones", SettingsGroup.Deck)
        ];

        var groups = SettingsLayout.Groups(pages, CultureInfo.InvariantCulture);

        Assert.Equal([SettingsGroup.Presenting, SettingsGroup.Deck, SettingsGroup.Glance, SettingsGroup.Other], groups.Select(g => g.Group));
        Assert.Equal(["Draw", "Teleprompter"], groups[0].Pages.Select(p => p.Id));
        Assert.Equal(["Calendar", "Weather"], groups[2].Pages.Select(p => p.Id));
    }

    [Fact]
    public void NamesAreOrderedForTheLanguageShown()
    {
        SettingsSidebarPage[] pages =
        [
            new("b", "Écran", SettingsGroup.Tools),
            new("a", "Zoom", SettingsGroup.Tools),
            new("c", "eau", SettingsGroup.Tools)
        ];

        var tools = SettingsLayout.Groups(pages, CultureInfo.GetCultureInfo("fr")).Single().Pages;

        Assert.Equal(["eau", "Écran", "Zoom"], tools.Select(p => p.Title));
    }

    [Fact]
    public void AGroupThatIsntKnownIsOther()
    {
        var groups = SettingsLayout.Groups([new SettingsSidebarPage("x", "X", (SettingsGroup)99)], CultureInfo.InvariantCulture);

        Assert.Equal(SettingsGroup.Other, groups.Single().Group);
    }
}
