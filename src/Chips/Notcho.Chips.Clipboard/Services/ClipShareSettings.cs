using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The Clipboard chip's settings: clipboard sharing, and the snippets with text expansion. The snippets are backed up,
/// as they're the person's own writing; sharing's switch is this computer's. The computers it shares with are Notcho
/// pairing's.
/// </summary>
public sealed class ClipShareSettings : ChipSettings
{
    /// <summary>Never backed up: whether this computer shared, and who clipboard sharing paired it with before Notcho pairing, are this computer's.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ClipShareEnabled), nameof(ClipSharePaired)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>
    /// Clipboard sharing's own switch, from before the clipboard was only each paired computer's switch: read once at
    /// launch, where off (or never set) turns the clipboard off for every computer paired then, so nobody starts sharing
    /// by updating; then set on for good (see <see cref="ClipShareService"/>). Never renamed.
    /// </summary>
    public bool ClipShareEnabled
    {
        get => this.Bool(nameof(this.ClipShareEnabled), false);
        set => this.Set(nameof(this.ClipShareEnabled), value);
    }

    /// <summary>
    /// The Notchos clipboard sharing paired with before Notcho pairing, as "fingerprint|id|name|paired (unix seconds)":
    /// taken into Notcho pairing at launch, then cleared (see <see cref="ClipShareService"/>). Empty from then on.
    /// </summary>
    public IReadOnlyList<string> ClipSharePaired
    {
        get => this.List(nameof(this.ClipSharePaired)) ?? [];
        set => this.Set(nameof(this.ClipSharePaired), value.ToArray());
    }

    /// <summary>The snippets, in the person's order, as <see cref="Snippet.Format"/> writes them.</summary>
    public string[] ClipboardSnippets
    {
        get => this.List(nameof(this.ClipboardSnippets)) ?? [];
        set => this.Set(nameof(this.ClipboardSnippets), value);
    }

    /// <summary>Abbreviations typed in any app are swapped for their snippets. Off until it's turned on.</summary>
    public bool ClipboardExpansion
    {
        get => this.Bool(nameof(this.ClipboardExpansion), false);
        set => this.Set(nameof(this.ClipboardExpansion), value);
    }

    /// <summary>When an abbreviation goes: an <see cref="ExpansionTrigger"/> name.</summary>
    public string ClipboardExpansionTrigger
    {
        get => this.Text(nameof(this.ClipboardExpansionTrigger)) ?? nameof(ExpansionTrigger.Delimiter);
        set => this.Set(nameof(this.ClipboardExpansionTrigger), value);
    }

    /// <summary>The snippets, readable ones only, without two of one id.</summary>
    public IReadOnlyList<Snippet> Snippets
    {
        get => this.ClipboardSnippets.Select(Snippet.Parse).OfType<Snippet>().DistinctBy(s => s.Id).ToList();
        set => this.ClipboardSnippets = [.. value.Select(s => s.Format())];
    }
}
