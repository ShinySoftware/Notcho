namespace Notcho.Services;

/// <summary>
/// Settings ▸ Feedback: the name and email filled in for the next message, and whether usage data is shared.
/// </summary>
public sealed class FeedbackSettings : ChipSettings
{
    /// <summary>The name given with the last message sent, filled in for the next.</summary>
    public string FeedbackName
    {
        get => this.Text(nameof(this.FeedbackName)) ?? "";
        set => this.Set(nameof(this.FeedbackName), value);
    }

    /// <summary>The email given with the last message sent, filled in for the next.</summary>
    public string FeedbackEmail
    {
        get => this.Text(nameof(this.FeedbackEmail)) ?? "";
        set => this.Set(nameof(this.FeedbackEmail), value);
    }

    /// <summary>
    /// Usage data goes to Shiny Software: which tabs, Settings pages, Deck keys, global keys and Get started steps are
    /// used, and how long the slower work takes (<see cref="Usage"/>). On unless turned off; never synced, so turning it on
    /// one computer never turns it on another.
    /// </summary>
    public bool FeedbackShareUsage
    {
        get => this.Bool(nameof(this.FeedbackShareUsage), true);
        set => this.Set(nameof(this.FeedbackShareUsage), value);
    }

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    static readonly HashSet<string> NotSynced = [nameof(FeedbackShareUsage)];
}
