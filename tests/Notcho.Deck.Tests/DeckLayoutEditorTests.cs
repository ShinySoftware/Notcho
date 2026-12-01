using System.Text.Json;

namespace Notcho.Deck.Tests;

public class DeckLayoutEditorTests
{
    static DeckKey Key(string id) => new() { Id = id, ActionId = "media.playpause", Label = id };

    static DeckDial Dial(string id) => new() { Id = id, ActionId = "dial.volume" };

    static readonly string Root = DeckLayoutEditor.RootId;

    static DeckLayout WithKeys(params (int Slot, string Id)[] keys)
    {
        var layout = DeckLayoutEditor.Empty();
        foreach (var (slot, id) in keys)
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(Root, slot), Key(id));
        return layout;
    }

    [Fact]
    public void Moving_onto_an_empty_slot_moves()
    {
        var layout = DeckLayoutEditor.Move(WithKeys((0, "a")), new DeckSlot(Root, 0), new DeckSlot(Root, 4));

        Assert.Null(layout.Root.Keys[0]);
        Assert.Equal("a", layout.Root.Keys[4]?.Id);
    }

    [Fact]
    public void Moving_onto_a_key_swaps()
    {
        var layout = DeckLayoutEditor.Move(WithKeys((0, "a"), (1, "b")), new DeckSlot(Root, 0), new DeckSlot(Root, 1));

        Assert.Equal("b", layout.Root.Keys[0]?.Id);
        Assert.Equal("a", layout.Root.Keys[1]?.Id);
    }

    [Fact]
    public void Keys_and_dials_dont_mix()
    {
        var layout = DeckLayoutEditor.Empty(dialCount: 2);
        layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(Root, 0), Key("a"));
        layout = DeckLayoutEditor.SetDial(layout, new DeckSlot(Root, 0, IsDial: true), Dial("d"));

        var moved = DeckLayoutEditor.Move(layout, new DeckSlot(Root, 0), new DeckSlot(Root, 0, IsDial: true));

        Assert.Same(layout, moved);
    }

    [Fact]
    public void Dials_swap_within_their_row()
    {
        var layout = DeckLayoutEditor.Empty(dialCount: 2);
        layout = DeckLayoutEditor.SetDial(layout, new DeckSlot(Root, 0, true), Dial("d1"));
        layout = DeckLayoutEditor.SetDial(layout, new DeckSlot(Root, 1, true), Dial("d2"));

        layout = DeckLayoutEditor.Move(layout, new DeckSlot(Root, 0, true), new DeckSlot(Root, 1, true));

        Assert.Equal("d2", layout.Root.Dials[0]?.Id);
        Assert.Equal("d1", layout.Root.Dials[1]?.Id);
    }

    [Fact]
    public void A_key_moves_into_a_folders_first_free_slot_past_back_and_up_again()
    {
        var layout = WithKeys((0, "a"));
        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(Root, 1), "Music", out var folderId);

        layout = DeckLayoutEditor.MoveIntoFolder(layout, new DeckSlot(Root, 0), folderId);

        Assert.Null(layout.Root.Keys[0]);
        Assert.Null(layout.Folder(folderId)!.Keys[0]);
        Assert.Equal("a", layout.Folder(folderId)!.Keys[1]?.Id);

        layout = DeckLayoutEditor.MoveUp(layout, new DeckSlot(folderId, 1));

        Assert.Equal("a", layout.Root.Keys[0]?.Id);
    }

    [Fact]
    public void Nothing_goes_in_a_folders_back_slot()
    {
        var layout = DeckLayoutEditor.AddFolder(WithKeys((0, "a")), new DeckSlot(Root, 1), "F", out var folderId);

        var moved = DeckLayoutEditor.Move(layout, new DeckSlot(Root, 0), new DeckSlot(folderId, 0));

        Assert.Same(layout, moved);
    }

    [Fact]
    public void A_folder_cant_go_inside_itself()
    {
        var layout = DeckLayoutEditor.AddFolder(DeckLayoutEditor.Empty(), new DeckSlot(Root, 0), "F", out var folderId);

        var moved = DeckLayoutEditor.MoveIntoFolder(layout, new DeckSlot(Root, 0), folderId);

        Assert.Same(layout, moved);
    }

    [Fact]
    public void Clearing_a_folder_key_removes_the_folder_and_everything_in_it()
    {
        var layout = DeckLayoutEditor.AddFolder(DeckLayoutEditor.Empty(), new DeckSlot(Root, 0), "Outer", out var outer);
        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(outer, 1), "Inner", out var inner);

        layout = DeckLayoutEditor.Clear(layout, new DeckSlot(Root, 0));

        Assert.Single(layout.Folders);
        Assert.Null(layout.Folder(outer));
        Assert.Null(layout.Folder(inner));
    }

    [Fact]
    public void Shrinking_the_grid_keeps_every_key()
    {
        var layout = DeckLayoutEditor.Empty(DeckGridSize.Large);
        for (var i = 0; i < 32; i++)
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(Root, i), Key($"k{i}"));

        Assert.Equal(26, DeckLayoutEditor.Overflow(layout, DeckGridSize.Small));
        var small = DeckLayoutEditor.Resize(layout, DeckGridSize.Small, 0);

        var ids = small.AllKeys.Where(k => k.ActionId != DeckActionIds.Folder).Select(k => k.Id).ToHashSet();
        Assert.Equal(32, ids.Count);
        Assert.All(small.Folders, f => Assert.Equal(6, f.Keys.Count));
        Assert.All(small.Folders.Where(f => !f.IsRoot), f => Assert.Null(f.Keys[0]));
    }

    [Fact]
    public void Shrinking_moves_keys_into_empty_slots_first()
    {
        var layout = DeckLayoutEditor.SetKey(WithKeys((0, "a")), new DeckSlot(Root, 14), Key("z"));

        var small = DeckLayoutEditor.Resize(layout, DeckGridSize.Small, 2);

        Assert.Single(small.Folders);
        Assert.Equal("z", small.Root.Keys[1]?.Id);
        Assert.Equal(2, small.Root.Dials.Count);
    }

    [Fact]
    public void Normalize_repairs_a_layout_read_back()
    {
        var broken = new DeckLayout
        {
            GridSize = DeckGridSize.Small,
            DialCount = 7,
            Folders = [new DeckFolder { Id = "x", Keys = [Key("a"), new DeckKey { Id = "f", ActionId = DeckActionIds.Folder, FolderId = "missing" }] }]
        };

        var layout = DeckLayoutEditor.Normalize(broken);

        Assert.Equal(0, layout.DialCount);
        Assert.Equal(6, layout.Root.Keys.Count);
        Assert.Equal("a", layout.Root.Keys[0]?.Id);
        Assert.Null(layout.Root.Keys[1]);
    }

    [Fact]
    public void A_layout_round_trips_through_json()
    {
        var layout = DeckLayoutEditor.AddFolder(WithKeys((0, "a")), new DeckSlot(Root, 1), "F", out _);
        layout = DeckLayoutEditor.UpdateKey(layout, "a", k => k.WithFace(KeyState.Active, new KeyFace(BackgroundColor: "#FF0000")));

        var json = JsonSerializer.Serialize(layout, DeckJson.Default.DeckLayout);
        var back = DeckLayoutEditor.Normalize(JsonSerializer.Deserialize(json, DeckJson.Default.DeckLayout));

        Assert.Equal(2, back.Folders.Count);
        Assert.Equal("#FF0000", back.Root.Keys[0]?.Active?.BackgroundColor);
        Assert.DoesNotContain("\"root\":", json);
    }

    [Fact]
    public void A_multi_action_keeps_its_steps_in_order_through_json()
    {
        var multi = new DeckKey
        {
            Id = "m",
            ActionId = DeckActionIds.Multi,
            Steps = [new DeckStep("open.url", new Dictionary<string, string> { ["url"] = "github.com" }, 500), new DeckStep("media.playpause", new Dictionary<string, string>())]
        };
        var layout = DeckLayoutEditor.SetKey(DeckLayoutEditor.Empty(), new DeckSlot(Root, 0), multi);

        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(layout, DeckJson.Default.DeckLayout), DeckJson.Default.DeckLayout)!;

        var steps = back.Root.Keys[0]!.Steps;
        Assert.Equal(["open.url", "media.playpause"], steps.Select(s => s.ActionId));
        Assert.Equal(500, steps[0].DelayMs);
        Assert.Equal("github.com", steps[0].AsKey("x").Parameter("url"));
    }
}
