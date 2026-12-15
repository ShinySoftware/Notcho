using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The words the tab and Settings both show for the hosts file: what's wrong with an entry, and where the file stands
/// (not saved, saved, changed by another app), so the two never say it differently.
/// </summary>
[Singleton]
public sealed class HostsText
{
    readonly HostsTextLocalized l;

    public HostsText(Notcho.Services.HostsTextLocalized l) => this.l = l;

    /// <summary>A problem, as the row it's on says it.</summary>
    public string Problem(HostsProblem problem) => problem.Kind switch
    {
        HostsProblemKind.Address => this.l.BadAddressFormat(problem.Detail),
        HostsProblemKind.NoNames => this.l.NoNames,
        HostsProblemKind.NameTooLong => this.l.NameTooLongFormat(problem.Detail),
        HostsProblemKind.LabelLength => this.l.LabelLengthFormat(problem.Detail),
        HostsProblemKind.NameCharacters => this.l.NameCharactersFormat(problem.Detail),
        HostsProblemKind.NameHyphen => this.l.NameHyphenFormat(problem.Detail),
        HostsProblemKind.Comment => this.l.CommentLines,
        _ => this.l.DuplicateFormat(problem.Detail)
    };

    /// <summary>
    /// Where the file stands, and its colour: red for what stops a save, orange for what needs looking at, green once
    /// saved. Null when there's nothing to say (read, and nothing changed).
    /// </summary>
    public (string Text, Color Color)? Status(HostsService hosts)
    {
        if (hosts.ReadError is { } error)
            return (this.l.ReadErrorFormat(error), Ui.Red);
        if (hosts.ChangedOnDisk)
            return (this.l.ChangedOnDisk, Ui.Orange);
        if (hosts.Saving)
            return (this.l.Saving, Ui.Secondary);
        if (hosts.LastWrite is { } last)
            return this.Written(last, hosts.LastWasRestore);
        if (!hosts.IsDirty)
            return null;
        if (!hosts.CanWrite)
            return (this.l.ReadOnly, Ui.Orange);
        return HostsValidation.CanSave(hosts.Document, hosts.Problems) ? (this.l.Unsaved, Ui.Secondary) : (this.l.FixToSave, Ui.Red);
    }

    (string, Color) Written(HostsWriteResult result, bool restore) => result.Outcome switch
    {
        HostsWriteOutcome.Written => (restore ? this.l.Restored : this.l.Saved, Ui.Green),
        HostsWriteOutcome.Cancelled => (this.l.Cancelled, Ui.Orange),
        HostsWriteOutcome.ChangedOnDisk => (this.l.ChangedOnDisk, Ui.Orange),
        _ => (this.l.FailedFormat(result.Detail ?? ""), Ui.Red)
    };
}
