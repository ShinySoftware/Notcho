using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The Clipboard chip's settings: clipboard sharing, and the snippets with text expansion. The snippets are backed up,
/// as they're the person's own writing; sharing's pairings are this computer's.
/// </summary>
public sealed class ClipShareSettings : ChipSettings
{
    /// <summary>Never backed up: whether this computer shares, what it's called, and who it's paired with are this computer's.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ClipShareEnabled), nameof(ClipShareName), nameof(ClipSharePaired)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Copies go to paired Notchos and theirs come here. Off stops advertising and listening too.</summary>
    public bool ClipShareEnabled
    {
        get => this.Bool(nameof(this.ClipShareEnabled), false);
        set => this.Set(nameof(this.ClipShareEnabled), value);
    }

    /// <summary>The name other Notchos list this one by; empty for the computer's name.</summary>
    public string ClipShareName
    {
        get => this.Text(nameof(this.ClipShareName)) ?? "";
        set => this.Set(nameof(this.ClipShareName), value);
    }

    /// <summary>
    /// The Notchos paired with, as "fingerprint|id|name|paired (unix seconds)". Matched on the fingerprint of their
    /// certificate, never the name.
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
