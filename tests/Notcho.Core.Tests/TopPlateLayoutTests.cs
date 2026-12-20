using Microsoft.Maui.Graphics;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The plate at the top of the screen: its width round the notch, what fits beside it, and where popouts hang.</summary>
public class TopPlateLayoutTests
{
    /// <summary>A notched MacBook's display, and its camera.</summary>
    static readonly Rect Display = new(0, 0, 1800, 1169);
    const double Notch = 220;
    const double Depth = 39;

    static readonly TopPlateWidget Music = new("Music", WidgetSize.Large, 60, 150, 300);
    static readonly TopPlateWidget Cpu = new("Cpu", WidgetSize.Medium, 60, 120, 260);
    static readonly TopPlateWidget Weather = new("Weather", WidgetSize.Medium, 60, 120);
    static readonly TopPlateWidget Recording = new("MeetingRecording", WidgetSize.Small, 70, Always: true);

    static string Shown(IEnumerable<FittedWidget> fitted) => String.Join(' ', fitted.Select(f => $"{f.Id}:{f.Size?.ToString() ?? "-"}"));

    [Theory]
    [InlineData(0, 220)]
    [InlineData(0.5, 1010)]
    [InlineData(1, 1800)]
    [InlineData(7, 1800)]
    [InlineData(-1, 220)]
    public void Goes_from_the_notch_to_the_whole_width(double share, double width)
    {
        var plate = TopPlateLayout.Frame(Display, Notch, Depth, share);

        Assert.Equal(width, plate.Width);
        Assert.Equal(0, plate.Y);
        Assert.Equal(Display.Center.X, plate.Center.X);
    }

    [Fact]
    public void Stays_on_a_display_that_is_not_the_first()
    {
        var second = new Rect(1800, -200, 2560, 1440);

        var plate = TopPlateLayout.Frame(second, Notch, Depth, 1);

        Assert.Equal(new Rect(1800, -200, 2560, Depth), plate);
    }

    [Fact]
    public void Dragging_an_end_gives_the_width_back()
    {
        var share = TopPlateLayout.ShareOf(Display, Notch, 1010);

        Assert.Equal(1010, TopPlateLayout.Frame(Display, Notch, Depth, share).Width);
        Assert.Equal(0, TopPlateLayout.ShareOf(Display, Notch, 10));
        Assert.Equal(0, TopPlateLayout.ShareOf(new Rect(0, 0, 200, 100), Notch, 200));
    }

    [Fact]
    public void Only_a_plate_that_reaches_the_corner_keeps_clear_of_the_indicator()
    {
        var full = TopPlateLayout.Frame(Display, Notch, Depth, 1);
        var wide = TopPlateLayout.Frame(Display, Notch, Depth, 0.5);

        Assert.Equal(782, TopPlateLayout.SideRoom(Display, full, Notch, right: false, hasIndicator: true));
        Assert.Equal(756, TopPlateLayout.SideRoom(Display, full, Notch, right: true, hasIndicator: true));
        Assert.Equal(782, TopPlateLayout.SideRoom(Display, full, Notch, right: true, hasIndicator: false));
        Assert.Equal(387, TopPlateLayout.SideRoom(Display, wide, Notch, right: true, hasIndicator: true));
    }

    [Fact]
    public void Just_the_notch_has_no_room_beside_it()
    {
        var plate = TopPlateLayout.Frame(Display, Notch, Depth, 0);

        Assert.Equal(0, TopPlateLayout.SideRoom(Display, plate, Notch, right: false, hasIndicator: false));
    }

    [Theory]
    // 300 + 120 + 120, and the spacing after each.
    [InlineData(552, "Music:Large Cpu:Medium Weather:Medium")]
    [InlineData(551, "Music:Large Cpu:Medium Weather:Small")]
    [InlineData(491, "Music:Large Cpu:Small Weather:Small")]
    [InlineData(431, "Music:Medium Cpu:Small Weather:Small")]
    [InlineData(281, "Music:Small Cpu:Small Weather:Small")]
    [InlineData(191, "Music:Small Cpu:Small Weather:-")]
    [InlineData(127, "Music:Small Cpu:- Weather:-")]
    [InlineData(0, "Music:- Cpu:- Weather:-")]
    public void Shrinks_from_the_outside_in_before_leaving_any_out(double room, string expected)
        => Assert.Equal(expected, Shown(TopPlateLayout.Fit([Music, Cpu, Weather], room)));

    [Fact]
    public void Never_leaves_out_what_has_to_be_seen()
    {
        Assert.Equal("Music:- MeetingRecording:Small", Shown(TopPlateLayout.Fit([Music, Recording], 80)));
        Assert.Equal("MeetingRecording:Small Music:-", Shown(TopPlateLayout.Fit([Recording, Music], 0)));
    }

    [Fact]
    public void A_size_a_widget_lacks_is_the_next_smaller()
    {
        var fitted = TopPlateLayout.Fit([Weather with { Wanted = WidgetSize.Large }, Recording with { Wanted = WidgetSize.Large }], 1000);

        Assert.Equal("Weather:Medium MeetingRecording:Small", Shown(fitted));
        Assert.Equal([120d, 70d], fitted.Select(f => f.Width));
    }

    [Theory]
    [InlineData(900, 710)]
    [InlineData(20, 8)]
    [InlineData(1790, 1412)]
    public void A_popout_is_under_its_widget_and_on_the_display(double centre, double x)
    {
        var plate = TopPlateLayout.Frame(Display, Notch, Depth, 1);

        Assert.Equal(new Point(x, Depth), TopPlateLayout.Popout(Display, plate, centre, 380, TopPlateStyle.Solid));
        Assert.Equal(new Point(x, Depth + TopPlateLayout.IslandGap), TopPlateLayout.Popout(Display, plate, centre, 380, TopPlateStyle.Islands));
    }
}
