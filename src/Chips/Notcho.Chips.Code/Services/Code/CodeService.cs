using Shiny;

namespace Notcho.Services;

/// <summary>
/// The Code tab: your notifications inbox, and open issues, pull requests and CI runs for the accounts you
/// follow on GitHub, GitLab, Azure DevOps and Gitea / Forgejo, merged across them newest first. A chip per
/// account, after All.
/// </summary>
/// <remarks>
/// Each account's answer for each view is cached: issues and pull requests for five minutes, runs for two
/// with a token (one while a run is going), and ten without, since GitHub allows only 60 calls an hour
/// without one and runs take a call per repository. Only the chosen chip's accounts are fetched.
/// </remarks>
[Singleton]
public sealed class CodeService
{
    public const string All = "all";
    const int MaxShown = 60;
    static readonly TimeSpan ItemsStale = TimeSpan.FromMinutes(5);
    static readonly TimeSpan BuildsStale = TimeSpan.FromMinutes(2);
    static readonly TimeSpan RunningStale = TimeSpan.FromMinutes(1);
    static readonly TimeSpan AnonymousBuildsStale = TimeSpan.FromMinutes(10);
    static readonly TimeSpan FailedRetry = TimeSpan.FromMinutes(1);
    /// <summary>GitHub asks for no more than a poll a minute (X-Poll-Interval).</summary>
    static readonly TimeSpan InboxStale = TimeSpan.FromMinutes(1);

    readonly CodeSettings settings;
    readonly Secrets secrets;
    readonly TimeProvider time;
    readonly CodeServiceLocalized l;
    readonly Dictionary<string, Fetched> results = new();
    readonly Dictionary<string, Task<bool>> loads = new();
    readonly Dictionary<string, Inbox> inboxes = new();
    /// <summary>What was marked read or done here, kept to until the server's list agrees.</summary>
    readonly Dictionary<string, bool> marked = new();
    string? inboxProblem;
    bool refreshing;
    bool refreshQueued;
    /// <summary>Goes up as a token changes: a fetch begun with the old one doesn't keep what it hears.</summary>
    int tokenGeneration;

    sealed record Fetched(IReadOnlyList<CodeItem> Items, IReadOnlyList<CodeBuild> Builds, int Total, DateTime FetchedUtc, string? Error);

    sealed record Inbox(IReadOnlyList<CodeNotification> Items, DateTime FetchedUtc, string? Error);

    public CodeService(CodeSettings settings, Secrets secrets, TimeProvider time, Notcho.Services.CodeServiceLocalized l)
    {
        this.settings = settings;
        this.l = l;
        this.secrets = secrets;
        this.time = time;

        settings.Changed += (_, key) =>
        {
            if (key != nameof(CodeSettings.CodeAccounts))
                return;
            this.Raise();
            _ = this.RefreshAsync();
        };
        secrets.Changed += (_, key) =>
        {
            if (!key.StartsWith("CodeToken|", StringComparison.Ordinal))
                return;
            // What any server said before, it said to another token, and what's on its way is for that token too.
            this.tokenGeneration++;
            this.results.Clear();
            this.inboxes.Clear();
            this.loads.Clear();
            this.Raise();
            _ = this.RefreshAsync();
        };
    }

    DateTime UtcNow => this.time.GetUtcNow().UtcDateTime;

    /// <summary>New results, or the accounts, the chip or the view changed.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<CodeAccount> Accounts => this.settings.CodeAccounts;

    /// <summary>All, then each account - or none before the first is added.</summary>
    public IReadOnlyList<FeedChip> Chips
    {
        get
        {
            var accounts = this.Accounts;
            if (accounts.Count == 0)
                return [];
            var chips = new List<FeedChip>();
            if (accounts.Count > 1)
                chips.Add(new FeedChip(All, this.l.All));
            chips.AddRange(accounts.Select(a => new FeedChip(a.Key, a.Display)));
            return chips;
        }
    }

    public string? Filter
    {
        get
        {
            var chips = this.Chips;
            var chosen = this.settings.CodeFilter;
            return chips.FirstOrDefault(c => c.Key == chosen)?.Key ?? chips.FirstOrDefault()?.Key;
        }
    }

    public void SetFilter(string key)
    {
        this.settings.CodeFilter = key;
        this.Raise();
        _ = this.RefreshAsync();
    }

    public CodeView View => Enum.TryParse<CodeView>(this.settings.CodeView, out var view) ? view : CodeView.Inbox;

    public void SetView(CodeView view)
    {
        this.settings.CodeView = view.ToString();
        this.Raise();
        _ = this.RefreshAsync();
    }

    /// <summary>More than one provider among the accounts: rows then say which each is from.</summary>
    public bool Mixed => this.Accounts.Select(a => a.Provider).Distinct().Count() > 1;

    IReadOnlyList<CodeAccount> Chosen => this.Filter is { } chip
        ? this.Accounts.Where(a => chip == All || a.Key == chip).ToList()
        : [];

    string? Token(CodeAccount account) => this.secrets.CodeToken(account.Provider, account.Host);

    static string CacheKey(CodeAccount account, CodeView view) => $"{account.Key}|{view}";

    /// <summary>The chosen chip's open issues or pull requests, most recently updated first.</summary>
    /// <param name="problems">Why an account couldn't be read, one line each.</param>
    /// <param name="total">How many there are in all, which can be more than are listed.</param>
    public IReadOnlyList<(CodeItem Item, CodeAccount Account)> Items(out bool loading, out IReadOnlyList<string> problems, out int total)
    {
        var fetched = this.Fetch(out loading, out problems);
        total = fetched.Sum(f => f.Result?.Total ?? 0);
        return fetched
            .SelectMany(f => (f.Result?.Items ?? []).Select(i => (i, f.Account)))
            .DistinctBy(x => x.i.Link)
            .OrderByDescending(x => x.i.Updated)
            .Take(MaxShown)
            .ToList();
    }

    /// <summary>The chosen chip's CI runs, newest first.</summary>
    public IReadOnlyList<(CodeBuild Build, CodeAccount Account)> Builds(out bool loading, out IReadOnlyList<string> problems)
        => this.Fetch(out loading, out problems)
            .SelectMany(f => (f.Result?.Builds ?? []).Select(b => (b, f.Account)))
            .OrderByDescending(x => x.b.Started ?? DateTimeOffset.MinValue)
            .Take(MaxShown)
            .ToList();

    List<(CodeAccount Account, Fetched? Result)> Fetch(out bool loading, out IReadOnlyList<string> problems)
    {
        var view = this.View;
        var fetched = this.Chosen.Select(a => (Account: a, Result: this.results.GetValueOrDefault(CacheKey(a, view)))).ToList();
        loading = fetched.Any(f => f.Result == null);
        problems = fetched.Where(f => f.Result?.Error != null).Select(f => $"{f.Account.Display}: {f.Result!.Error}").ToList();
        return fetched;
    }

    /// <summary>Fetches the chosen chip's stale accounts at once, raising <see cref="Changed"/> once when any changed.</summary>
    public async Task RefreshAsync()
    {
        if (this.refreshing)
        {
            this.refreshQueued = true;
            return;
        }

        this.refreshing = true;
        var changed = false;
        try
        {
            do
            {
                this.refreshQueued = false;
                var view = this.View;
                var loads = view == CodeView.Inbox
                    ? this.InboxServers.Select(s => this.RefreshInboxAsync(s.Provider, s.Host))
                    : this.Chosen.Select(a => this.RefreshAsync(a, view));
                var results = await Task.WhenAll(loads).ConfigureAwait(true);
                changed |= results.Any(r => r);
            }
            while (this.refreshQueued);
        }
        finally
        {
            this.refreshing = false;
        }

        if (changed)
            this.Raise();
    }

    TimeSpan StaleAfter(CodeAccount account, CodeView view, Fetched old)
    {
        if (old.Error != null)
            return FailedRetry;
        if (view != CodeView.Builds)
            return ItemsStale;
        if (this.Token(account) == null && account.Provider == CodeProvider.GitHub)
            return AnonymousBuildsStale;
        return old.Builds.Any(b => b.State is BuildState.Running or BuildState.Queued) ? RunningStale : BuildsStale;
    }

    Task<bool> RefreshAsync(CodeAccount account, CodeView view)
    {
        var key = CacheKey(account, view);
        var old = this.results.GetValueOrDefault(key);
        if (old != null && this.UtcNow - old.FetchedUtc < this.StaleAfter(account, view, old))
            return Task.FromResult(false);
        if (this.loads.TryGetValue(key, out var loading))
            return loading;

        var load = this.LoadAsync(account, view, key, old);
        // One that finished at once (no token to ask with) has already cleared its entry: kept, it would answer for ever.
        if (!load.IsCompleted)
            this.loads[key] = load;
        return load;
    }

    async Task<bool> LoadAsync(CodeAccount account, CodeView view, string key, Fetched? old)
    {
        var generation = this.tokenGeneration;
        try
        {
            var source = CodeSources.For(account.Provider);
            var token = this.Token(account);
            Fetched fresh;
            try
            {
                if (view == CodeView.Builds)
                {
                    var page = await source.BuildsAsync(account, token).ConfigureAwait(true);
                    fresh = new Fetched([], page.Items, page.Total, this.UtcNow, page.Error);
                }
                else
                {
                    var page = await source.ItemsAsync(account, view == CodeView.PullRequests, token).ConfigureAwait(true);
                    fresh = new Fetched(page.Items, [], page.Total, this.UtcNow, page.Error);
                }
            }
            catch (Exception ex)
            {
                // An answer in a shape the parsing didn't expect: said like any other failure, rather than loading for ever.
                fresh = new Fetched([], [], 0, this.UtcNow, ex.Message);
            }

            // Asked with a token that has since changed: what it heard is for the old one.
            if (generation != this.tokenGeneration)
                return false;

            // A failure keeps what was there to show, and says why.
            if (fresh.Error != null && old != null)
                fresh = fresh with { Items = old.Items, Builds = old.Builds, Total = old.Total };
            this.results[key] = fresh;
            return old == null
                || old.Error != fresh.Error
                || !old.Items.Select(i => (i.Link, i.Updated)).SequenceEqual(fresh.Items.Select(i => (i.Link, i.Updated)))
                || !old.Builds.Select(b => (b.Link, b.State)).SequenceEqual(fresh.Builds.Select(b => (b.Link, b.State)));
        }
        finally
        {
            // After a token change the entry under this key, if any, is a newer fetch's.
            if (generation == this.tokenGeneration)
                this.loads.Remove(key);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Inbox
    // ---------------------------------------------------------------------------------------------

    public InboxFilter InboxFilter => Enum.TryParse<InboxFilter>(this.settings.CodeInboxFilter, out var filter) ? filter : InboxFilter.All;

    public void SetInboxFilter(InboxFilter filter)
    {
        this.settings.CodeInboxFilter = filter.ToString();
        this.Raise();
    }

    public bool InboxGrouped => this.settings.CodeInboxGrouped;

    public void SetInboxGrouped(bool grouped)
    {
        this.settings.CodeInboxGrouped = grouped;
        this.Raise();
    }

    /// <summary>
    /// The servers the inbox reads for the chosen chip: each one with a token whose provider has an inbox.
    /// All takes in GitHub's even with no account there, since the token alone says whose inbox it is.
    /// </summary>
    public IReadOnlyList<(CodeProvider Provider, string Host)> InboxServers
    {
        get
        {
            var servers = this.Filter == All ? this.TokenServers() : this.Chosen.Select(a => (a.Provider, a.Host)).Distinct().ToList();
            return servers.Where(s => CodeSources.For(s.Provider).HasInbox && this.HasToken(s.Provider, s.Host)).ToList();
        }
    }

    /// <summary>Some account chosen is on a server with an inbox, but there's no token to read it with.</summary>
    public bool InboxNeedsToken => this.InboxServers.Count == 0;

    /// <summary>Reading a notification leaves it in the inbox on this server (GitHub), so it has a Mark read.</summary>
    public static bool KeepsRead(CodeProvider provider) => CodeSources.For(provider).KeepsRead;

    /// <summary>
    /// The chosen chip's notifications, most recently updated first, before the filter chip; an account's
    /// chip narrows them to its repositories.
    /// </summary>
    /// <param name="problems">Why a server couldn't be read, or a change made, one line each.</param>
    public IReadOnlyList<CodeNotification> Notifications(out bool loading, out IReadOnlyList<string> problems)
    {
        var fetched = this.InboxServers.Select(s => (Server: s, Inbox: this.inboxes.GetValueOrDefault(InboxKey(s.Provider, s.Host)))).ToList();
        loading = fetched.Any(f => f.Inbox == null);
        var lines = fetched.Where(f => f.Inbox?.Error != null).Select(f => $"{CodeSources.Name(f.Server.Provider)}: {f.Inbox!.Error}").ToList();
        if (this.inboxProblem != null)
            lines.Insert(0, this.inboxProblem);
        problems = lines;

        var accounts = this.Filter == All ? null : this.Chosen;
        return fetched
            .SelectMany(f => f.Inbox?.Items ?? [])
            .Select(this.AsMarked)
            .OfType<CodeNotification>()
            .Where(n => accounts == null || accounts.Any(a => Owns(a, n)))
            .DistinctBy(n => n.Key)
            .OrderByDescending(n => n.Updated)
            .ToList();
    }

    /// <summary>How many of <paramref name="items"/> each filter chip would leave.</summary>
    public static int Count(IReadOnlyList<CodeNotification> items, InboxFilter filter) => items.Count(n => n.Matches(filter));

    /// <summary>A notification as marked here since the server last listed it: read, or gone (null) once done.</summary>
    CodeNotification? AsMarked(CodeNotification n) => this.marked.TryGetValue(n.Key, out var done)
        ? done ? null : n with { Unread = false }
        : n;

    /// <summary>The notification is in one of the account's repositories.</summary>
    static bool Owns(CodeAccount account, CodeNotification n)
    {
        if (account.Provider != n.Provider || !String.Equals(account.Host, n.Host, StringComparison.OrdinalIgnoreCase))
            return false;
        return n.Repo.Equals(account.Name, StringComparison.OrdinalIgnoreCase)
            || n.Repo.StartsWith(account.Name + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Unread notifications across every inbox there's a token for, whatever chip is chosen, for the closed
    /// notch. Elsewhere than GitHub everything listed is waiting, so it counts.
    /// </summary>
    public int UnreadCount => this.TokenServers()
        .Where(s => CodeSources.For(s.Provider).HasInbox && this.HasToken(s.Provider, s.Host))
        .SelectMany(s => this.inboxes.GetValueOrDefault(InboxKey(s.Provider, s.Host))?.Items ?? [])
        .Select(this.AsMarked)
        .OfType<CodeNotification>()
        .Count(n => n.Unread);

    /// <summary>
    /// The CI runs across every account, for the closed notch: Running while any is queued or running, with
    /// how many; else how the newest finished. Null before any are fetched.
    /// </summary>
    public (BuildState? State, int Going) BuildSummary
    {
        get
        {
            var builds = this.Accounts
                .SelectMany(a => this.results.GetValueOrDefault(CacheKey(a, CodeView.Builds))?.Builds ?? [])
                .ToList();
            var going = builds.Count(b => b.State is BuildState.Running or BuildState.Queued);
            if (going > 0)
                return (BuildState.Running, going);
            var newest = builds.Where(b => b.State is BuildState.Succeeded or BuildState.Failed or BuildState.Cancelled).MaxBy(b => b.Started ?? DateTimeOffset.MinValue);
            return (newest?.State, 0);
        }
    }

    /// <summary>
    /// Fetches what the closed notch shows whatever chip or view is chosen: every inbox, and every account's
    /// runs. Each is fetched no more often than the tab would.
    /// </summary>
    public async Task RefreshForPeekAsync(bool inbox, bool builds)
    {
        var loads = new List<Task<bool>>();
        if (inbox)
            loads.AddRange(this.TokenServers()
                .Where(s => CodeSources.For(s.Provider).HasInbox && this.HasToken(s.Provider, s.Host))
                .Select(s => this.RefreshInboxAsync(s.Provider, s.Host)));
        if (builds)
            loads.AddRange(this.Accounts.Select(a => this.RefreshAsync(a, CodeView.Builds)));

        var results = await Task.WhenAll(loads).ConfigureAwait(true);
        if (results.Any(r => r))
            this.Raise();
    }

    static string InboxKey(CodeProvider provider, string host) => $"inbox|{provider}|{host.ToLowerInvariant()}";

    /// <summary>Opens it in the browser, marking it read where read ones stay (GitHub), as clicking one there does.</summary>
    public void Open(CodeNotification n, Action<string> open)
    {
        open(n.Link);
        if (n.Unread && KeepsRead(n.Provider))
            this.MarkRead([n]);
    }

    /// <summary>Marks them read: at once here, then on their servers.</summary>
    public void MarkRead(IReadOnlyList<CodeNotification> items) => this.Mark(items.Where(n => n.Unread && KeepsRead(n.Provider)).ToList(), done: false);

    /// <summary>Takes them out of the inbox: at once here, then on their servers.</summary>
    public void MarkDone(IReadOnlyList<CodeNotification> items) => this.Mark(items, done: true);

    async void Mark(IReadOnlyList<CodeNotification> items, bool done)
    {
        if (items.Count == 0)
            return;

        foreach (var n in items)
            this.marked[n.Key] = done || this.marked.GetValueOrDefault(n.Key);
        this.inboxProblem = null;
        this.Raise();

        var errors = await Task.WhenAll(items.Select(async n =>
        {
            var token = this.secrets.CodeToken(n.Provider, n.Host);
            if (token == null)
                return this.l.NoTokenToChange;
            var source = CodeSources.For(n.Provider);
            return await (done ? source.MarkDoneAsync(n.Host, n.Id, token) : source.MarkReadAsync(n.Host, n.Id, token)).ConfigureAwait(true);
        })).ConfigureAwait(true);

        var failed = items.Zip(errors).Where(x => x.Second != null).ToList();
        if (failed.Count == 0)
            return;

        // Put back what the server turned down, and say why.
        foreach (var (n, _) in failed)
            this.marked.Remove(n.Key);
        var why = failed[0].Second!;
        this.inboxProblem = (failed.Count == 1, done) switch
        {
            (true, true) => this.l.CouldntMarkOneDoneFormat(why),
            (true, false) => this.l.CouldntMarkOneReadFormat(why),
            (false, true) => this.l.CouldntMarkManyDoneFormat(failed.Count, why),
            (false, false) => this.l.CouldntMarkManyReadFormat(failed.Count, why)
        };
        this.Raise();
    }

    Task<bool> RefreshInboxAsync(CodeProvider provider, string host)
    {
        var key = InboxKey(provider, host);
        var old = this.inboxes.GetValueOrDefault(key);
        if (old != null && this.UtcNow - old.FetchedUtc < (old.Error != null ? FailedRetry : InboxStale))
            return Task.FromResult(false);
        if (this.loads.TryGetValue(key, out var loading))
            return loading;

        var load = this.LoadInboxAsync(provider, host, key, old);
        // One that finished at once (no token) has already cleared its entry: kept, it would answer for ever.
        if (!load.IsCompleted)
            this.loads[key] = load;
        return load;
    }

    async Task<bool> LoadInboxAsync(CodeProvider provider, string host, string key, Inbox? old)
    {
        var generation = this.tokenGeneration;
        try
        {
            var token = this.secrets.CodeToken(provider, host);
            if (token == null)
                return false;

            CodePage<CodeNotification> page;
            try
            {
                page = await CodeSources.For(provider).InboxAsync(host, token).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                // An answer in a shape the parsing didn't expect: said like any other failure, rather than loading for ever.
                page = CodePage<CodeNotification>.Failed(ex.Message);
            }

            // Asked with a token that has since changed: what it heard is for the old one.
            if (generation != this.tokenGeneration)
                return false;

            var fresh = page.Error != null && old != null
                ? old with { FetchedUtc = this.UtcNow, Error = page.Error }
                : new Inbox(page.Items, this.UtcNow, page.Error);
            this.inboxes[key] = fresh;

            if (page.Error == null)
            {
                // The server's list now agrees with what was marked here: read ones come back read, done ones not at all.
                var listed = page.Items.ToDictionary(n => n.Key);
                var settled = this.marked
                    .Where(m => m.Key.StartsWith($"{provider}|{host}|", StringComparison.Ordinal))
                    .Where(m => !listed.TryGetValue(m.Key, out var n) || (!m.Value && !n.Unread))
                    .Select(m => m.Key)
                    .ToList();
                foreach (var k in settled)
                    this.marked.Remove(k);
            }

            return old == null
                || old.Error != fresh.Error
                || !old.Items.Select(n => (n.Key, n.Updated, n.Unread)).SequenceEqual(fresh.Items.Select(n => (n.Key, n.Updated, n.Unread)));
        }
        finally
        {
            // After a token change the entry under this key, if any, is a newer fetch's.
            if (generation == this.tokenGeneration)
                this.loads.Remove(key);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Accounts and tokens
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds the account typed on <paramref name="host"/>, once the provider says it exists. Null when added;
    /// otherwise why not.
    /// </summary>
    public async Task<string?> AddAsync(CodeProvider provider, string host, string typed)
    {
        host = provider == CodeProvider.AzureDevOps
            ? AzureDevOpsSource.Split(typed).Org is { } org ? AzureDevOpsSource.OrgHost(org) : CodeSources.DefaultHost(provider)
            : CodeSource.CleanHost(host.Length > 0 ? host : CodeSources.DefaultHost(provider));
        if (typed.Trim().Length == 0)
            return this.l.TypeAccountFirst;

        var (account, error) = await CodeSources.For(provider).ResolveAsync(host, typed, this.secrets.CodeToken(provider, host)).ConfigureAwait(true);
        if (account == null)
            return error ?? this.l.AccountNotFound;
        if (this.Accounts.Any(a => a.Key == account.Key))
            return this.l.AlreadyHereFormat(account.Display);
        this.settings.CodeAccounts = [.. this.Accounts, account];
        return null;
    }

    public void Remove(CodeAccount account) => this.settings.CodeAccounts = this.Accounts.Where(a => a.Key != account.Key).ToList();

    /// <summary>
    /// The servers a token can be set for: every server an account is on, GitHub's always, and one more
    /// that Settings asks about (an Azure DevOps organisation that needs a token before its first project).
    /// </summary>
    public IReadOnlyList<(CodeProvider Provider, string Host)> TokenServers((CodeProvider, string)? extra = null)
    {
        var servers = new List<(CodeProvider, string)> { (CodeProvider.GitHub, "github.com") };
        servers.AddRange(this.Accounts.Select(a => (a.Provider, a.Host)));
        if (extra is { } e)
            servers.Add(e);
        return servers.Distinct().ToList();
    }

    public bool HasToken(CodeProvider provider, string host) => this.secrets.CodeToken(provider, host) != null;

    public void SetToken(CodeProvider provider, string host, string? token) => this.secrets.SetCodeToken(provider, host, token);

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}
