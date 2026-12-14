using System.Text.Json;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Deck.Tests;

/// <summary>
/// The jog dials: the keys each notch presses, the shuttle's speeds, notches counted from a drag or a scroll, the wire's
/// old and new dial requests, and the starting deck's jog dials.
/// </summary>
public sealed class JogDialTests
{
    [Theory]
    [InlineData(3, 1, 3)]
    [InlineData(-3, 1, -3)]
    [InlineData(2, 3, 6)]
    [InlineData(-1, 0.2, -1)]
    [InlineData(0, 5, 0)]
    [InlineData(500, 1, JogDials.MaxPresses)]
    [InlineData(-500, 1, -JogDials.MaxPresses)]
    public void A_turn_takes_its_notches_times_the_step_never_none_and_never_too_many(int notches, double step, int expected)
        => Assert.Equal(expected, JogDials.Steps(notches, step));

    [Fact]
    public void The_frames_dial_presses_an_arrow_a_notch()
    {
        Assert.Equal([JogDials.Next, JogDials.Next], JogDials.FrameKeys(2));
        Assert.Equal([JogDials.Previous, JogDials.Previous, JogDials.Previous], JogDials.FrameKeys(-3));
        Assert.Empty(JogDials.FrameKeys(0));
        Assert.Equal("ArrowRight", JogDials.Next.Code);
        Assert.Equal("ArrowLeft", JogDials.Previous.Code);
        Assert.Equal("Space", JogDials.PlayPause.Code);
    }

    [Fact]
    public void The_scroll_dial_scrolls_down_turning_forward()
    {
        Assert.Equal(3 * JogDials.PixelsPerLine, JogDials.ScrollPixels(3));
        Assert.Equal(-JogDials.PixelsPerLine, JogDials.ScrollPixels(-1));
    }

    [Fact]
    public void The_shuttle_speeds_up_with_L_a_notch_at_a_time()
    {
        var shuttle = new ShuttleState();
        Assert.Equal([JogDials.Forward], shuttle.Turn(1));
        Assert.Equal([JogDials.Forward, JogDials.Forward], shuttle.Turn(2));
        Assert.Equal(3, shuttle.Speed);
        Assert.Equal(4, ShuttleState.Times(shuttle.Speed));
    }

    [Fact]
    public void The_shuttle_slows_by_stopping_and_pressing_up_to_the_new_speed()
    {
        var shuttle = new ShuttleState();
        shuttle.Turn(3);
        Assert.Equal([JogDials.Stop, JogDials.Forward], shuttle.Turn(-2));
        Assert.Equal([JogDials.Stop], shuttle.Turn(-1));
        Assert.Equal([JogDials.Backward, JogDials.Backward], shuttle.Turn(-2));
        // Back the other way past the stop: K, then L.
        Assert.Equal([JogDials.Stop, JogDials.Forward], shuttle.Turn(3));
    }

    [Fact]
    public void The_shuttle_stops_at_its_fastest_and_a_press_stops_it()
    {
        var shuttle = new ShuttleState();
        shuttle.Turn(ShuttleState.MaxSpeed);
        Assert.Empty(shuttle.Turn(5));
        Assert.Equal(8, ShuttleState.Times(shuttle.Speed));
        Assert.Equal([JogDials.Stop], shuttle.Halt());
        Assert.Equal(0, shuttle.Speed);
        Assert.Equal("KeyK", JogDials.Stop.Code);
        Assert.Equal("KeyJ", JogDials.Backward.Code);
        Assert.Equal("KeyL", JogDials.Forward.Code);
    }

    [Fact]
    public void Notches_are_counted_from_a_movement_in_pieces_either_way()
    {
        var counter = new NotchCounter(10);
        Assert.Equal(0, counter.Add(4));
        Assert.Equal(0, counter.Add(4));
        Assert.Equal(1, counter.Add(4));
        Assert.Equal(2, counter.Add(19));
        // Back the other way: what was left over counts first.
        Assert.Equal(-1, counter.Add(-15));
        counter.Reset();
        Assert.Equal(-3, counter.Add(-35));
        Assert.Equal(0, counter.Add(Double.NaN));
    }

    [Fact]
    public void A_dial_request_from_before_has_no_turn_and_one_now_has_one()
    {
        var old = JsonSerializer.Deserialize("{\"value\":42}", DeckJson.Default.DialRequest)!;
        Assert.Equal(42, old.Value);
        Assert.Null(old.Turn);

        var turn = JsonSerializer.Deserialize("{\"turn\":-3}", DeckJson.Default.DialRequest)!;
        Assert.Equal(-3, turn.Turn);

        Assert.Contains("\"turn\":5", JsonSerializer.Serialize(new DialRequest(Turn: 5), DeckJson.Default.DialRequest));
    }

    [Fact]
    public void A_dial_from_before_relative_dials_is_a_slider()
    {
        var face = new ResolvedFace("volume", null, "#FFFFFF", "#1C1C1E", "Volume");
        var dial = new DialView("d", face, null, face, null, false, true, false, 0, 100, 5, 40, "40%", "#FFC93C", "Volume");
        var json = JsonSerializer.Serialize(dial, DeckJson.Default.DialView).Replace(",\"relative\":false", "");

        Assert.False(JsonSerializer.Deserialize(json, DeckJson.Default.DialView)!.Relative);
    }

    static DeckDialAction Wheel(string id, bool available = true) => new()
    {
        Id = id, Name = id, Look = new ActionLook("dial", null, "#FFC93C", false),
        Available = () => available,
        Turn = _ => Task.CompletedTask
    };

    [Fact]
    public void The_jog_dials_go_in_a_folders_empty_dial_slots_once()
    {
        var layout = DeckLayoutEditor.Empty(DeckGridSize.Large, 2);
        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(DeckLayoutEditor.RootId, 31), "More", out var more);
        var dials = new[] { Wheel(JogDials.Frames), Wheel(JogDials.Scroll) }.ToDictionary(d => d.Id);
        DeckDialAction? Find(string id) => dials.GetValueOrDefault(id);

        layout = DeckDefaults.FillDials(layout, Find, more, DeckDefaults.MoreDials);
        Assert.Equal([JogDials.Frames, JogDials.Scroll], layout.Folder(more)!.Dials.Select(d => d?.ActionId));

        // Topped up again: nothing doubles, nothing moves.
        var again = DeckDefaults.FillDials(layout, Find, more, DeckDefaults.MoreDials);
        Assert.Equal(layout.Folder(more)!.Dials.Select(d => d?.Id), again.Folder(more)!.Dials.Select(d => d?.Id));
        // The root's dials are left alone.
        Assert.All(layout.Root.Dials, Assert.Null);
    }

    [Fact]
    public void A_dial_someone_put_there_stays_and_one_this_computer_cant_turn_is_left_out()
    {
        var layout = DeckLayoutEditor.Empty(DeckGridSize.Large, 2);
        var root = DeckLayoutEditor.RootId;
        layout = DeckLayoutEditor.SetDial(layout, new DeckSlot(root, 0, IsDial: true), new DeckDial { Id = "mine", ActionId = "dial.volume" });
        var dials = new[] { Wheel(JogDials.Frames, available: false), Wheel(JogDials.Scroll) }.ToDictionary(d => d.Id);

        layout = DeckDefaults.FillDials(layout, id => dials.GetValueOrDefault(id), root, DeckDefaults.MoreDials);

        Assert.Equal(["dial.volume", JogDials.Scroll], layout.Root.Dials.Select(d => d?.ActionId));
    }

    [Fact]
    public void A_deck_without_dials_gets_none()
    {
        var layout = DeckLayoutEditor.Empty(DeckGridSize.Large, 0);
        var dials = new[] { Wheel(JogDials.Frames) }.ToDictionary(d => d.Id);

        var filled = DeckDefaults.FillDials(layout, id => dials.GetValueOrDefault(id), DeckLayoutEditor.RootId, DeckDefaults.MoreDials);

        Assert.Empty(filled.Root.Dials);
    }

    [Fact]
    public void The_jog_dial_ids_are_the_deck_chips_and_unique()
    {
        string[] ids = [JogDials.Frames, JogDials.Scroll, JogDials.Shuttle, JogDials.Slides];
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.All(ids, id => Assert.StartsWith("dial.jog.", id));
    }
}
