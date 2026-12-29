using System.Text.Json;
using System.Text.Json.Serialization;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

[JsonSerializable(typeof(List<ClipboardItem>))]
sealed partial class ClipboardJson : JsonSerializerContext;

/// <summary>What's on the clipboard after a copy: text, or an image as PNG bytes.</summary>
public sealed record ClipboardCopy(string? Text, byte[]? Png);

/// <summary>
/// What's been copied, text and images, latest first. Copying the same text (or the same image) again
/// moves it back to the top rather than adding it twice, and picking an entry puts it back on the
/// clipboard (which moves it to the top too). Pinned entries stay - first, and out of reach of Clear and
/// the size limits.
/// </summary>
/// <remarks>
/// The list is kept in the settings; images are files in a folder of their own (see
/// <see cref="ClipboardImageStore"/>), each written, thumbnailed and deleted off the main thread, one
/// piece of disk work at a time so a delete never overtakes the write before it. An image that falls off
/// the history, or is deleted, takes its files with it; anything left over is swept up at the next start.
/// </remarks>
[Singleton]
public sealed class ClipboardService
{
    static readonly ClipboardServiceLocalized L = new(Strings.For<ClipboardService>());
    /// <summary>Longer copies are kept cut short, so one huge paste doesn't bloat the settings.</summary>
    const int MaxLength = 20_000;

    readonly ClipboardSettings settings;
    readonly IClipboardWatcher clipboard;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly List<ClipboardItem> items;
    readonly object diskGate = new();
    Task disk = Task.CompletedTask;

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public ClipboardService(ClipboardSettings settings, IClipboardWatcher clipboard, IDispatcher dispatcher, TimeProvider time, GuideMarks? guide = null)
    {
        this.guide = guide;
        this.settings = settings;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.time = time;
        this.Images = new ClipboardImageStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Clipboard"));
        this.items = Load(settings.ClipboardHistory);
        clipboard.TextCopied += (_, text) => this.Record(text);
        clipboard.ImageCopied += (_, png) => this.RecordImage(png);
    }

    /// <summary>An entry was added, picked, pinned, deleted or cleared, or the filter changed.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Something was copied here, in any app, or an entry was picked back onto the clipboard: what's on it now, text
    /// (whole, not cut short as the history keeps it) or PNG bytes. Not raised for what <see cref="Receive"/> puts there,
    /// though a head whose watcher reports the app's own copies may raise it for that text a moment later. On the main thread.
    /// </summary>
    public event EventHandler<ClipboardCopy>? Copied;

    /// <summary>
    /// Something from another computer was put on the clipboard here (<see cref="Receive"/>, <see cref="ReceiveImage"/>):
    /// what's on it now, so a feature that keeps track of the clipboard (Keyboard and Mouse, taking it across with the
    /// pointer) knows it as well as what was copied. On the thread <see cref="Receive"/> was called on, the main one.
    /// </summary>
    public event EventHandler<ClipboardCopy>? Received;

    /// <summary>When <see cref="Changed"/> was last raised: a tab built just after is built because of it.</summary>
    public DateTimeOffset ChangedAt { get; private set; }

    /// <summary>Where the images are kept, and their thumbnails for the cards.</summary>
    public ClipboardImageStore Images { get; }

    /// <summary>Pinned entries, then the rest; each the most recently copied first.</summary>
    public IReadOnlyList<ClipboardItem> Items => this.items
        .OrderByDescending(i => i.Pinned)
        .ThenByDescending(i => i.Copied)
        .ToList();

    /// <summary>Which entries the tab shows, kept in the settings.</summary>
    public ClipboardFilter Filter => Enum.TryParse<ClipboardFilter>(this.settings.ClipboardFilter, out var filter) ? filter : ClipboardFilter.All;

    /// <summary>The entries <see cref="Filter"/> lets through, in the order of <see cref="Items"/>.</summary>
    public IReadOnlyList<ClipboardItem> Shown => ClipboardHistory.Filter(this.Items, this.Filter);

    public void SetFilter(ClipboardFilter filter)
    {
        if (filter == this.Filter)
            return;
        this.settings.ClipboardFilter = filter.ToString();
        this.RaiseChanged();
    }

    /// <summary>The entry that's on the clipboard now, as far as is known: the last one copied.</summary>
    public string? CurrentId => this.items.MaxBy(i => i.Copied)?.Id;

    public void Start()
    {
        this.clipboard.Start();

        // Sweeps up the files of entries that went while the app wasn't there to delete them, and reads
        // the thumbnails in, so the tab has them without touching the disk. An image whose file has
        // gone since is dropped from the history.
        var kept = this.items.Where(i => i.IsImage).Select(i => i.Image!).Distinct().ToList();
        this.OnDisk(() =>
        {
            this.Images.Prune(kept);
            var missing = kept.Where(h => !this.Images.Has(h) || this.Images.Thumbnail(h) == null).ToHashSet();
            if (missing.Count > 0)
                this.dispatcher.Dispatch(() => this.Forget(missing));
        });
    }

    /// <summary>
    /// Puts an entry back on the clipboard. The watcher sees a text copy and moves it to the top; an image
    /// is read back off the disk first.
    /// </summary>
    public void Pick(string id)
    {
        var item = this.items.Find(i => i.Id == id);
        if (item == null)
            return;
        this.guide?.Mark(ClipboardGuide.CopiedAgain);

        // Moved now rather than waiting for the watcher, which may not report the app's own copies.
        this.Touch(item);
        if (item.Image is not { } hash)
        {
            this.clipboard.SetText(item.Text);
            this.Copied?.Invoke(this, new ClipboardCopy(item.Text, null));
            return;
        }

        this.OnDisk(() =>
        {
            var png = this.Images.Image(hash);
            if (png != null)
                this.dispatcher.Dispatch(() =>
                {
                    this.clipboard.SetImage(png);
                    this.Copied?.Invoke(this, new ClipboardCopy(null, png));
                });
        });
    }

    public void TogglePin(string id)
    {
        var i = this.items.FindIndex(x => x.Id == id);
        if (i < 0)
            return;

        this.items[i] = this.items[i] with { Pinned = !this.items[i].Pinned };
        // Unpinned, it counts against the limits again.
        this.Trim();
        this.Save();
    }

    public void Delete(string id) => this.Remove(this.items.Where(i => i.Id == id).ToList());

    /// <summary>Forgets everything but the pinned entries.</summary>
    public void Clear() => this.Remove(this.items.Where(i => !i.Pinned).ToList());

    /// <summary>One line of an entry, for a list: whitespace runs (newlines and tabs too) collapsed to a space.</summary>
    public static string Preview(string text, int max = 120)
    {
        var span = text.AsSpan().Trim();
        var builder = new System.Text.StringBuilder(Math.Min(span.Length, max + 1));
        var space = false;
        foreach (var c in span)
        {
            if (Char.IsWhiteSpace(c))
            {
                space = true;
            }
            else
            {
                if (space && builder.Length > 0)
                    builder.Append(' ');
                space = false;
                builder.Append(c);
                if (builder.Length >= max)
                    return builder.Append('…').ToString();
            }
        }
        return builder.ToString();
    }

    /// <summary>How an entry is read out, or named in one line: its text, or what kind of image it is.</summary>
    public static string Describe(ClipboardItem item, int max = 60)
        => item.IsImage ? L.ImageSizeFormat(item.Width, item.Height) : Preview(item.Text, max);

    void Record(string text)
    {
        if (String.IsNullOrWhiteSpace(text))
            return;
        this.Copied?.Invoke(this, new ClipboardCopy(text, null));
        this.Add(text, null);
    }

    /// <summary>
    /// Something copied on another Notcho: put on the clipboard here, ready to paste, and into the history with the
    /// name of the Notcho it came from. Doesn't raise <see cref="Copied"/>, so it isn't sent back.
    /// </summary>
    public void Receive(string text, string from)
    {
        if (String.IsNullOrWhiteSpace(text))
            return;
        this.clipboard.SetText(text);
        this.Received?.Invoke(this, new ClipboardCopy(text, null));
        this.Add(text, from);
    }

    /// <summary>
    /// Puts text on the clipboard as if the person had copied it here (the Assistant copying something for them): into
    /// the history at the top, and <see cref="Copied"/> raised, so it's shared as their own copies are.
    /// </summary>
    public void Copy(string text)
    {
        if (String.IsNullOrWhiteSpace(text))
            return;
        this.clipboard.SetText(text);
        this.Record(text);
    }

    /// <summary>An image copied on another Notcho, as <see cref="Receive"/>.</summary>
    public void ReceiveImage(byte[] png, string from)
    {
        if (png.Length == 0 || png.Length > ClipboardHistory.MaxImageBytes)
            return;
        this.clipboard.SetImage(png);
        this.Received?.Invoke(this, new ClipboardCopy(null, png));
        this.AddImageOffMain(png, from);
    }

    void Add(string text, string? from)
    {
        if (text.Length > MaxLength)
            text = text[..MaxLength];

        var existing = this.items.Find(i => !i.IsImage && i.Text == text);
        if (existing != null)
        {
            // Already on top: a copy of what was just picked, or the same text copied twice.
            if (existing.Id != this.CurrentId)
                this.Touch(existing);
            return;
        }

        this.items.Add(new ClipboardItem(Guid.NewGuid().ToString("N"), text, this.time.GetUtcNow(), false, From: from));
        this.Trim();
        this.Save();
    }

    /// <summary>Hashes, thumbnails and writes a copied image off the main thread, then adds it to the history.</summary>
    void RecordImage(byte[] png)
    {
        if (png.Length == 0 || png.Length > ClipboardHistory.MaxImageBytes)
            return;
        this.Copied?.Invoke(this, new ClipboardCopy(null, png));
        this.AddImageOffMain(png, null);
    }

    void AddImageOffMain(byte[] png, string? from)
    {
        var copied = this.time.GetUtcNow();
        this.OnDisk(() =>
        {
            // Not an image after all, or too big to decode.
            if (ClipboardThumbnail.Create(png) is not { } thumbnail)
                return;

            var hash = ClipboardImageStore.Hash(png);
            this.Images.Save(hash, png, thumbnail.Png);
            this.dispatcher.Dispatch(() => this.AddImage(hash, thumbnail.Width, thumbnail.Height, png.Length, copied, from));
        });
    }

    void AddImage(string hash, int width, int height, long bytes, DateTimeOffset copied, string? from)
    {
        var existing = this.items.Find(i => i.Image == hash);
        if (existing != null)
        {
            // The same image copied again: back to the top.
            if (existing.Id != this.CurrentId)
                this.Touch(existing);
            return;
        }

        this.items.Add(new ClipboardItem(Guid.NewGuid().ToString("N"), "", copied, false, hash, width, height, bytes, from));
        this.Trim();
        this.Save();
    }

    void Touch(ClipboardItem item)
    {
        var i = this.items.IndexOf(item);
        this.items[i] = item with { Copied = this.time.GetUtcNow() };
        this.Save();
    }

    /// <summary>Drops what no longer fits, and the files of any image it took.</summary>
    void Trim()
    {
        var overflow = ClipboardHistory.Overflow(this.items);
        foreach (var old in overflow)
            this.items.Remove(old);
        this.DeleteFiles(overflow);
    }

    void Remove(List<ClipboardItem> removed)
    {
        if (removed.Count == 0)
            return;
        foreach (var item in removed)
            this.items.Remove(item);
        this.DeleteFiles(removed);
        this.Save();
    }

    /// <summary>Drops images whose files have gone.</summary>
    void Forget(IReadOnlySet<string> hashes)
        => this.Remove(this.items.Where(i => i.Image != null && hashes.Contains(i.Image)).ToList());

    void DeleteFiles(IEnumerable<ClipboardItem> removed)
    {
        var orphans = ClipboardHistory.Orphans(removed, this.items).ToList();
        if (orphans.Count > 0)
            this.OnDisk(() => orphans.ForEach(this.Images.Delete));
    }

    /// <summary>Queues disk work behind whatever is already queued, on the thread pool.</summary>
    void OnDisk(Action work)
    {
        lock (this.diskGate)
        {
            this.disk = this.disk.ContinueWith(_ =>
            {
                try
                {
                    work();
                }
                catch (Exception)
                {
                    // A full disk or a folder that can't be written: the image just isn't kept.
                }
            }, TaskScheduler.Default);
        }
    }

    void Save()
    {
        this.settings.ClipboardHistory = JsonSerializer.Serialize(this.items, ClipboardJson.Default.ListClipboardItem);
        this.RaiseChanged();
    }

    void RaiseChanged()
    {
        this.ChangedAt = this.time.GetUtcNow();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static List<ClipboardItem> Load(string? json)
    {
        if (String.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize(json, ClipboardJson.Default.ListClipboardItem) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>The clipboard's Get started steps, by id (stored once done: never renamed).</summary>
public static class ClipboardGuide
{
    /// <summary>Something copied before was copied again from the history.</summary>
    public const string CopiedAgain = "clipboard.again";
}
