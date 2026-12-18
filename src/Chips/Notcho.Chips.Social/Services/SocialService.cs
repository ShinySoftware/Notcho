using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Shiny;

namespace Notcho.Services;

public enum SocialNetwork
{
    Bluesky,
    X
}

/// <summary>An account the Social tab follows, filed under a category of your own ("Tech", "Friends").</summary>
public sealed record SocialAccount(SocialNetwork Network, string Handle, string Category)
{
    public string Key => $"{this.Network}:{this.Handle}".ToLowerInvariant();
}

/// <summary>A post, with what the list shows and where a click goes.</summary>
/// <param name="RepostedBy">Whose repost brought it into the account's feed; null for the account's own post.</param>
public sealed record SocialPost(
    string Link,
    SocialNetwork Network,
    string Author,
    string Handle,
    string? Avatar,
    string Text,
    DateTimeOffset? Published,
    int Replies,
    int Reposts,
    int Likes,
    string? RepostedBy
);

/// <summary>
/// Posts from the Bluesky and X accounts you follow here, a chip per category you file them under. Bluesky's
/// public API needs no account; X has no free way to read posts, so X accounts need an API bearer token
/// (see <see cref="SocialSecrets"/>). LinkedIn offers no API for reading feeds at all.
/// </summary>
/// <remarks>
/// Only the chosen chip's accounts are fetched, each once it goes stale: Bluesky after five minutes, X after
/// fifteen, since every X read is counted against the token's plan.
/// </remarks>
[Singleton]
public sealed class SocialService
{
    public const string All = "all";
    /// <summary>Posts shown at most.</summary>
    const int MaxPosts = 60;
    static readonly TimeSpan BlueskyStale = TimeSpan.FromMinutes(5);
    static readonly TimeSpan XStale = TimeSpan.FromMinutes(15);
    static readonly TimeSpan FailedRetry = TimeSpan.FromMinutes(2);
    const string BlueskyApi = "https://public.api.bsky.app/xrpc/";
    const string XApi = "https://api.x.com/2/";

    readonly SocialSettings settings;
    readonly Secrets secrets;
    readonly TimeProvider time;
    readonly SocialServiceLocalized l;
    readonly HttpClient http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(15) };
    readonly Dictionary<string, Fetched> feeds = new();
    readonly Dictionary<string, Task<bool>> loads = new();
    bool refreshing;
    bool refreshQueued;

    sealed record Fetched(IReadOnlyList<SocialPost> Posts, DateTime FetchedUtc, string? Error = null);

    public SocialService(SocialSettings settings, Secrets secrets, TimeProvider time, Notcho.Services.SocialServiceLocalized l)
    {
        this.settings = settings;
        this.l = l;
        this.secrets = secrets;
        this.time = time;
        this.http.DefaultRequestHeaders.UserAgent.ParseAdd("Notcho/1.0");

        settings.Changed += (_, key) =>
        {
            if (key != nameof(SocialSettings.SocialAccounts))
                return;
            this.Prune();
            this.Raise();
            _ = this.RefreshAsync();
        };
        secrets.Changed += (_, key) =>
        {
            if (key != "XBearerToken")
                return;
            // Whatever X said before was said to the old token.
            foreach (var account in this.Accounts.Where(a => a.Network == SocialNetwork.X))
                this.feeds.Remove(account.Key);
            this.Raise();
            _ = this.RefreshAsync();
        };
    }

    DateTime UtcNow => this.time.GetUtcNow().UtcDateTime;

    /// <summary>New posts arrived, or the accounts or the chosen chip changed.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<SocialAccount> Accounts => this.settings.SocialAccounts;

    public bool HasXToken => this.secrets.XBearerToken != null;

    /// <summary>The categories, in the order their first account was added.</summary>
    public IReadOnlyList<string> Categories => this.Accounts.Select(a => a.Category).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>All, then a chip per category - just the one, when everything is in a single category.</summary>
    public IReadOnlyList<FeedChip> Chips
    {
        get
        {
            var categories = this.Categories;
            if (categories.Count == 0)
                return [];
            var chips = new List<FeedChip>();
            if (categories.Count > 1)
                chips.Add(new FeedChip(All, this.l.All));
            chips.AddRange(categories.Select(c => new FeedChip(c, c)));
            return chips;
        }
    }

    /// <summary>The chosen chip: the one last picked while it's still there, else the first.</summary>
    public string? Filter
    {
        get
        {
            var chips = this.Chips;
            var chosen = this.settings.SocialFilter;
            return chips.FirstOrDefault(c => String.Equals(c.Key, chosen, StringComparison.OrdinalIgnoreCase))?.Key ?? chips.FirstOrDefault()?.Key;
        }
    }

    public void SetFilter(string key)
    {
        this.settings.SocialFilter = key;
        this.Raise();
        _ = this.RefreshAsync();
    }

    IReadOnlyList<SocialAccount> AccountsFor(string? chip) => chip == null
        ? []
        : this.Accounts.Where(a => chip == All || String.Equals(a.Category, chip, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The chosen chip's posts, newest first.</summary>
    /// <param name="loading">Some account hasn't answered yet.</param>
    /// <param name="problems">Why an account couldn't be read, one line each.</param>
    public IReadOnlyList<SocialPost> Posts(out bool loading, out IReadOnlyList<string> problems)
    {
        var accounts = this.AccountsFor(this.Filter);
        var fetched = accounts.Select(a => (Account: a, Feed: this.feeds.GetValueOrDefault(a.Key))).ToList();
        loading = fetched.Any(f => f.Feed == null);
        problems = fetched
            .Where(f => f.Feed?.Error != null)
            .Select(f => $"{Display(f.Account)}: {f.Feed!.Error}")
            .Distinct()
            .ToList();

        return fetched
            .SelectMany(f => f.Feed?.Posts ?? [])
            .DistinctBy(p => p.Link)
            .OrderByDescending(p => p.Published ?? DateTimeOffset.MinValue)
            .Take(MaxPosts)
            .ToList();
    }

    public string Display(SocialAccount account) => account.Network == SocialNetwork.X ? this.l.OnXFormat(account.Handle) : $"@{account.Handle}";

    /// <summary>
    /// Fetches the chosen chip's stale accounts, all at once, raising <see cref="Changed"/> once at the end
    /// when anything changed. Asked while one runs, it runs again after.
    /// </summary>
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
                var results = await Task.WhenAll(this.AccountsFor(this.Filter).Select(this.RefreshAsync)).ConfigureAwait(true);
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

    Task<bool> RefreshAsync(SocialAccount account)
    {
        var old = this.feeds.GetValueOrDefault(account.Key);
        var stale = old?.Error != null ? FailedRetry : account.Network == SocialNetwork.X ? XStale : BlueskyStale;
        if (old != null && this.UtcNow - old.FetchedUtc < stale)
            return Task.FromResult(false);
        if (this.loads.TryGetValue(account.Key, out var loading))
            return loading;

        var load = this.LoadAsync(account, old);
        // One that finished at once (X without a token) has already let go of its entry: kept, it would stay forever.
        if (!load.IsCompleted)
            this.loads[account.Key] = load;
        return load;
    }

    async Task<bool> LoadAsync(SocialAccount account, Fetched? old)
    {
        try
        {
            var fresh = account.Network == SocialNetwork.X
                ? await this.FetchXAsync(account.Handle).ConfigureAwait(true)
                : await this.FetchBlueskyAsync(account.Handle).ConfigureAwait(true);

            // A failure keeps the posts already there, and says why.
            if (fresh.Error != null && old != null)
                fresh = fresh with { Posts = old.Posts };
            // Removed while it was fetching: not kept, or it would stay for good.
            if (this.Accounts.All(a => a.Key != account.Key))
                return false;
            this.feeds[account.Key] = fresh;
            return old == null || old.Error != fresh.Error || !old.Posts.Select(p => p.Link).SequenceEqual(fresh.Posts.Select(p => p.Link));
        }
        finally
        {
            this.loads.Remove(account.Key);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Bluesky
    // ---------------------------------------------------------------------------------------------

    async Task<Fetched> FetchBlueskyAsync(string handle)
    {
        try
        {
            var url = $"{BlueskyApi}app.bsky.feed.getAuthorFeed?actor={Uri.EscapeDataString(handle)}&limit=30&filter=posts_no_replies";
            using var response = await this.http.GetAsync(url).ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
                return this.Failed(response.StatusCode == HttpStatusCode.BadRequest ? this.l.BlueskyUnknownAccount : this.l.BlueskyNoAnswer);

            var root = JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(true));
            var posts = (root?["feed"] as JsonArray ?? [])
                .Select(ParseBluesky)
                .OfType<SocialPost>()
                .ToList();
            return new Fetched(posts, this.UtcNow);
        }
        catch
        {
            return this.Failed(this.l.BlueskyUnreachable);
        }
    }

    SocialPost? ParseBluesky(JsonNode? item)
    {
        var post = item?["post"];
        var author = post?["author"];
        var uri = Str(post?["uri"]);
        var handle = Str(author?["handle"]);
        if (post == null || uri == null || handle == null)
            return null;

        // at://did:plc:…/app.bsky.feed.post/<rkey> is https://bsky.app/profile/<handle>/post/<rkey>.
        var rkey = uri[(uri.LastIndexOf('/') + 1)..];
        var record = post["record"];
        var text = Str(record?["text"]) ?? "";
        if (text.Length == 0)
            text = post["embed"] != null ? this.l.SharedPhotoOrLink : "";

        // A repost goes in when it was reposted, not when it was first written.
        var reason = item!["reason"];
        var reposted = Str(reason?["$type"])?.EndsWith("reasonRepost", StringComparison.Ordinal) == true;
        var by = reposted ? Str(reason!["by"]?["displayName"]) ?? Str(reason["by"]?["handle"]) : null;
        var published = Date(reposted ? reason!["indexedAt"] : null) ?? Date(record?["createdAt"]) ?? Date(post["indexedAt"]);

        return new SocialPost(
            $"https://bsky.app/profile/{handle}/post/{rkey}",
            SocialNetwork.Bluesky,
            Str(author!["displayName"]) is { Length: > 0 } name ? name : handle,
            handle,
            Str(author["avatar"]),
            text,
            published,
            Int(post["replyCount"]),
            Int(post["repostCount"]),
            Int(post["likeCount"]),
            by
        );
    }

    // ---------------------------------------------------------------------------------------------
    // X
    // ---------------------------------------------------------------------------------------------

    async Task<Fetched> FetchXAsync(string handle)
    {
        if (this.secrets.XBearerToken is not { } token)
            return this.Failed(this.l.XNeedsToken);

        try
        {
            var user = await this.XUserAsync(handle, token).ConfigureAwait(true);
            if (user.Error != null)
                return this.Failed(user.Error);

            var url = $"{XApi}users/{user.Id}/tweets?max_results=10&exclude=replies&tweet.fields=created_at,public_metrics";
            var (root, error) = await this.XGetAsync(url, token).ConfigureAwait(true);
            if (error != null)
                return this.Failed(error);

            var posts = (root?["data"] as JsonArray ?? [])
                .Select(t => ParseX(t, user))
                .OfType<SocialPost>()
                .ToList();
            return new Fetched(posts, this.UtcNow);
        }
        catch
        {
            return this.Failed(this.l.XUnreachable);
        }
    }

    sealed record XUser(string? Id, string Name, string Username, string? Avatar, string? Error = null);

    /// <summary>X users by handle: looked up once, since each lookup counts against the token's plan.</summary>
    readonly Dictionary<string, XUser> xUsers = new(StringComparer.OrdinalIgnoreCase);

    async Task<XUser> XUserAsync(string handle, string token)
    {
        if (this.xUsers.TryGetValue(handle, out var known))
            return known;

        var (root, error) = await this.XGetAsync($"{XApi}users/by/username/{Uri.EscapeDataString(handle)}?user.fields=profile_image_url", token).ConfigureAwait(true);
        if (error != null)
            return new XUser(null, handle, handle, null, error);
        var data = root?["data"];
        if (Str(data?["id"]) is not { } id)
            return new XUser(null, handle, handle, null, this.l.XUnknownAccount);

        var user = new XUser(id, Str(data!["name"]) ?? handle, Str(data["username"]) ?? handle, Str(data["profile_image_url"]));
        this.xUsers[handle] = user;
        return user;
    }

    async Task<(JsonNode? Root, string? Error)> XGetAsync(string url, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await this.http.SendAsync(request).ConfigureAwait(true);
        if (!response.IsSuccessStatusCode)
        {
            return (null, response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => this.l.XTokenRefused,
                HttpStatusCode.PaymentRequired or HttpStatusCode.Forbidden => this.l.XPlanNoReading,
                HttpStatusCode.TooManyRequests => this.l.XLimitUsedUp,
                HttpStatusCode.NotFound => this.l.XUnknownAccount,
                _ => this.l.XNoAnswer
            });
        }
        return (JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(true)), null);
    }

    static SocialPost? ParseX(JsonNode? tweet, XUser user)
    {
        var id = Str(tweet?["id"]);
        if (id == null)
            return null;
        var metrics = tweet!["public_metrics"];
        return new SocialPost(
            $"https://x.com/{user.Username}/status/{id}",
            SocialNetwork.X,
            user.Name,
            user.Username,
            user.Avatar,
            WebUtility.HtmlDecode(Str(tweet["text"]) ?? ""),
            Date(tweet["created_at"]),
            Int(metrics?["reply_count"]),
            Int(metrics?["retweet_count"]),
            Int(metrics?["like_count"]),
            null
        );
    }

    // ---------------------------------------------------------------------------------------------
    // Adding and removing
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds the account typed - a handle, with or without its @, or its profile's address - once the network
    /// says it exists. Null when added; otherwise why not, to show under the box.
    /// </summary>
    public async Task<string?> AddAsync(SocialNetwork network, string typed, string category)
    {
        var handle = Normalize(network, typed);
        if (handle.Length == 0)
            return this.l.TypeHandleFirst;
        category = category.Trim() is { Length: > 0 } c ? c : this.l.Following;

        string? canonical;
        if (network == SocialNetwork.Bluesky)
        {
            canonical = await this.BlueskyHandleAsync(handle).ConfigureAwait(true);
            if (canonical == null)
                return this.l.BlueskyUnknownHandleFormat(handle);
        }
        else
        {
            if (this.secrets.XBearerToken is not { } token)
                return this.l.AddXTokenFirst;
            var user = await this.XUserAsync(handle, token).ConfigureAwait(true);
            if (user.Error != null)
                return user.Error;
            canonical = user.Username;
        }

        var account = new SocialAccount(network, canonical, category);
        if (this.Accounts.Any(a => a.Key == account.Key))
            return this.l.AlreadyHereFormat(canonical);
        this.settings.SocialAccounts = [.. this.Accounts, account];
        return null;
    }

    public void Remove(SocialAccount account) => this.settings.SocialAccounts = this.Accounts.Where(a => a.Key != account.Key).ToList();

    async Task<string?> BlueskyHandleAsync(string handle)
    {
        try
        {
            using var response = await this.http.GetAsync($"{BlueskyApi}app.bsky.actor.getProfile?actor={Uri.EscapeDataString(handle)}").ConfigureAwait(true);
            if (!response.IsSuccessStatusCode)
                return null;
            var root = JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(true));
            return Str(root?["handle"]);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>"@name", "name", or a profile's address, as a bare handle. A Bluesky name without a domain is on bsky.social.</summary>
    /// <summary>
    /// The account's page on its network, for a handle as typed (a link, an @ or a bare Bluesky name are taken as
    /// <see cref="AddAsync"/> takes them), so it can be checked before it's added. Null when nothing's typed.
    /// </summary>
    public static string? ProfileUrl(SocialNetwork network, string typed)
    {
        var handle = Normalize(network, typed ?? "");
        if (handle.Length == 0)
            return null;
        return network == SocialNetwork.X
            ? "https://x.com/" + Uri.EscapeDataString(handle)
            : "https://bsky.app/profile/" + Uri.EscapeDataString(handle);
    }

    static string Normalize(SocialNetwork network, string typed)
    {
        var handle = typed.Trim();
        var prefixes = new[] { "https://", "http://", "www.", "bsky.app/profile/", "x.com/", "twitter.com/", "mobile.twitter.com/" };
        foreach (var prefix in prefixes.Where(p => handle.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            handle = handle[prefix.Length..];
        handle = handle.Split('/', '?')[0].TrimStart('@').Trim();
        if (network == SocialNetwork.Bluesky && handle.Length > 0 && !handle.Contains('.') && !handle.StartsWith("did:", StringComparison.Ordinal))
            handle += ".bsky.social";
        return handle;
    }

    // ---------------------------------------------------------------------------------------------

    Fetched Failed(string why) => new([], this.UtcNow, why);

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Forgets the posts of accounts no longer followed, so they don't pile up.</summary>
    void Prune()
    {
        var followed = this.Accounts.Select(a => a.Key).ToHashSet();
        foreach (var gone in this.feeds.Keys.Where(k => !followed.Contains(k)).ToList())
            this.feeds.Remove(gone);
    }

    static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    static int Int(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var i) ? i : 0;

    static DateTimeOffset? Date(JsonNode? node)
        => Str(node) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
}
