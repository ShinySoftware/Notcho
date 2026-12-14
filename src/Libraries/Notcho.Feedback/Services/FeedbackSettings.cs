namespace Notcho.Services;

/// <summary>
/// Settings ▸ Feedback: the name and email filled in for the next message.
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
}
