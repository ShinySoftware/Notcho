using Notcho.Services;
using SkiaSharp;

namespace Notcho.Deck.Tests;

public class ClipboardHistoryTests
{
    static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    static ClipboardItem Text(int minute, bool pinned = false)
        => new($"t{minute}", $"text {minute}", Start.AddMinutes(minute), pinned);

    static ClipboardItem Image(int minute, long bytes = 1000, bool pinned = false, string? hash = null)
        => new($"i{minute}", "", Start.AddMinutes(minute), pinned, hash ?? $"hash{minute}", 100, 80, bytes);

    [Fact]
    public void Nothing_overflows_within_the_limits()
    {
        var items = Enumerable.Range(0, 5).Select(m => Text(m)).Concat([Image(10), Image(11)]).ToList();

        Assert.Empty(ClipboardHistory.Overflow(items, limit: 7, imageLimit: 2, imageBudget: 10_000));
    }

    [Fact]
    public void The_oldest_unpinned_entries_fall_off_past_the_limit()
    {
        var items = Enumerable.Range(0, 6).Select(m => Text(m)).ToList();

        var overflow = ClipboardHistory.Overflow(items, limit: 4);

        Assert.Equal(["t1", "t0"], overflow.Select(i => i.Id));
    }

    [Fact]
    public void Pinned_entries_never_fall_off_and_dont_count()
    {
        var items = new List<ClipboardItem> { Text(0, pinned: true), Text(1), Text(2), Text(3), Image(4, pinned: true, bytes: 999_999) };

        var overflow = ClipboardHistory.Overflow(items, limit: 2, imageLimit: 0, imageBudget: 1);

        Assert.Equal(["t1"], overflow.Select(i => i.Id));
    }

    [Fact]
    public void Images_past_their_own_limit_fall_off_while_text_stays()
    {
        var items = new List<ClipboardItem> { Image(0), Text(1), Image(2), Image(3), Text(4) };

        var overflow = ClipboardHistory.Overflow(items, limit: 10, imageLimit: 2);

        Assert.Equal(["i0"], overflow.Select(i => i.Id));
    }

    [Fact]
    public void Images_past_the_disk_budget_fall_off_but_the_newest_always_stays()
    {
        var items = new List<ClipboardItem> { Image(0, 400), Image(1, 400), Image(2, 400), Image(3, 5000) };

        var overflow = ClipboardHistory.Overflow(items, limit: 10, imageLimit: 10, imageBudget: 1000);

        // The newest is bigger than the whole budget and still kept; nothing else fits beside it.
        Assert.Equal(["i2", "i1", "i0"], overflow.Select(i => i.Id));
    }

    [Fact]
    public void A_removed_images_files_go_unless_another_entry_still_shows_them()
    {
        var removed = new List<ClipboardItem> { Image(0, hash: "shared"), Image(1, hash: "alone"), Text(2) };
        var remaining = new List<ClipboardItem> { Image(3, hash: "shared"), Text(4) };

        Assert.Equal(["alone"], ClipboardHistory.Orphans(removed, remaining));
    }

    [Theory]
    [InlineData("hello world", ClipboardKind.Text)]
    [InlineData("https://github.com/shinyorg/notcho", ClipboardKind.Link)]
    [InlineData("www.example.com", ClipboardKind.Link)]
    [InlineData("mailto:someone@example.com", ClipboardKind.Link)]
    [InlineData("see https://example.com", ClipboardKind.Text)]
    [InlineData("#FF9F0A", ClipboardKind.Colour)]
    [InlineData("#abc", ClipboardKind.Colour)]
    [InlineData("rgb(10, 20, 30)", ClipboardKind.Colour)]
    [InlineData("rgba(10 20 30 / 50%)", ClipboardKind.Colour)]
    [InlineData("#hashtag", ClipboardKind.Text)]
    [InlineData("/Users/me/Documents/My Report.pdf", ClipboardKind.File)]
    [InlineData("~/Downloads", ClipboardKind.File)]
    [InlineData(@"C:\Windows\notepad.exe", ClipboardKind.File)]
    [InlineData("file:///tmp/a.txt", ClipboardKind.File)]
    [InlineData("/s is how you strike things out in this chat", ClipboardKind.Text)]
    [InlineData("line one\nhttps://example.com", ClipboardKind.Text)]
    public void Entries_are_told_apart(string text, ClipboardKind kind)
        => Assert.Equal(kind, ClipboardHistory.Kind(new ClipboardItem("x", text, Start, false)));

    [Fact]
    public void An_image_entry_is_an_image_whatever_its_text()
        => Assert.Equal(ClipboardKind.Image, ClipboardHistory.Kind(Image(0) with { Text = "#fff" }));

    [Theory]
    [InlineData("hello world", ClipboardFilter.Text)]
    [InlineData("https://example.com/a", ClipboardFilter.Text)]
    [InlineData("#FF9F0A", ClipboardFilter.Text)]
    [InlineData("/Users/me/notes.txt", ClipboardFilter.Files)]
    public void Text_links_and_colours_file_under_Text_and_paths_under_Files(string text, ClipboardFilter expected)
    {
        var item = new ClipboardItem("x", text, Start, false);

        Assert.True(ClipboardHistory.Matches(item, ClipboardFilter.All));
        foreach (var filter in new[] { ClipboardFilter.Images, ClipboardFilter.Files, ClipboardFilter.Text })
            Assert.Equal(filter == expected, ClipboardHistory.Matches(item, filter));
    }

    [Fact]
    public void Filtering_keeps_the_order_and_only_the_kind_asked_for()
    {
        var items = new List<ClipboardItem>
        {
            Text(5, pinned: true), Image(4), new("f", "~/Downloads/a.zip", Start.AddMinutes(3), false), Text(2), Image(1)
        };

        Assert.Equal(["i4", "i1"], ClipboardHistory.Filter(items, ClipboardFilter.Images).Select(i => i.Id));
        Assert.Equal(["f"], ClipboardHistory.Filter(items, ClipboardFilter.Files).Select(i => i.Id));
        Assert.Equal(["t5", "t2"], ClipboardHistory.Filter(items, ClipboardFilter.Text).Select(i => i.Id));
        Assert.Equal(items, ClipboardHistory.Filter(items, ClipboardFilter.All));
    }

    [Theory]
    [InlineData("#FF9F0A", 0xFF9F0AFFu)]
    [InlineData("#abc", 0xAABBCCFFu)]
    [InlineData("#11223344", 0x11223344u)]
    [InlineData("rgb(255, 0, 128)", 0xFF0080FFu)]
    [InlineData("rgba(0,0,0,0.5)", 0x00000080u)]
    public void Colours_are_read(string text, uint rgba)
    {
        Assert.True(ClipboardHistory.TryColour(text, out var read));
        Assert.Equal(rgba, read);
    }

    [Fact]
    public void Out_of_range_colours_are_not_colours()
    {
        Assert.False(ClipboardHistory.TryColour("rgb(300, 0, 0)", out _));
        Assert.False(ClipboardHistory.TryColour("rgba(0, 0, 0, 2)", out _));
    }

    [Fact]
    public void Links_split_into_host_and_path()
    {
        Assert.Equal(("github.com", "/shinyorg/notcho?tab=readme"), ClipboardHistory.SplitLink("https://www.github.com/shinyorg/notcho?tab=readme"));
        Assert.Equal(("example.com", ""), ClipboardHistory.SplitLink("https://example.com/"));
        Assert.Equal(("someone@example.com", ""), ClipboardHistory.SplitLink("mailto:someone@example.com"));
    }

    [Fact]
    public void Paths_split_into_name_and_folder()
    {
        Assert.Equal(("My Report.pdf", "/Users/me/Documents"), ClipboardHistory.SplitPath("/Users/me/Documents/My Report.pdf"));
        Assert.Equal(("Downloads", "~"), ClipboardHistory.SplitPath("~/Downloads/"));
    }

    [Fact]
    public void A_snippet_keeps_lines_but_not_runs_of_blank_ones()
    {
        var snippet = ClipboardHistory.Snippet("\n\nfirst\tline   \n\n\n\nsecond\n\n");

        Assert.Equal("first line\n\nsecond", snippet);
    }

    [Fact]
    public void A_long_snippet_is_cut_short()
    {
        var snippet = ClipboardHistory.Snippet(new string('a', 1000), max: 50);

        Assert.Equal(51, snippet.Length);
        Assert.EndsWith("…", snippet);
    }
}

public sealed class ClipboardImageStoreTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-clipboard-tests", Guid.NewGuid().ToString("N"));
    readonly ClipboardImageStore store;

    public ClipboardImageStoreTests() => this.store = new ClipboardImageStore(this.folder);

    public void Dispose()
    {
        if (Directory.Exists(this.folder))
            Directory.Delete(this.folder, recursive: true);
    }

    [Fact]
    public void The_same_bytes_hash_the_same_and_different_bytes_differently()
    {
        Assert.Equal(ClipboardImageStore.Hash([1, 2, 3]), ClipboardImageStore.Hash([1, 2, 3]));
        Assert.NotEqual(ClipboardImageStore.Hash([1, 2, 3]), ClipboardImageStore.Hash([1, 2, 4]));
    }

    [Fact]
    public void A_saved_image_reads_back_with_its_thumbnail()
    {
        this.store.Save("abc", [1, 2, 3], [9]);

        Assert.True(this.store.Has("abc"));
        Assert.Equal([1, 2, 3], this.store.Image("abc"));
        Assert.Equal([9], this.store.Thumbnail("abc"));
        Assert.Equal([9], this.store.CachedThumbnail("abc"));
    }

    [Fact]
    public void A_thumbnail_is_read_from_disk_once_then_from_memory()
    {
        this.store.Save("abc", [1], [7]);
        var fresh = new ClipboardImageStore(this.folder);

        Assert.Null(fresh.CachedThumbnail("abc"));
        Assert.Equal([7], fresh.Thumbnail("abc"));
        File.Delete(fresh.ThumbnailPath("abc"));
        Assert.Equal([7], fresh.Thumbnail("abc"));
    }

    [Fact]
    public void Deleting_takes_both_files_and_the_cached_thumbnail()
    {
        this.store.Save("abc", [1], [2]);

        this.store.Delete("abc");

        Assert.False(this.store.Has("abc"));
        Assert.False(File.Exists(this.store.ThumbnailPath("abc")));
        Assert.Null(this.store.CachedThumbnail("abc"));
        Assert.Null(this.store.Image("abc"));
    }

    [Fact]
    public void Pruning_deletes_every_file_not_kept_and_leftover_writes()
    {
        this.store.Save("keep", [1], [2]);
        this.store.Save("gone", [3], [4]);
        File.WriteAllBytes(Path.Combine(this.folder, "keep.png.tmp"), [5]);
        File.WriteAllBytes(Path.Combine(this.folder, "stray.txt"), [6]);

        var deleted = this.store.Prune(["keep"]);

        Assert.Equal(4, deleted);
        Assert.Equal(["keep.png", "keep.thumb.png"], Directory.GetFiles(this.folder).Select(Path.GetFileName).Order());
        Assert.Null(this.store.CachedThumbnail("gone"));
        Assert.Equal(2, this.store.Size());
    }

    [Fact]
    public void Pruning_a_folder_that_isnt_there_does_nothing()
        => Assert.Equal(0, this.store.Prune([]));
}

public class ClipboardThumbnailTests
{
    static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Orange);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void A_big_image_is_shrunk_to_cover_a_card()
    {
        var made = ClipboardThumbnail.Create(Png(2000, 1000));

        Assert.NotNull(made);
        Assert.Equal((2000, 1000), (made.Value.Width, made.Value.Height));
        using var thumbnail = SKBitmap.Decode(made.Value.Png);
        // Covers 320 x 220: the height is the side that has to reach.
        Assert.Equal(220, thumbnail.Height);
        Assert.Equal(440, thumbnail.Width);
    }

    [Fact]
    public void A_small_image_is_kept_its_size()
    {
        var made = ClipboardThumbnail.Create(Png(50, 40));

        Assert.NotNull(made);
        using var thumbnail = SKBitmap.Decode(made.Value.Png);
        Assert.Equal((50, 40), (thumbnail.Width, thumbnail.Height));
    }

    [Fact]
    public void Bytes_that_arent_an_image_make_no_thumbnail()
        => Assert.Null(ClipboardThumbnail.Create([1, 2, 3, 4]));
}
