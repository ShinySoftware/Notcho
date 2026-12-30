using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using Notcho.Share.Server;

namespace Notcho.Chips;

/// <summary>
/// Share: a folder, a set of files (the tray's, dropped on the notch, or picked), or the photo library where the head has
/// one, shared over the network (and a tunnel); who's on it on the closed notch and the plate. Other chips share files through it as <see cref="IFileShare"/>.
/// </summary>
public sealed class ShareChip : NotchoChip
{
    public override string Id => "share";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddShareChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ShareSettings>();
        chip.Tab<ShareTab>(t =>
        {
            t.Id = "Share";
            t.Symbol = "folder.badge.person.crop";
            t.Name = sp => sp.GetRequiredService<ShareChipLocalized>().Share;
            t.Keywords = sp => sp.GetRequiredService<ShareChipLocalized>().ShareKeywords;
            t.About = sp => sp.GetRequiredService<ShareChipLocalized>().ShareAbout;
            t.Group = TabGroup.Files;
            t.GroupOrder = 1;
            t.StripByDefault = 8;
            t.RebuildOn<ShareService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        // Files dragged over the notch can be shared as they are, with a link and a QR code.
        chip.DropTarget<ShareDropTarget>();
        chip.Notch<ShareNotch>();
        chip.Item<ShareItem>();
        // Told when a backup is restored, so a running share follows the restored options.
        chip.Lifecycle<ShareService>();
        // Reading the photo library, for sharing Photos: only where the head has one.
        chip.Permission<SharePhotosPermission>();
    }
}

/// <summary>
/// Reading the photo library, for sharing Photos. On Settings ▸ General's Permissions, not a page of Share's own: Share
/// has no Settings page, everything it has is on its tab, which asks for it as Photos is picked. Asked for only then, or
/// from this row: never at start.
/// </summary>
sealed class SharePhotosPermission(ShareService share, ShareChipLocalized l) : IChipPermission
{
    public int Order => 40;
    public string Name => l.PhotosPermission;
    public string Symbol => "photo.on.rectangle";
    public Color Tint => Ui.Yellow;
    public bool IsSupported => share.CanSharePhotos;
    public bool IsAuthorized => share.HasPhotoAccess;
    public bool IsDenied => share.PhotoAccess is PhotoAccess.Denied or PhotoAccess.Restricted;
    public string AskTitle => l.AllowPhotos;
    public Task RequestAsync() => share.RequestPhotoAccessAsync();
}

/// <summary>Sharing the files dropped on it, in place of what was shared, and the Share tab opened on their link and QR code.</summary>
sealed class ShareDropTarget(ShareService share, ShareChipLocalized l) : IFileDropTarget
{
    public string Id => "share";
    public int Order => 20;
    public string Symbol => "folder.badge.person.crop";
    public Color Tint => Ui.Blue;
    public string Title => l.ShareDrop;
    public string Detail => l.ShareDropDetail;
    public bool Offers(IReadOnlyList<string> paths) => paths.Count > 0;

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        _ = share.ShareAsync(paths);
        notch.Open(share.Tab);
    }
}

/// <summary>
/// Transfers' progress, speed and time left move every second on the tab. While the share sheet's menu shows (the
/// invitation being sent), the panel stays open under it, and may close once it's put away.
/// </summary>
sealed class ShareNotch(IEnumerable<IShareSheet> sheets) : NotchBehaviour
{
    readonly IShareSheet? sheet = sheets.FirstOrDefault();

    public override void Attach(INotch notch)
    {
        if (this.sheet == null)
            return;

        this.On(h => this.sheet.OpenChanged += h, h => this.sheet.OpenChanged -= h, () =>
        {
            if (!this.sheet.IsOpen && notch.IsOpen)
                notch.CloseSoon();
        });
    }

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Share");

    public override bool HoldsOpen(INotch notch) => this.sheet?.IsOpen == true && notch.IsShowing("Share");
}

/// <summary>Someone's on the shared folder: how many, and while files move, how fast and which way.</summary>
sealed class ShareItem : NotchItem
{
    readonly ShareService share;
    readonly ShareChipLocalized l;

    public ShareItem(ShareService share, ShareChipLocalized l, IDispatcher dispatcher)
    {
        this.share = share;
        this.l = l;
        share.Activity.Changed += (_, _) => dispatcher.Dispatch(this.RaiseChanged);
    }

    public override string Id => "Share";
    public override string Name => this.l.ItemShare;
    public override string Symbol => "folder.badge.person.crop";
    public override Color Color => Ui.Blue;
    public override string Tab => "Share";
    public override int? PeekSettingsOrder => 20;
    public override int PeekOrder => 120;
    public override int? PlateSettingsOrder => 20;
    public override string? PeekSettingsNote => this.l.PeekShareNote;
    public override string Key => this.share.Glance is { } glance ? $"{glance.People}|{Look(glance).Symbol}" : "";

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.share.Glance is not { } glance)
            return null;
        var (symbol, tint) = Look(glance);
        return kit.TickingBadge(symbol, tint, () => this.share.Glance is { } now ? Text(now) : "", Ui.Text, widest: "888.8 MB/s · 88");
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.share.Glance is not { } glance)
            return null;
        var (symbol, tint) = Look(glance);
        string People(ShareGlance g) => this.l.PeopleFormat(g.People);
        string Speed(ShareGlance g) => g.IsMoving ? $"{ByteText.Compact(g.BytesPerSecond)}/s" : this.Name;
        var main = kit.Main(People(glance), width: kit.Widest(this.l.PeopleFormat(88), kit.M.Title));
        var sub = kit.Sub(Speed(glance), width: kit.Widest("888.8M/s", kit.M.Sub, bold: false));
        kit.Tick(() =>
        {
            if (this.share.Glance is not { } now)
                return;
            main.Text = People(now);
            sub.Text = Speed(now);
        });
        return kit.Tile(this, kit.Row(kit.Symbol(symbol, tint), kit.Lines(main, sub)));
    }

    /// <summary>The badge's symbol: which way files are moving, or the share itself while nothing is.</summary>
    static (string Symbol, Color Tint) Look(ShareGlance glance)
        => (glance.DownloadBytesPerSecond > 0, glance.UploadBytesPerSecond > 0) switch
        {
            (true, false) => ("arrow.down.circle.fill", Ui.Teal),
            (false, true) => ("arrow.up.circle.fill", Ui.Orange),
            (true, true) => ("folder.badge.person.crop", Ui.Green),
            _ => ("folder.badge.person.crop", Ui.Blue)
        };

    /// <summary>"4.1 MB/s · 2" while files move (the count only when it's more than one), else just how many are on.</summary>
    static string Text(ShareGlance glance)
    {
        if (!glance.IsMoving)
            return glance.People.ToString();
        var speed = Speed(glance.BytesPerSecond);
        return glance.People > 1 ? $"{speed} · {glance.People}" : speed;
    }

    static string Speed(double bytesPerSecond)
    {
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        var value = bytesPerSecond;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return unit == 0 ? $"{value:0} {units[0]}" : value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }
}
