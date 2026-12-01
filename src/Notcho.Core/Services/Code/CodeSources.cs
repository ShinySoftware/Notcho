using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Notcho.Services;

/// <summary>The four providers, and what Settings needs to know about each before there's an account.</summary>
public static class CodeSources
{
    static readonly HttpClient Http = CreateHttp();

    static readonly Dictionary<CodeProvider, CodeSource> All = new()
    {
        [CodeProvider.GitHub] = new GitHubSource(Http),
        [CodeProvider.GitLab] = new GitLabSource(Http),
        [CodeProvider.AzureDevOps] = new AzureDevOpsSource(Http),
        [CodeProvider.Gitea] = new GiteaSource(Http)
    };

    public static CodeSource For(CodeProvider provider) => All[provider];

    public static string DefaultHost(CodeProvider provider) => provider switch
    {
        CodeProvider.GitHub => "github.com",
        CodeProvider.GitLab => "gitlab.com",
        CodeProvider.AzureDevOps => "dev.azure.com",
        _ => "codeberg.org"
    };

    public static string Name(CodeProvider provider) => provider switch
    {
        CodeProvider.AzureDevOps => "Azure DevOps",
        CodeProvider.Gitea => "Gitea / Forgejo",
        _ => provider.ToString()
    };

    static HttpClient CreateHttp()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Notcho/1.0");
        return http;
    }
}

/// <summary>
/// One provider's API: its open issues and pull requests, its CI runs, finding an account from what was
/// typed, and the page where you make it a token.
/// </summary>
public abstract class CodeSource(HttpClient http)
{
    /// <summary>Reads nothing at all without a token (Azure DevOps).</summary>
    public virtual bool NeedsToken => false;

    /// <summary>The web page where you make a token for <paramref name="host"/>, ready to fill in where the provider allows.</summary>
    public abstract string TokenPage(string host);

    /// <summary>What the token is called there, and what it needs to be allowed, for the line under its box.</summary>
    public abstract string TokenHint { get; }

    public abstract Task<CodePage<CodeItem>> ItemsAsync(CodeAccount account, bool pulls, string? token);

    public abstract Task<CodePage<CodeBuild>> BuildsAsync(CodeAccount account, string? token);

    /// <summary>The account for what was typed, once the provider says it exists; or why not.</summary>
    public abstract Task<(CodeAccount? Account, string? Error)> ResolveAsync(string host, string typed, string? token);

    /// <summary>Has a notifications inbox (or to-do list) for the token's owner.</summary>
    public virtual bool HasInbox => false;

    /// <summary>
    /// Keeps read notifications in the inbox, so reading one and being done with it differ (GitHub). Elsewhere
    /// everything listed is waiting on you, and done is the only way out.
    /// </summary>
    public virtual bool KeepsRead => false;

    /// <summary>The token's owner's notifications, most recently updated first.</summary>
    public virtual Task<CodePage<CodeNotification>> InboxAsync(string host, string token)
        => Task.FromResult(CodePage<CodeNotification>.Failed("There's no notifications inbox here."));

    /// <summary>Marks a notification read, leaving it in the inbox. Null when done; otherwise why not.</summary>
    public virtual Task<string?> MarkReadAsync(string host, string id, string token) => this.MarkDoneAsync(host, id, token);

    /// <summary>Takes a notification out of the inbox. Null when done; otherwise why not.</summary>
    public virtual Task<string?> MarkDoneAsync(string host, string id, string token) => Task.FromResult<string?>("There's no notifications inbox here.");

    /// <summary>Why a change to a notification was turned down, worded for the change rather than a read.</summary>
    protected static string? ChangeError(string? error, HttpResponseMessage? response)
        => error == null ? null : response?.StatusCode == HttpStatusCode.Forbidden
            ? "The token isn't allowed to change notifications. It may need more scopes: see Settings > Code."
            : error;

    /// <summary>How many of an account's repositories have their runs fetched, most recently active first.</summary>
    protected const int BuildRepos = 6;
    protected const int RunsPerRepo = 6;
    protected const int MaxBuilds = 40;
    protected const int MaxItems = 50;

    protected abstract void Authorize(HttpRequestMessage request, string token);

    /// <summary>A GET (or a POST with a JSON body), as JSON; or why it couldn't be had.</summary>
    protected Task<(JsonNode? Root, string? Error, HttpResponseMessage? Response)> SendAsync(string url, string? token, string? json = null)
        => this.SendAsync(json == null ? HttpMethod.Get : HttpMethod.Post, url, token, json);

    /// <summary>A request of any kind, its answer as JSON (null when it has no body); or why it couldn't be had.</summary>
    protected async Task<(JsonNode? Root, string? Error, HttpResponseMessage? Response)> SendAsync(HttpMethod method, string url, string? token, string? json = null)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Accept.ParseAdd("application/json");
            if (json != null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (token != null)
                this.Authorize(request, token);

            var response = await http.SendAsync(request).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
                return (null, this.Explain(response.StatusCode, token != null), response);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(true);
            return (text.Trim().Length == 0 ? null : JsonNode.Parse(text), null, response);
        }
        catch
        {
            return (null, $"Couldn't reach {new Uri(url).Host}.", null);
        }
    }

    protected virtual string Explain(HttpStatusCode status, bool hasToken) => status switch
    {
        HttpStatusCode.Unauthorized => hasToken ? "The token was turned down. Check it in Settings > Code." : "This needs a token. Add one in Settings > Code.",
        HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => hasToken ? "The rate limit is used up for now." : "The rate limit is used up for now. A token in Settings > Code raises it.",
        HttpStatusCode.NotFound => "Not found. It may have been renamed, or it's private and needs a token.",
        HttpStatusCode.Found => "This needs a token. Add one in Settings > Code.",
        _ => $"The server answered {(int)status}."
    };

    /// <summary>A header's count ("X-Total-Count", "X-Total"), when the server sends one.</summary>
    protected static int? TotalHeader(HttpResponseMessage? response, string name)
        => response != null && response.Headers.TryGetValues(name, out var values) && Int32.TryParse(values.FirstOrDefault(), out var total) ? total : null;

    /// <summary>Several pages of runs fetched at once, merged newest first; the first failure only if all failed.</summary>
    protected static CodePage<CodeBuild> Merge(IReadOnlyList<CodePage<CodeBuild>> pages)
    {
        var builds = pages.SelectMany(p => p.Items).OrderByDescending(b => b.Started ?? DateTimeOffset.MinValue).Take(MaxBuilds).ToList();
        var error = builds.Count == 0 ? pages.Select(p => p.Error).FirstOrDefault(e => e != null) : null;
        return new CodePage<CodeBuild>(builds, builds.Count, error);
    }

    protected static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    protected static int Int(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var i) ? i : 0;

    protected static bool Bool(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var b) && b;

    protected static DateTimeOffset? Date(JsonNode? node)
        => Str(node) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) && parsed.Year > 1970 ? parsed : null;

    protected static TimeSpan? Between(DateTimeOffset? start, DateTimeOffset? end)
        => start is { } s && end is { } e && e > s ? e - s : null;

    protected static IEnumerable<JsonNode> Array(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonNode>();

    /// <summary>What was typed, without the server's address in front, a leading @ or a trailing slash.</summary>
    protected static string Path(string host, string typed)
    {
        var path = typed.Trim();
        foreach (var prefix in new[] { "https://", "http://", "www.", host + "/" }.Where(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            path = path[prefix.Length..];
        return path.Split('?', '#')[0].Trim('/').TrimStart('@');
    }

    /// <summary>"https://gitlab.example.com/" or "gitlab.example.com" as "gitlab.example.com".</summary>
    public static string CleanHost(string typed)
    {
        var host = typed.Trim();
        foreach (var prefix in new[] { "https://", "http://" }.Where(p => host.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            host = host[prefix.Length..];
        return host.TrimEnd('/').ToLowerInvariant();
    }
}

// -------------------------------------------------------------------------------------------------
// GitHub
// -------------------------------------------------------------------------------------------------

/// <summary>
/// GitHub: issues and pull requests in every repository an account owns, from the search API; runs from
/// GitHub Actions in its most recently pushed repositories.
/// </summary>
sealed class GitHubSource(HttpClient http) : CodeSource(http)
{
    const string Api = "https://api.github.com/";

    public override string TokenPage(string host) => "https://github.com/settings/tokens/new?description=Notcho&scopes=repo,read:org,notifications";

    public override string TokenHint => "A classic personal access token with repo, read:org and notifications (the button fills those in). Optional for public repositories: it raises the rate limit and brings in private ones. The Inbox needs one.";

    protected override void Authorize(HttpRequestMessage request, string token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public override async Task<CodePage<CodeItem>> ItemsAsync(CodeAccount account, bool pulls, string? token)
    {
        var query = $"is:open archived:false {(pulls ? "is:pr" : "is:issue")} user:{account.Name}";
        var (root, error, _) = await this.SendAsync($"{Api}search/issues?q={Uri.EscapeDataString(query)}&sort=updated&order=desc&per_page={MaxItems}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeItem>.Failed(error);

        var items = Array(root?["items"]).Select(Parse).OfType<CodeItem>().ToList();
        return new CodePage<CodeItem>(items, Int(root?["total_count"]));
    }

    static CodeItem? Parse(JsonNode item)
    {
        var title = Str(item["title"]);
        var link = Str(item["html_url"]);
        var repoUrl = Str(item["repository_url"]);
        if (title == null || link == null || repoUrl == null)
            return null;

        return new CodeItem(
            title,
            link,
            String.Join('/', repoUrl.Split('/').TakeLast(2)),
            "#" + Int(item["number"]),
            item["pull_request"] != null,
            Bool(item["draft"]),
            Str(item["user"]?["login"]) ?? "",
            Str(item["user"]?["avatar_url"]) is { } avatar ? avatar + (avatar.Contains('?') ? "&" : "?") + "s=64" : null,
            Date(item["updated_at"]) ?? DateTimeOffset.MinValue,
            Int(item["comments"]),
            Array(item["labels"]).Select(l => new CodeLabel(Str(l["name"]) ?? "", Str(l["color"]) ?? "8b949e")).Where(l => l.Name.Length > 0).ToList()
        );
    }

    public override async Task<CodePage<CodeBuild>> BuildsAsync(CodeAccount account, string? token)
    {
        // /users/ answers for organisations too.
        var (root, error, _) = await this.SendAsync($"{Api}users/{Uri.EscapeDataString(account.Name)}/repos?sort=pushed&per_page={BuildRepos}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);

        var repos = Array(root).Select(r => Str(r["full_name"])).OfType<string>().ToList();
        var pages = await Task.WhenAll(repos.Select(r => this.RunsAsync(r, token))).ConfigureAwait(true);
        return Merge(pages);
    }

    async Task<CodePage<CodeBuild>> RunsAsync(string repo, string? token)
    {
        var (root, error, _) = await this.SendAsync($"{Api}repos/{repo}/actions/runs?per_page={RunsPerRepo}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);
        var runs = Array(root?["workflow_runs"]).Select(r => ParseRun(r, repo)).ToList();
        return new CodePage<CodeBuild>(runs, runs.Count);
    }

    /// <summary>A GitHub Actions run - and a Gitea or Forgejo one, which copy its shape.</summary>
    internal static CodeBuild ParseRun(JsonNode run, string repo)
    {
        var started = Date(run["run_started_at"]) ?? Date(run["created_at"]);
        var state = (Str(run["status"]), Str(run["conclusion"])) switch
        {
            ("completed", "success") or (_, "success") => BuildState.Succeeded,
            ("completed", "failure" or "timed_out" or "startup_failure") or (_, "failure") => BuildState.Failed,
            ("completed", "cancelled" or "skipped") => BuildState.Cancelled,
            ("in_progress" or "running", _) => BuildState.Running,
            ("queued" or "waiting" or "pending" or "requested" or "blocked", _) => BuildState.Queued,
            // Gitea puts the outcome in status.
            ("success", _) => BuildState.Succeeded,
            ("failure", _) => BuildState.Failed,
            ("cancelled" or "skipped", _) => BuildState.Cancelled,
            _ => BuildState.Other
        };
        var finished = state is BuildState.Succeeded or BuildState.Failed or BuildState.Cancelled;

        return new CodeBuild(
            Str(run["name"]) ?? "Workflow",
            repo,
            Str(run["head_branch"]),
            state,
            started,
            finished ? Between(started, Date(run["updated_at"])) : null,
            Str(run["html_url"]) ?? Str(run["url"]) ?? "",
            Str(run["actor"]?["login"]) ?? Str(run["triggering_actor"]?["login"]),
            Str(run["display_title"]) ?? (Int(run["run_number"]) is > 0 and var n ? $"Run #{n}" : null)
        );
    }

    public override async Task<(CodeAccount? Account, string? Error)> ResolveAsync(string host, string typed, string? token)
    {
        var login = Path("github.com", typed).Split('/')[0];
        if (login.Length == 0)
            return (null, "Type a user or organisation first.");
        var (root, error, response) = await this.SendAsync($"{Api}users/{Uri.EscapeDataString(login)}", token).ConfigureAwait(true);
        if (error != null)
            return (null, response?.StatusCode == HttpStatusCode.NotFound ? $"GitHub has no user or organisation called {login}." : error);
        var scope = Str(root?["type"]) == "Organization" ? "org" : "user";
        return (new CodeAccount(CodeProvider.GitHub, "github.com", Str(root?["login"]) ?? login, scope), null);
    }

    public override bool HasInbox => true;

    public override bool KeepsRead => true;

    public override async Task<CodePage<CodeNotification>> InboxAsync(string host, string token)
    {
        // all=true brings in the read ones too, as the web inbox shows them; done ones are gone.
        var (root, error, _) = await this.SendAsync($"{Api}notifications?all=true&per_page={MaxItems}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeNotification>.Failed(error);

        var items = Array(root).Select(ParseNotification).OfType<CodeNotification>().ToList();
        return new CodePage<CodeNotification>(items, items.Count);
    }

    static CodeNotification? ParseNotification(JsonNode thread)
    {
        var id = Str(thread["id"]);
        var title = Str(thread["subject"]?["title"]);
        var repo = Str(thread["repository"]?["full_name"]);
        if (id == null || title == null || repo == null)
            return null;

        var type = Str(thread["subject"]?["type"]);
        var api = Str(thread["subject"]?["url"]);
        var subject = type switch
        {
            "Issue" => NotificationSubject.Issue,
            "PullRequest" => NotificationSubject.PullRequest,
            "Release" => NotificationSubject.Release,
            "Discussion" => NotificationSubject.Discussion,
            "Commit" => NotificationSubject.Commit,
            "CheckSuite" or "WorkflowRun" => NotificationSubject.Build,
            "RepositoryVulnerabilityAlert" or "RepositoryDependabotAlertsThread" or "SecurityAdvisory" => NotificationSubject.Alert,
            _ => NotificationSubject.Other
        };
        var number = subject is NotificationSubject.Issue or NotificationSubject.PullRequest && api != null && Int32.TryParse(api.Split('/')[^1], out var n) ? $"#{n}" : null;

        return new CodeNotification(
            CodeProvider.GitHub,
            "github.com",
            id,
            title,
            WebLink(subject, api, repo),
            repo,
            number,
            subject,
            Reason(Str(thread["reason"])),
            Bool(thread["unread"]),
            Date(thread["updated_at"]) ?? DateTimeOffset.MinValue
        );
    }

    /// <summary>
    /// The page a notification is about. Its subject comes as an API address, which for issues, pull requests
    /// and commits maps straight onto the web; the rest go to the repository's page for that kind of thing.
    /// </summary>
    internal static string WebLink(NotificationSubject subject, string? api, string repo)
    {
        var web = $"https://github.com/{repo}";
        var path = api != null && api.StartsWith($"{Api}repos/{repo}/", StringComparison.OrdinalIgnoreCase) ? api[$"{Api}repos/{repo}/".Length..] : null;
        return subject switch
        {
            NotificationSubject.Issue when path != null => $"{web}/{path}",
            NotificationSubject.PullRequest when path != null => $"{web}/{path.Replace("pulls/", "pull/")}",
            NotificationSubject.Commit when path != null => $"{web}/{path.Replace("commits/", "commit/")}",
            NotificationSubject.Release => $"{web}/releases",
            NotificationSubject.Discussion => $"{web}/discussions",
            NotificationSubject.Build => $"{web}/actions",
            NotificationSubject.Alert => $"{web}/security",
            _ => web
        };
    }

    static NotificationReason Reason(string? reason) => reason switch
    {
        "review_requested" or "approval_requested" => NotificationReason.ReviewRequested,
        "mention" => NotificationReason.Mentioned,
        "team_mention" => NotificationReason.TeamMentioned,
        "assign" => NotificationReason.Assigned,
        "author" => NotificationReason.Author,
        "comment" => NotificationReason.Comment,
        "state_change" => NotificationReason.StateChange,
        "ci_activity" => NotificationReason.CiActivity,
        "subscribed" => NotificationReason.Subscribed,
        "manual" => NotificationReason.Manual,
        "invitation" or "member_feature_requested" => NotificationReason.Invitation,
        "security_alert" or "security_advisory_credit" => NotificationReason.SecurityAlert,
        _ => NotificationReason.Other
    };

    public override async Task<string?> MarkReadAsync(string host, string id, string token)
    {
        var (_, error, response) = await this.SendAsync(HttpMethod.Patch, $"{Api}notifications/threads/{Uri.EscapeDataString(id)}", token).ConfigureAwait(true);
        return ChangeError(error, response);
    }

    public override async Task<string?> MarkDoneAsync(string host, string id, string token)
    {
        var (_, error, response) = await this.SendAsync(HttpMethod.Delete, $"{Api}notifications/threads/{Uri.EscapeDataString(id)}", token).ConfigureAwait(true);
        return ChangeError(error, response);
    }
}

// -------------------------------------------------------------------------------------------------
// GitLab
// -------------------------------------------------------------------------------------------------

/// <summary>
/// GitLab, on gitlab.com or your own server: a group's or a project's open issues and merge requests, and
/// its pipelines (a group's from its most recently active projects).
/// </summary>
sealed class GitLabSource(HttpClient http) : CodeSource(http)
{
    public override string TokenPage(string host) => $"https://{host}/-/user_settings/personal_access_tokens?name=Notcho&scopes=read_api";

    public override string TokenHint => "A personal access token with read_api (the button fills that in). Optional for public groups and projects. The Inbox lists your to-dos with one; marking them done needs api instead.";

    protected override void Authorize(HttpRequestMessage request, string token) => request.Headers.Add("PRIVATE-TOKEN", token);

    static string Api(string host) => $"https://{host}/api/v4/";

    string Owner(CodeAccount account) => $"{Api(account.Host)}{(account.Scope == "project" ? "projects" : "groups")}/{Uri.EscapeDataString(account.Name)}";

    public override async Task<CodePage<CodeItem>> ItemsAsync(CodeAccount account, bool pulls, string? token)
    {
        var url = $"{this.Owner(account)}/{(pulls ? "merge_requests" : "issues")}?state=opened&order_by=updated_at&sort=desc&per_page={MaxItems}";
        var (root, error, response) = await this.SendAsync(url, token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeItem>.Failed(error);

        var items = Array(root).Select(i => Parse(i, pulls)).OfType<CodeItem>().ToList();
        return new CodePage<CodeItem>(items, TotalHeader(response, "X-Total") ?? items.Count);
    }

    static CodeItem? Parse(JsonNode item, bool pulls)
    {
        var title = Str(item["title"]);
        var link = Str(item["web_url"]);
        if (title == null || link == null)
            return null;

        // "group/project#12" or "group/project!12".
        var reference = Str(item["references"]?["full"]) ?? "";
        var mark = reference.LastIndexOfAny(['#', '!']);
        return new CodeItem(
            title,
            link,
            mark > 0 ? reference[..mark] : "",
            (pulls ? "!" : "#") + Int(item["iid"]),
            pulls,
            Bool(item["draft"]) || Bool(item["work_in_progress"]),
            Str(item["author"]?["username"]) ?? "",
            Str(item["author"]?["avatar_url"]),
            Date(item["updated_at"]) ?? DateTimeOffset.MinValue,
            Int(item["user_notes_count"]),
            Array(item["labels"]).Select(l => Str(l)).OfType<string>().Select(l => new CodeLabel(l, "6E49CB")).ToList()
        );
    }

    public override async Task<CodePage<CodeBuild>> BuildsAsync(CodeAccount account, string? token)
    {
        if (account.Scope == "project")
            return Merge([await this.PipelinesAsync(account.Host, account.Name, MaxBuilds, token).ConfigureAwait(true)]);

        var url = $"{this.Owner(account)}/projects?order_by=last_activity_at&sort=desc&include_subgroups=true&archived=false&per_page={BuildRepos}";
        var (root, error, _) = await this.SendAsync(url, token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);

        var projects = Array(root).Select(p => Str(p["path_with_namespace"])).OfType<string>().ToList();
        var pages = await Task.WhenAll(projects.Select(p => this.PipelinesAsync(account.Host, p, RunsPerRepo, token))).ConfigureAwait(true);
        return Merge(pages);
    }

    async Task<CodePage<CodeBuild>> PipelinesAsync(string host, string project, int count, string? token)
    {
        var (root, error, _) = await this.SendAsync($"{Api(host)}projects/{Uri.EscapeDataString(project)}/pipelines?per_page={count}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);

        var builds = Array(root).Select(p =>
        {
            var state = Str(p["status"]) switch
            {
                "success" => BuildState.Succeeded,
                "failed" => BuildState.Failed,
                "canceled" or "skipped" => BuildState.Cancelled,
                "running" => BuildState.Running,
                "created" or "pending" or "waiting_for_resource" or "preparing" or "scheduled" or "manual" => BuildState.Queued,
                _ => BuildState.Other
            };
            var started = Date(p["created_at"]);
            var finished = state is BuildState.Succeeded or BuildState.Failed or BuildState.Cancelled;
            var branch = Str(p["ref"]);
            return new CodeBuild(
                Str(p["name"]) ?? "Pipeline",
                project,
                branch?.StartsWith("refs/", StringComparison.Ordinal) == true ? null : branch,
                state,
                started,
                finished ? Between(started, Date(p["updated_at"])) : null,
                Str(p["web_url"]) ?? "",
                null,
                $"#{Int(p["iid"])} · {Str(p["source"])?.Replace('_', ' ')}"
            );
        }).ToList();
        return new CodePage<CodeBuild>(builds, builds.Count);
    }

    public override async Task<(CodeAccount? Account, string? Error)> ResolveAsync(string host, string typed, string? token)
    {
        var path = Path(host, typed);
        // A project's address can carry "/-/issues" and the like.
        var dash = path.IndexOf("/-", StringComparison.Ordinal);
        if (dash > 0)
            path = path[..dash];
        if (path.Length == 0)
            return (null, "Type a group or a project, e.g. gitlab-org/cli.");

        // A project first, since a nested group and a project can share the shape "a/b".
        var (project, _, _) = await this.SendAsync($"{Api(host)}projects/{Uri.EscapeDataString(path)}", token).ConfigureAwait(true);
        if (Str(project?["path_with_namespace"]) is { } projectPath)
            return (new CodeAccount(CodeProvider.GitLab, host, projectPath, "project"), null);

        var (group, error, _) = await this.SendAsync($"{Api(host)}groups/{Uri.EscapeDataString(path)}?with_projects=false", token).ConfigureAwait(true);
        if (Str(group?["full_path"]) is { } groupPath)
            return (new CodeAccount(CodeProvider.GitLab, host, groupPath, "group"), null);

        return (null, error == null || error.StartsWith("Not found", StringComparison.Ordinal)
            ? $"{host} has no group or project at {path}. A personal namespace isn't a group: add its projects one by one."
            : error);
    }

    public override bool HasInbox => true;

    public override async Task<CodePage<CodeNotification>> InboxAsync(string host, string token)
    {
        var (root, error, response) = await this.SendAsync($"{Api(host)}todos?state=pending&per_page={MaxItems}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeNotification>.Failed(error);

        var items = Array(root).Select(t => ParseTodo(host, t)).OfType<CodeNotification>().ToList();
        return new CodePage<CodeNotification>(items, TotalHeader(response, "X-Total") ?? items.Count);
    }

    static CodeNotification? ParseTodo(string host, JsonNode todo)
    {
        var id = todo["id"]?.ToString();
        var link = Str(todo["target_url"]);
        if (id == null || link == null)
            return null;

        var type = Str(todo["target_type"]);
        var subject = type switch
        {
            "Issue" or "WorkItem" => NotificationSubject.Issue,
            "MergeRequest" => NotificationSubject.PullRequest,
            "Commit" => NotificationSubject.Commit,
            "AlertManagement::Alert" or "Vulnerability" => NotificationSubject.Alert,
            _ => NotificationSubject.Other
        };
        var iid = Int(todo["target"]?["iid"]);
        var number = iid > 0 && subject is NotificationSubject.Issue or NotificationSubject.PullRequest ? (subject == NotificationSubject.PullRequest ? "!" : "#") + iid : null;
        var action = Str(todo["action_name"]);
        var reason = action switch
        {
            "review_requested" or "approval_required" => NotificationReason.ReviewRequested,
            "mentioned" or "directly_addressed" => NotificationReason.Mentioned,
            "assigned" => NotificationReason.Assigned,
            "build_failed" => NotificationReason.CiActivity,
            "unmergeable" or "merge_train_removed" => NotificationReason.StateChange,
            "review_submitted" => NotificationReason.Comment,
            "marked" => NotificationReason.Manual,
            "member_access_requested" => NotificationReason.Invitation,
            _ => NotificationReason.Other
        };
        if (action == "build_failed")
            subject = NotificationSubject.Build;

        return new CodeNotification(
            CodeProvider.GitLab,
            host,
            id,
            Str(todo["target"]?["title"]) ?? Str(todo["body"]) ?? "To-do",
            link,
            Str(todo["project"]?["path_with_namespace"]) ?? Str(todo["group"]?["full_path"]) ?? "",
            number,
            subject,
            reason,
            true,
            Date(todo["updated_at"]) ?? Date(todo["created_at"]) ?? DateTimeOffset.MinValue
        );
    }

    public override async Task<string?> MarkDoneAsync(string host, string id, string token)
    {
        var (_, error, response) = await this.SendAsync(HttpMethod.Post, $"{Api(host)}todos/{Uri.EscapeDataString(id)}/mark_as_done", token).ConfigureAwait(true);
        return ChangeError(error, response);
    }
}

// -------------------------------------------------------------------------------------------------
// Azure DevOps
// -------------------------------------------------------------------------------------------------

/// <summary>
/// Azure DevOps: a project's open work items (as issues), its active pull requests across its repositories,
/// and its Azure Pipelines builds. Nothing reads without a personal access token.
/// </summary>
sealed class AzureDevOpsSource(HttpClient http) : CodeSource(http)
{
    const string Version = "api-version=7.1";

    public override bool NeedsToken => true;

    public override string TokenPage(string host) => $"https://{host}/_usersSettings/tokens";

    public override string TokenHint => "A personal access token for the organisation, with Read on Work Items, Code and Build. Azure DevOps reads nothing without one.";

    protected override void Authorize(HttpRequestMessage request, string token)
        => request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + token)));

    static string Project(CodeAccount account) => $"https://{account.Host}/{Uri.EscapeDataString(account.Name)}";

    public override async Task<CodePage<CodeItem>> ItemsAsync(CodeAccount account, bool pulls, string? token)
    {
        if (token == null)
            return CodePage<CodeItem>.Failed($"Azure DevOps needs a token for {account.Host}. Add one in Settings > Code.");
        return pulls ? await this.PullRequestsAsync(account, token).ConfigureAwait(true) : await this.WorkItemsAsync(account, token).ConfigureAwait(true);
    }

    async Task<CodePage<CodeItem>> PullRequestsAsync(CodeAccount account, string token)
    {
        var (root, error, _) = await this.SendAsync($"{Project(account)}/_apis/git/pullrequests?searchCriteria.status=active&$top={MaxItems}&{Version}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeItem>.Failed(error);

        var items = Array(root?["value"]).Select(pr =>
        {
            var repo = Str(pr["repository"]?["name"]) ?? "";
            var id = Int(pr["pullRequestId"]);
            return new CodeItem(
                Str(pr["title"]) ?? "",
                $"{Project(account)}/_git/{Uri.EscapeDataString(repo)}/pullrequest/{id}",
                repo,
                "!" + id,
                true,
                Bool(pr["isDraft"]),
                Str(pr["createdBy"]?["displayName"]) ?? "",
                // Its avatars need the token too, which an image fetch doesn't carry.
                null,
                Date(pr["creationDate"]) ?? DateTimeOffset.MinValue,
                0,
                Array(pr["labels"]).Select(l => new CodeLabel(Str(l["name"]) ?? "", "0078D4")).Where(l => l.Name.Length > 0).ToList()
            );
        }).Where(i => i.Title.Length > 0).ToList();
        return new CodePage<CodeItem>(items, items.Count);
    }

    async Task<CodePage<CodeItem>> WorkItemsAsync(CodeAccount account, string token)
    {
        // Open is every state but the closed ones, whatever the process template calls them.
        const string Wiql = "Select [System.Id] From WorkItems Where [System.TeamProject] = @project And [System.State] Not In ('Closed', 'Done', 'Removed', 'Resolved', 'Completed') Order By [System.ChangedDate] Desc";
        var body = new JsonObject { ["query"] = Wiql }.ToJsonString();
        var (query, error, _) = await this.SendAsync($"{Project(account)}/_apis/wit/wiql?$top={MaxItems}&{Version}", token, body).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeItem>.Failed(error);

        var ids = Array(query?["workItems"]).Select(w => Int(w["id"])).Where(id => id > 0).Take(MaxItems).ToList();
        if (ids.Count == 0)
            return new CodePage<CodeItem>([], 0);

        const string Fields = "System.Title,System.State,System.WorkItemType,System.ChangedDate,System.CreatedBy,System.Tags,System.CommentCount,System.AreaPath";
        var org = account.Host;
        var (root, detailError, _) = await this.SendAsync($"https://{org}/_apis/wit/workitems?ids={String.Join(',', ids)}&fields={Fields}&{Version}", token).ConfigureAwait(true);
        if (detailError != null)
            return CodePage<CodeItem>.Failed(detailError);

        var items = Array(root?["value"]).Select(w =>
        {
            var f = w["fields"];
            var id = Int(w["id"]);
            var tags = (Str(f?["System.Tags"]) ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return new CodeItem(
                Str(f?["System.Title"]) ?? "",
                $"{Project(account)}/_workitems/edit/{id}",
                Str(f?["System.AreaPath"]) ?? account.Name,
                $"{Str(f?["System.WorkItemType"]) ?? "Item"} {id}",
                false,
                false,
                Str(f?["System.CreatedBy"]?["displayName"]) ?? "",
                null,
                Date(f?["System.ChangedDate"]) ?? DateTimeOffset.MinValue,
                Int(f?["System.CommentCount"]),
                tags.Select(t => new CodeLabel(t, "0078D4")).ToList(),
                Str(f?["System.State"])
            );
        }).OrderByDescending(i => i.Updated).ToList();
        return new CodePage<CodeItem>(items, ids.Count);
    }

    public override async Task<CodePage<CodeBuild>> BuildsAsync(CodeAccount account, string? token)
    {
        if (token == null)
            return CodePage<CodeBuild>.Failed($"Azure DevOps needs a token for {account.Host}. Add one in Settings > Code.");
        var (root, error, _) = await this.SendAsync($"{Project(account)}/_apis/build/builds?$top={MaxBuilds}&queryOrder=queueTimeDescending&{Version}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);

        var builds = Array(root?["value"]).Select(b =>
        {
            var state = (Str(b["status"]), Str(b["result"])) switch
            {
                (_, "succeeded") => BuildState.Succeeded,
                (_, "partiallySucceeded" or "failed") => BuildState.Failed,
                (_, "canceled") => BuildState.Cancelled,
                ("inProgress" or "cancelling", _) => BuildState.Running,
                ("notStarted" or "postponed", _) => BuildState.Queued,
                _ => BuildState.Other
            };
            var started = Date(b["startTime"]) ?? Date(b["queueTime"]);
            return new CodeBuild(
                Str(b["definition"]?["name"]) ?? "Pipeline",
                Str(b["repository"]?["name"]) ?? account.Name,
                Str(b["sourceBranch"])?.Replace("refs/heads/", ""),
                state,
                started,
                Between(Date(b["startTime"]), Date(b["finishTime"])),
                Str(b["_links"]?["web"]?["href"]) ?? $"{Project(account)}/_build",
                Str(b["requestedFor"]?["displayName"]),
                Str(b["buildNumber"])
            );
        }).ToList();
        return new CodePage<CodeBuild>(builds, builds.Count);
    }

    /// <summary>"organisation/project", or the project's address on dev.azure.com or visualstudio.com.</summary>
    public override async Task<(CodeAccount? Account, string? Error)> ResolveAsync(string host, string typed, string? token)
    {
        var (org, project) = Split(typed);
        if (org == null || project == null)
            return (null, "Type the organisation and project, e.g. contoso/website, or paste the project's address.");
        var orgHost = OrgHost(org);
        if (token == null)
            return (null, $"Add a token for {orgHost} below first: Azure DevOps reads nothing without one.");

        var (root, error, _) = await this.SendAsync($"https://{orgHost}/_apis/projects/{Uri.EscapeDataString(project)}?{Version}", token).ConfigureAwait(true);
        if (error != null)
            return (null, error);
        return (new CodeAccount(CodeProvider.AzureDevOps, orgHost, Str(root?["name"]) ?? project, "project"), null);
    }

    public static string OrgHost(string org) => $"dev.azure.com/{org}";

    /// <summary>The organisation and project in what was typed; nulls when it doesn't name both.</summary>
    public static (string? Org, string? Project) Split(string typed)
    {
        var path = typed.Trim();
        foreach (var prefix in new[] { "https://", "http://" }.Where(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            path = path[prefix.Length..];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 0 && parts[0].Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase))
            parts.RemoveAt(0);
        else if (parts.Count > 0 && parts[0].EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase))
            parts[0] = parts[0][..parts[0].IndexOf('.')];
        return parts.Count >= 2 ? (parts[0], Uri.UnescapeDataString(parts[1])) : (parts.FirstOrDefault(), null);
    }
}

// -------------------------------------------------------------------------------------------------
// Gitea / Forgejo
// -------------------------------------------------------------------------------------------------

/// <summary>
/// Gitea and Forgejo (Codeberg among them), which share an API: an owner's open issues and pull requests,
/// and Actions runs in its most recently updated repositories.
/// </summary>
sealed class GiteaSource(HttpClient http) : CodeSource(http)
{
    public override string TokenPage(string host) => $"https://{host}/user/settings/applications";

    public override string TokenHint => "An access token with read access to issues and repositories, and read and write to notifications for the Inbox. Optional for public repositories.";

    protected override void Authorize(HttpRequestMessage request, string token) => request.Headers.Authorization = new AuthenticationHeaderValue("token", token);

    static string Api(string host) => $"https://{host}/api/v1/";

    public override async Task<CodePage<CodeItem>> ItemsAsync(CodeAccount account, bool pulls, string? token)
    {
        var url = $"{Api(account.Host)}repos/issues/search?owner={Uri.EscapeDataString(account.Name)}&state=open&type={(pulls ? "pulls" : "issues")}&limit={MaxItems}";
        var (root, error, response) = await this.SendAsync(url, token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeItem>.Failed(error);

        var items = Array(root).Select(i => new CodeItem(
            Str(i["title"]) ?? "",
            Str(i["html_url"]) ?? "",
            Str(i["repository"]?["full_name"]) ?? "",
            "#" + Int(i["number"]),
            i["pull_request"] is JsonObject,
            Str(i["title"])?.StartsWith("WIP", StringComparison.OrdinalIgnoreCase) == true || Bool(i["pull_request"]?["draft"]),
            Str(i["user"]?["login"]) ?? "",
            Str(i["user"]?["avatar_url"]),
            Date(i["updated_at"]) ?? DateTimeOffset.MinValue,
            Int(i["comments"]),
            Array(i["labels"]).Select(l => new CodeLabel(Str(l["name"]) ?? "", Str(l["color"]) ?? "888888")).Where(l => l.Name.Length > 0).ToList()
        )).Where(i => i.Title.Length > 0 && i.Link.Length > 0).OrderByDescending(i => i.Updated).ToList();
        return new CodePage<CodeItem>(items, TotalHeader(response, "X-Total-Count") ?? items.Count);
    }

    public override async Task<CodePage<CodeBuild>> BuildsAsync(CodeAccount account, string? token)
    {
        var owner = Uri.EscapeDataString(account.Name);
        var (root, error, _) = await this.SendAsync($"{Api(account.Host)}{(account.Scope == "org" ? "orgs" : "users")}/{owner}/repos?limit=50", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);

        var repos = Array(root)
            .Where(r => !Bool(r["archived"]))
            .OrderByDescending(r => Date(r["updated_at"]) ?? DateTimeOffset.MinValue)
            .Select(r => Str(r["full_name"]))
            .OfType<string>()
            .Take(BuildRepos)
            .ToList();
        var pages = await Task.WhenAll(repos.Select(r => this.RunsAsync(account.Host, r, token))).ConfigureAwait(true);
        var merged = Merge(pages);
        return merged.Items.Count == 0 && merged.Error == null ? CodePage<CodeBuild>.Failed("No Actions runs in the most recently updated repositories.") : merged;
    }

    /// <summary>Forgejo and newer Gitea list runs; Gitea 1.22-1.24 only tasks, in the same shape.</summary>
    async Task<CodePage<CodeBuild>> RunsAsync(string host, string repo, string? token)
    {
        var (root, error, _) = await this.SendAsync($"{Api(host)}repos/{repo}/actions/runs?limit={RunsPerRepo}", token).ConfigureAwait(true);
        if (error != null)
            (root, error, _) = await this.SendAsync($"{Api(host)}repos/{repo}/actions/tasks?limit={RunsPerRepo}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeBuild>.Failed(error);

        var runs = Array(root?["workflow_runs"] ?? root?["entries"]).Select(r => GitHubSource.ParseRun(r, repo)).ToList();
        return new CodePage<CodeBuild>(runs, runs.Count);
    }

    public override async Task<(CodeAccount? Account, string? Error)> ResolveAsync(string host, string typed, string? token)
    {
        var name = Path(host, typed).Split('/')[0];
        if (name.Length == 0)
            return (null, "Type a user or organisation first.");

        var (org, _, _) = await this.SendAsync($"{Api(host)}orgs/{Uri.EscapeDataString(name)}", token).ConfigureAwait(true);
        if ((Str(org?["username"]) ?? Str(org?["name"])) is { } orgName)
            return (new CodeAccount(CodeProvider.Gitea, host, orgName, "org"), null);

        var (user, error, _) = await this.SendAsync($"{Api(host)}users/{Uri.EscapeDataString(name)}", token).ConfigureAwait(true);
        if (Str(user?["login"]) is { } login)
            return (new CodeAccount(CodeProvider.Gitea, host, login, "user"), null);

        return (null, error == null || error.StartsWith("Not found", StringComparison.Ordinal) ? $"{host} has no user or organisation called {name}." : error);
    }

    public override bool HasInbox => true;

    public override async Task<CodePage<CodeNotification>> InboxAsync(string host, string token)
    {
        // Unread and pinned, as Gitea's own inbox lists them; reading one is being done with it.
        var (root, error, response) = await this.SendAsync($"{Api(host)}notifications?status-types=unread&status-types=pinned&limit={MaxItems}", token).ConfigureAwait(true);
        if (error != null)
            return CodePage<CodeNotification>.Failed(error);

        var items = Array(root).Select(t =>
        {
            var id = t["id"]?.ToString();
            var title = Str(t["subject"]?["title"]);
            var repo = Str(t["repository"]?["full_name"]) ?? "";
            if (id == null || title == null)
                return null;

            var subject = Str(t["subject"]?["type"]) switch
            {
                "Issue" => NotificationSubject.Issue,
                "Pull" => NotificationSubject.PullRequest,
                "Commit" => NotificationSubject.Commit,
                _ => NotificationSubject.Other
            };
            var api = Str(t["subject"]?["url"]);
            var number = subject is NotificationSubject.Issue or NotificationSubject.PullRequest && api != null && Int32.TryParse(api.Split('/')[^1], out var n) ? $"#{n}" : null;
            return new CodeNotification(
                CodeProvider.Gitea,
                host,
                id,
                title,
                Str(t["subject"]?["latest_comment_html_url"]) ?? Str(t["subject"]?["html_url"]) ?? Str(t["repository"]?["html_url"]) ?? $"https://{host}/notifications",
                repo,
                number,
                subject,
                NotificationReason.Other,
                Bool(t["unread"]),
                Date(t["updated_at"]) ?? DateTimeOffset.MinValue
            );
        }).OfType<CodeNotification>().ToList();
        return new CodePage<CodeNotification>(items, TotalHeader(response, "X-Total-Count") ?? items.Count);
    }

    public override async Task<string?> MarkDoneAsync(string host, string id, string token)
    {
        var (_, error, response) = await this.SendAsync(HttpMethod.Patch, $"{Api(host)}notifications/threads/{Uri.EscapeDataString(id)}?to-status=read", token).ConfigureAwait(true);
        return ChangeError(error, response);
    }
}
