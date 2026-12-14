namespace Notcho.Services;

/// <summary>
/// Settings ▸ Feedback: whether errors and crashes are reported, and the name and email filled in for the next message.
/// </summary>
public sealed class FeedbackSettings : ChipSettings
{
    /// <summary>Errors Notcho logs and crashes are sent to Glint as they happen (a crash on the next launch).</summary>
    public bool FeedbackSendReports
    {
        get => this.Bool(nameof(this.FeedbackSendReports), true);
        set => this.Set(nameof(this.FeedbackSendReports), value);
    }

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
