namespace Notcho.Services;

/// <summary>Where code lives.</summary>
public enum CodeProvider
{
    GitHub,
    GitLab,
    AzureDevOps,
    Gitea
}

/// <summary>What the Code tab lists.</summary>
public enum CodeView
{
    /// <summary>Your notifications, like github.com/notifications: GitHub notifications, GitLab to-dos, Gitea notifications.</summary>
    Inbox,
    Issues,
    PullRequests,
    Builds
}

public enum BuildState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Other
}

/// <summary>
/// An account the Code tab follows: a GitHub user or organisation, a GitLab group or project, an Azure
/// DevOps project, or a Gitea / Forgejo user or organisation.
/// </summary>
/// <param name="Host">
/// The server: "github.com", "gitlab.com" or your own, "codeberg.org" or your own - and for Azure DevOps,
/// "dev.azure.com/&lt;organisation&gt;", since its tokens belong to an organisation.
/// </param>
/// <param name="Name">The owner, group or project path; for Azure DevOps, the project.</param>
/// <param name="Scope">What <paramref name="Name"/> turned out to be: "user", "org", "group" or "project".</param>
public sealed record CodeAccount(CodeProvider Provider, string Host, string Name, string Scope)
{
    public string Key => $"{this.Provider}|{this.Host}|{this.Name}".ToLowerInvariant();

    /// <summary>How chips and Settings name it: just the name on the provider's own public server.</summary>
    public string Display => this.Provider switch
    {
        CodeProvider.AzureDevOps => $"{this.Host[(this.Host.IndexOf('/') + 1)..]}/{this.Name}",
        _ when String.Equals(this.Host, CodeSources.DefaultHost(this.Provider), StringComparison.OrdinalIgnoreCase) => this.Name,
        _ => $"{this.Name} ({this.Host})"
    };
}

public sealed record CodeLabel(string Name, string Color);

/// <summary>An open issue (or Azure DevOps work item) or pull / merge request.</summary>
/// <param name="Repo">The repository or project it's in.</param>
/// <param name="Number">As the provider writes it: "#12", "!12" for a GitLab merge request, "Bug 123".</param>
/// <param name="State">A work item's state ("Active"), where there's more to say than open.</param>
public sealed record CodeItem(
    string Title,
    string Link,
    string Repo,
    string Number,
    bool IsPullRequest,
    bool IsDraft,
    string Author,
    string? AuthorAvatar,
    DateTimeOffset Updated,
    int Comments,
    IReadOnlyList<CodeLabel> Labels,
    string? State = null
);

/// <summary>A CI run: a GitHub Actions or Gitea Actions run, a GitLab pipeline, an Azure Pipelines build.</summary>
/// <param name="Name">The workflow or pipeline.</param>
/// <param name="Title">What it ran for: the commit's title, or the run's number.</param>
public sealed record CodeBuild(
    string Name,
    string Repo,
    string? Branch,
    BuildState State,
    DateTimeOffset? Started,
    TimeSpan? Duration,
    string Link,
    string? Actor,
    string? Title
);

/// <summary>Why something landed in the inbox, as GitHub names it; GitLab's to-do actions map onto these.</summary>
public enum NotificationReason
{
    ReviewRequested,
    Mentioned,
    TeamMentioned,
    Assigned,
    Author,
    Comment,
    StateChange,
    CiActivity,
    Subscribed,
    Manual,
    Invitation,
    SecurityAlert,
    /// <summary>The server doesn't say (Gitea).</summary>
    Other
}

/// <summary>What a notification is about, for its symbol.</summary>
public enum NotificationSubject
{
    Issue,
    PullRequest,
    Release,
    Discussion,
    Commit,
    Build,
    Alert,
    Other
}

/// <summary>The Inbox's filter chips, like the left of github.com/notifications.</summary>
public enum InboxFilter
{
    All,
    Unread,
    ReviewRequested,
    Mentioned,
    Assigned,
    Participating
}

/// <summary>A notification thread: a GitHub notification, a GitLab to-do, a Gitea notification.</summary>
/// <param name="Id">The thread's id on its server, for marking it read or done.</param>
/// <param name="Repo">"owner/name", or a GitLab project's full path.</param>
/// <param name="Number">"#12" or "!12" where it's an issue or pull / merge request.</param>
public sealed record CodeNotification(
    CodeProvider Provider,
    string Host,
    string Id,
    string Title,
    string Link,
    string Repo,
    string? Number,
    NotificationSubject Subject,
    NotificationReason Reason,
    bool Unread,
    DateTimeOffset Updated
)
{
    /// <summary>Identifies it across servers.</summary>
    public string Key => $"{this.Provider}|{this.Host}|{this.Id}";

    /// <summary>You're directly involved, as GitHub's Participating means: not just watching the repository.</summary>
    public bool Participating => this.Reason is NotificationReason.ReviewRequested or NotificationReason.Mentioned or NotificationReason.TeamMentioned
        or NotificationReason.Assigned or NotificationReason.Author or NotificationReason.Comment or NotificationReason.StateChange;

    public bool Matches(InboxFilter filter) => filter switch
    {
        InboxFilter.Unread => this.Unread,
        InboxFilter.ReviewRequested => this.Reason == NotificationReason.ReviewRequested,
        InboxFilter.Mentioned => this.Reason is NotificationReason.Mentioned or NotificationReason.TeamMentioned,
        InboxFilter.Assigned => this.Reason == NotificationReason.Assigned,
        InboxFilter.Participating => this.Participating,
        _ => true
    };
}

/// <summary>A page of results, or why there isn't one.</summary>
public sealed record CodePage<T>(IReadOnlyList<T> Items, int Total, string? Error = null)
{
    public static CodePage<T> Failed(string why) => new([], 0, why);
}
