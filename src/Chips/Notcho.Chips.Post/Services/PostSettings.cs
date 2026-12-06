using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Post's settings, under the names they always had.</summary>
public sealed class PostSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(PostDraft), nameof(PostPlatform)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>
    /// The Post tab's people. Stored as "alias|first|last|x|bluesky|linkedin|facebook|discord" strings, by alias;
    /// those saved before Discord have no last part.
    /// </summary>
    public IReadOnlyList<PostPerson> PostPeople
    {
        get => (this.List(nameof(this.PostPeople)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length is 7 or 8 && p[0].Length > 0)
            .Select(p => new PostPerson(p[0], p[1], p[2], p[3], p[4], p[5], p[6], p.Length > 7 ? p[7] : ""))
            .ToList();
        set => this.Set(nameof(this.PostPeople), value
            .Select(p => String.Join('|', new[] { p.Alias, p.FirstName, p.LastName, p.X, p.Bluesky, p.LinkedIn, p.Facebook, p.Discord }.Select(f => f.Replace("|", ""))))
            .ToArray());
    }

    /// <summary>The post the Post tab is writing, kept so it's still there after a restart.</summary>
    public string PostDraft
    {
        get => this.Text(nameof(this.PostDraft)) ?? "";
        set => this.Set(nameof(this.PostDraft), value, notify: false);
    }

    /// <summary>The network the Post tab shows the post for.</summary>
    public PostPlatform PostPlatform
    {
        get => Enum.TryParse<PostPlatform>(this.Text(nameof(this.PostPlatform)), out var platform) ? platform : PostPlatform.X;
        set => this.Set(nameof(this.PostPlatform), value.ToString(), notify: false);
    }
}
