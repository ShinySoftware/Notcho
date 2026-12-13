using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Code's settings, under the names they always had.</summary>
public sealed class CodeSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(CodeFilter)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Backed up but never synced: the tab as it was last left here.</summary>
    static readonly HashSet<string> NotSynced = [nameof(CodeView), nameof(CodeInboxFilter)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The Code tab's accounts. Stored as "provider|host|name|scope" strings, in the order they were added.</summary>
    public IReadOnlyList<CodeAccount> CodeAccounts
    {
        get => (this.List(nameof(this.CodeAccounts)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 4 && Enum.TryParse<CodeProvider>(p[0], out _))
            .Select(p => new CodeAccount(Enum.Parse<CodeProvider>(p[0]), p[1], p[2], p[3]))
            .ToList();
        set => this.Set(nameof(this.CodeAccounts), value.DistinctBy(a => a.Key).Select(a => String.Join('|', a.Provider, a.Host, a.Name, a.Scope)).ToArray());
    }

    /// <summary>The Code tab's chip: an account's key, or "all".</summary>
    public string? CodeFilter
    {
        get => this.Text(nameof(this.CodeFilter));
        set => this.Set(nameof(this.CodeFilter), value ?? "", notify: false);
    }

    /// <summary>What the Code tab lists: a <c>CodeView</c> name.</summary>
    public string CodeView
    {
        get => this.Text(nameof(this.CodeView)) ?? nameof(Services.CodeView.Inbox);
        set => this.Set(nameof(this.CodeView), value, notify: false);
    }

    /// <summary>The Code tab's inbox filter: an <c>InboxFilter</c> name.</summary>
    public string CodeInboxFilter
    {
        get => this.Text(nameof(this.CodeInboxFilter)) ?? nameof(InboxFilter.All);
        set => this.Set(nameof(this.CodeInboxFilter), value, notify: false);
    }

    /// <summary>The Code tab's inbox groups its notifications under their repository, as GitHub's can.</summary>
    public bool CodeInboxGrouped
    {
        get => this.Bool(nameof(this.CodeInboxGrouped), true);
        set => this.Set(nameof(this.CodeInboxGrouped), value, notify: false);
    }
}
