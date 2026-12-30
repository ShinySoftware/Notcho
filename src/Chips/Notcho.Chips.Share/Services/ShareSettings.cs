using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Share's settings, under the names they always had.</summary>
public sealed class ShareSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ShareFolder), nameof(ShareCode), nameof(ShareFiles), nameof(ShareFilesOn), nameof(SharePhotosOn), nameof(SharePhotoAlbums)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>The folder the Share tab shares. Empty until one is chosen.</summary>
    public string ShareFolder
    {
        get => this.Text(nameof(this.ShareFolder)) ?? "";
        set => this.Set(nameof(this.ShareFolder), value, notify: false);
    }

    /// <summary>
    /// The set of files shared in place of the folder (from the tray, or picked on the tab), in the order added: paths on
    /// this computer, so not backed up. Kept until changed, so the set is still there after a restart; sharing itself
    /// never starts on its own.
    /// </summary>
    public IReadOnlyList<string> ShareFiles
    {
        get => this.List(nameof(this.ShareFiles)) ?? [];
        set => this.Set(nameof(this.ShareFiles), value.ToArray(), notify: false);
    }

    /// <summary>The set of files is what's shared, rather than the folder.</summary>
    public bool ShareFilesOn
    {
        get => this.Bool(nameof(this.ShareFilesOn), false);
        set => this.Set(nameof(this.ShareFilesOn), value, notify: false);
    }

    /// <summary>
    /// The photo library is what's shared, rather than the folder or the set of files. Only where the computer has a photo
    /// library Notcho can read (a Mac); kept on this computer alone, as the albums it names are its own.
    /// </summary>
    public bool SharePhotosOn
    {
        get => this.Bool(nameof(this.SharePhotosOn), false);
        set => this.Set(nameof(this.SharePhotosOn), value, notify: false);
    }

    /// <summary>
    /// The albums shared from the photo library, by the library's own ids; empty for every album. The ids mean nothing on
    /// another computer, so they're never synced or backed up.
    /// </summary>
    public IReadOnlyList<string> SharePhotoAlbums
    {
        get => this.List(nameof(this.SharePhotoAlbums)) ?? [];
        set => this.Set(nameof(this.SharePhotoAlbums), value.ToArray(), notify: false);
    }

    /// <summary>People the folder is shared with can upload, make folders and delete, not only download.</summary>
    public bool ShareAllowWrite
    {
        get => this.Bool(nameof(this.ShareAllowWrite), false);
        set => this.Set(nameof(this.ShareAllowWrite), value, notify: false);
    }

    /// <summary>The share asks for an access code before showing the folder.</summary>
    public bool ShareUseCode
    {
        get => this.Bool(nameof(this.ShareUseCode), true);
        set => this.Set(nameof(this.ShareUseCode), value, notify: false);
    }

    /// <summary>
    /// The language the invitation is written in: a code from <c>Languages.Supported</c>, or <c>all</c> for every one
    /// of them. Empty until picked, when it's Notcho's own language.
    /// </summary>
    public string ShareInviteLanguage
    {
        get => this.Text(nameof(this.ShareInviteLanguage)) ?? "";
        set => this.Set(nameof(this.ShareInviteLanguage), value, notify: false);
    }

    /// <summary>The access code, kept so a code already handed out goes on working. Not backed up.</summary>
    public string ShareCode
    {
        get => this.Text(nameof(this.ShareCode)) ?? "";
        set => this.Set(nameof(this.ShareCode), value, notify: false);
    }
}
