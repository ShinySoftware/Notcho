using Microsoft.Maui.Graphics;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The plate at the top of the screen: its width round the notch, what fits beside it, and where popouts hang.</summary>
public class TopPlateLayoutTests
{
    /// <summary>A notched MacBook's display, and its camera.</summary>
    static readonly Rect Display = new(0, 0, 1800, 1169);
    const double Depth = 39;
    static readonly Rect Notch = TopPlateLayout.Notch(Display, 220, Depth);
    /// <summary>The notch dragged towards the left, on a display without a camera.</summary>
    static readonly Rect Moved = TopPlateLayout.Notch(Display, 220, Depth, 0.25);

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
        var plate = TopPlateLayout.Frame(Display, Notch, share);

        Assert.Equal(width, plate.Width);
        Assert.Equal(0, plate.Y);
        Assert.Equal(Display.Center.X, plate.Center.X);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.3)]
    [InlineData(1)]
    public void Always_holds_the_notch_where_it_is(double share)
    {
        Assert.Equal(new Rect(340, 0, 220, Depth), Moved);

        var plate = TopPlateLayout.Frame(Display, Moved, share);

        Assert.True(plate.Contains(Moved));
        Assert.Equal(share == 1 ? Display.Width : plate.Width, plate.Width);
    }

    [Fact]
    public void A_notch_at_the_side_stays_on_the_display()
    {
        Assert.Equal(0, TopPlateLayout.Notch(Display, 220, Depth, 0).X);
        Assert.Equal(1800, TopPlateLayout.Notch(Display, 220, Depth, 1).Right);
    }

    [Fact]
    public void Stays_on_a_display_that_is_not_the_first()
    {
        var second = new Rect(1800, -200, 2560, 1440);

        var plate = TopPlateLayout.Frame(second, TopPlateLayout.Notch(second, 220, Depth), 1);

        Assert.Equal(new Rect(1800, -200, 2560, Depth), plate);
    }

    [Fact]
    public void Dragging_an_end_gives_the_width_back()
    {
        var share = TopPlateLayout.ShareOf(Display, Notch, 395, right: false);

        Assert.Equal(395, TopPlateLayout.Frame(Display, Notch, share).X);
        Assert.Equal(share, TopPlateLayout.ShareOf(Display, Notch, 1405, right: true));
        Assert.Equal(0, TopPlateLayout.ShareOf(Display, Notch, 850, right: false));
        Assert.Equal(0, TopPlateLayout.ShareOf(Display, TopPlateLayout.Notch(Display, 220, Depth, 0), 0, right: false));
    }

    [Fact]
    public void Only_a_plate_that_reaches_the_corner_keeps_clear_of_the_indicator()
    {
        var full = TopPlateLayout.Frame(Display, Notch, 1);
        var wide = TopPlateLayout.Frame(Display, Notch, 0.5);

        Assert.Equal(782, TopPlateLayout.SideRoom(Display, full, Notch, right: false, hasIndicator: true));
        Assert.Equal(756, TopPlateLayout.SideRoom(Display, full, Notch, right: true, hasIndicator: true));
        Assert.Equal(782, TopPlateLayout.SideRoom(Display, full, Notch, right: true, hasIndicator: false));
        Assert.Equal(387, TopPlateLayout.SideRoom(Display, wide, Notch, right: true, hasIndicator: true));
    }

    [Fact]
    public void The_room_beside_a_moved_notch_is_each_sides_own()
    {
        var plate = TopPlateLayout.Frame(Display, Moved, 1);

        Assert.Equal(332, TopPlateLayout.SideRoom(Display, plate, Moved, right: false, hasIndicator: false));
        Assert.Equal(1232, TopPlateLayout.SideRoom(Display, plate, Moved, right: true, hasIndicator: false));
    }

    [Fact]
    public void Just_the_notch_has_no_room_beside_it()
    {
        var plate = TopPlateLayout.Frame(Display, Notch, 0);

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
    [InlineData(1400, 1210)]
    [InlineData(400, 210)]
    // Beside the notch (790 to 1010): pushed to its own side rather than across it.
    [InlineData(1040, 1010)]
    [InlineData(760, 410)]
    // Near the ends: kept on the display.
    [InlineData(20, 8)]
    [InlineData(1790, 1412)]
    public void A_popout_is_under_its_widget_on_the_display_and_clear_of_the_notch(double centre, double x)
    {
        var plate = TopPlateLayout.Frame(Display, Notch, 1);

        Assert.Equal(new Point(x, Depth), TopPlateLayout.Popout(Display, Notch, plate, centre, 380, TopPlateStyle.Solid));
        Assert.Equal(new Point(x, Depth + TopPlateLayout.IslandGap), TopPlateLayout.Popout(Display, Notch, plate, centre, 380, TopPlateStyle.Islands));
    }

    [Theory]
    // The notch from 635 to 1165; a popout from the camera's edge reaching past its right end.
    [InlineData(1010, 640, -375, 485, 12, 12, 0, 0, 12)]
    // Wholly under the right wing: the notch keeps both its corners.
    [InlineData(1010, 100, -375, -55, 12, 12, 12, 0, 0)]
    // Ending where the notch does: one straight side.
    [InlineData(1010, 155, -375, 0, 0, 12, 0, 0, 0)]
    // Nearly so: a curve that fits.
    [InlineData(1010, 165, -375, 10, 5, 12, 0, 0, 5)]
    public void A_popout_joins_the_notch_on_both_sides(double left, double width, double overLeft, double overRight, double rightCurve, double notchLeft, double notchRight, double popoutLeft, double popoutRight)
    {
        var join = TopPlateLayout.Join(635, 1165, left, width);

        Assert.Equal(new PopoutJoin(overLeft, overRight), join);
        Assert.Equal(rightCurve, PopoutJoin.CurveOf(join.Right));
        Assert.Equal((notchLeft, notchRight), (PopoutJoin.NotchCorner(join.Left), PopoutJoin.NotchCorner(join.Right)));
        Assert.Equal((popoutLeft, popoutRight), (PopoutJoin.PopoutCorner(join.Left), PopoutJoin.PopoutCorner(join.Right)));
    }

    [Fact]
    public void A_popout_too_wide_for_its_side_stays_on_the_display()
    {
        var plate = TopPlateLayout.Frame(Display, Moved, 1);

        Assert.Equal(TopPlateLayout.PopoutMargin, TopPlateLayout.Popout(Display, Moved, plate, 200, 500, TopPlateStyle.Solid).X);
    }

    [Fact]
    public void Widgets_run_away_from_the_notch_on_both_sides_and_never_over_it()
    {
        var notch = new Rect(600, 0, 300, 38);
        FittedWidget[] side = [new("near", WidgetSize.Small, 40), new("out", null, 0), new("far", WidgetSize.Medium, 90)];

        var right = TopPlateLayout.Arrange(notch, side, right: true, TopPlateStyle.Solid);
        var left = TopPlateLayout.Arrange(notch, side, right: false, TopPlateStyle.Solid);

        Assert.Equal([new Rect(904, 0, 40, 38), new Rect(948, 0, 90, 38)], right.Select(w => w.Frame));
        Assert.Equal([new Rect(556, 0, 40, 38), new Rect(462, 0, 90, 38)], left.Select(w => w.Frame));
        Assert.Equal(["near", "far"], right.Select(w => w.Id));
    }

    [Fact]
    public void An_island_holds_its_side_and_stays_off_the_notch()
    {
        var notch = new Rect(600, 0, 300, 38);
        FittedWidget[] side = [new("near", WidgetSize.Small, 40), new("far", WidgetSize.Medium, 90)];

        var right = TopPlateLayout.Island(TopPlateLayout.Arrange(notch, side, right: true, TopPlateStyle.Islands))!.Value;
        var left = TopPlateLayout.Island(TopPlateLayout.Arrange(notch, side, right: false, TopPlateStyle.Islands))!.Value;

        Assert.Equal(new Rect(908, 4, 146, 30), right);
        Assert.Equal(notch.X - TopPlateLayout.IslandSide, left.Right);
        Assert.Equal(right.Width, left.Width);
        Assert.Null(TopPlateLayout.Island([]));
    }

    [Fact]
    public void Islands_that_fill_their_room_stay_on_the_plate()
    {
        var display = new Rect(0, 0, 1800, 1169);
        var notch = new Rect(600, 0, 300, 38);
        var plate = TopPlateLayout.Frame(display, notch, 0.5);
        var room = TopPlateLayout.SideRoom(display, plate, notch, right: true, hasIndicator: true) - TopPlateLayout.Ends(TopPlateStyle.Islands);

        var fitted = TopPlateLayout.Fit([new TopPlateWidget("all", WidgetSize.Small, room - TopPlateLayout.Spacing)], room);
        var island = TopPlateLayout.Island(TopPlateLayout.Arrange(notch, fitted, right: true, TopPlateStyle.Islands))!.Value;

        Assert.True(island.Right <= plate.Right);
    }

    [Fact]
    public void Picked_widgets_are_read_back_as_they_were_saved()
    {
        TopPlateWidgetSetting[] picked = [new(false, "Music", WidgetSize.Large), new(true, "Clock", WidgetSize.Medium)];

        Assert.Equal(picked, TopPlateWidgetSetting.Parse(picked.Select(w => w.ToString())));
        Assert.Equal([new TopPlateWidgetSetting(true, "Cpu", WidgetSize.Small)], TopPlateWidgetSetting.Parse(["", "Up|Cpu|Small", "Right|Cpu|Huge", "Left|Cpu|Large"]));
    }

    [Fact]
    public void A_new_plate_leaves_out_what_the_notch_shows()
    {
        var start = TopPlateWidgetSetting.Defaults(["Music", "Weather"]);

        Assert.DoesNotContain(start, w => w.Id is "Music" or "Weather");
        Assert.Contains(start, w => w.Right);
        Assert.Contains(start, w => !w.Right);
    }

    [Fact]
    public void An_end_is_taken_hold_of_only_at_its_very_end()
    {
        Assert.Equal(false, TopPlateLayout.GripAt(new Point(243, 10), 38, 242, 1558));
        Assert.Equal(true, TopPlateLayout.GripAt(new Point(1555, 10), 38, 242, 1558));
        Assert.Null(TopPlateLayout.GripAt(new Point(260, 10), 38, 242, 1558));
        Assert.Null(TopPlateLayout.GripAt(new Point(241, 10), 38, 242, 1558));
        Assert.Null(TopPlateLayout.GripAt(new Point(243, 60), 38, 242, 1558));
        Assert.Null(TopPlateLayout.GripAt(new Point(1555, 10), 38, 242, null));
    }

    [Theory]
    [InlineData(0.02, 0)]
    [InlineData(0.4321, 0.432)]
    [InlineData(0.98, 1)]
    public void A_dragged_end_settles(double share, double settled) => Assert.Equal(settled, TopPlateLayout.Settle(share));

    [Fact]
    public void What_is_pinned_is_drawn_over_what_it_stands_in_for()
    {
        var plate = TopPlateLayout.Frame(Display, Notch, 1);

        var pinned = TopPlateLayout.Pin(plate, Notch, "AppMenu", 10, 523)!;

        Assert.Equal(new Rect(10, 0, 523, Depth), pinned.Frame);
        Assert.False(pinned.Right);
        Assert.Equal(Notch.X - 533 - TopPlateLayout.Spacing, TopPlateLayout.RoomBeside(700, Notch, [pinned], right: false));
        Assert.Equal(700, TopPlateLayout.RoomBeside(700, Notch, [pinned], right: true));
    }

    [Fact]
    public void Nothing_is_pinned_where_the_plate_does_not_reach_or_the_notch_is()
    {
        Assert.Null(TopPlateLayout.Pin(TopPlateLayout.Frame(Display, Notch, 0.6), Notch, "AppMenu", 10, 523));
        Assert.Null(TopPlateLayout.Pin(TopPlateLayout.Frame(Display, Notch, 1), Notch, "AppMenu", 10, Notch.X));
        Assert.Null(TopPlateLayout.Pin(TopPlateLayout.Frame(Display, Notch, 1), Notch, "AppMenu", 10, 0));
    }

    [Fact]
    public void What_is_pinned_has_an_island_of_its_own()
    {
        var plate = TopPlateLayout.Frame(Display, Notch, 1);
        var pinned = TopPlateLayout.Pin(plate, Notch, "AppMenu", 10, 300)!;
        var beside = TopPlateLayout.Arrange(Notch, TopPlateLayout.Fit([Cpu], 200), right: false, TopPlateStyle.Islands);

        var islands = TopPlateLayout.Islands([pinned, .. beside]);

        Assert.Equal(2, islands.Count);
        Assert.True(islands[0].Frame.Right < islands[1].Frame.X);
    }

    [Fact]
    public void Only_a_solid_plate_the_whole_width_holds_the_notch()
    {
        Assert.True(TopPlateLayout.HoldsNotch(TopPlateStyle.Solid, TopPlateLayout.Frame(Display, Notch, 1), Display.Width));
        Assert.False(TopPlateLayout.HoldsNotch(TopPlateStyle.Solid, TopPlateLayout.Frame(Display, Notch, 0.7), Display.Width));
        Assert.False(TopPlateLayout.HoldsNotch(TopPlateStyle.Islands, TopPlateLayout.Frame(Display, Notch, 1), Display.Width));
        Assert.False(TopPlateLayout.HoldsNotch(TopPlateStyle.Solid, TopPlateLayout.Frame(Display, Notch, 0), Display.Width));
    }

    [Fact]
    public void The_notch_middle_is_where_its_window_would_be()
    {
        // Over the camera wherever it was dragged, on a display with one.
        Assert.Equal(900, TopPlateLayout.NotchMiddle(Display.Width, 0.25, 220, hugsCamera: true));
        Assert.Equal(450, TopPlateLayout.NotchMiddle(Display.Width, 0.25, 220, hugsCamera: false));
        // Kept on the display at its width.
        Assert.Equal(110, TopPlateLayout.NotchMiddle(Display.Width, 0, 220, hugsCamera: false));
        Assert.Equal(1690, TopPlateLayout.NotchMiddle(Display.Width, 1, 220, hugsCamera: false));
    }
}
