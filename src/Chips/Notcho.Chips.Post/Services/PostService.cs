using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>The networks the Post tab writes a post for, in the order its chips show.</summary>
public enum PostPlatform
{
    X,
    Bluesky,
    LinkedIn,
    Facebook,
    Discord
}

/// <summary>
/// Someone a post can mention as <c>@Alias</c>, and who they are on each network. X and Bluesky take a handle;
/// LinkedIn and Facebook only link a mention picked from their own typeahead, which searches names, so for
/// those it's the name they go by there. Discord takes a username, or a user ID for a mention that always links.
/// Blank means nothing there: the mention becomes their name.
/// </summary>
public sealed record PostPerson(string Alias, string FirstName, string LastName, string X, string Bluesky, string LinkedIn, string Facebook, string Discord)
{
    /// <summary>First and last name, or the alias when neither is set.</summary>
    public string Name
    {
        get
        {
            var name = $"{this.FirstName} {this.LastName}".Trim();
            return name.Length > 0 ? name : this.Alias;
        }
    }

    /// <summary>What's set for a network, trimmed; blank when nothing is.</summary>
    public string On(PostPlatform platform) => (platform switch
    {
        PostPlatform.X => this.X,
        PostPlatform.Bluesky => this.Bluesky,
        PostPlatform.LinkedIn => this.LinkedIn,
        PostPlatform.Facebook => this.Facebook,
        _ => this.Discord
    }).Trim();
}

/// <summary>
/// The Post tab's text rules, free of state: what an <c>@Alias</c> becomes on each network, and how each
/// network counts a post's length.
/// </summary>
public static partial class PostText
{
    /// <summary>X and Mastodon count every link as this many characters, however long it is.</summary>
    const int LinkWeight = 23;

    /// <summary>The most characters each network takes in a post.</summary>
    public static int Limit(PostPlatform platform) => platform switch
    {
        PostPlatform.X => 280,
        PostPlatform.Bluesky => 300,
        PostPlatform.LinkedIn => 3000,
        PostPlatform.Facebook => 63206,
        // Without Nitro, which raises it to 4,000.
        _ => 2000
    };

    /// <summary>The network's name, as it writes it.</summary>
    public static string Name(PostPlatform platform) => platform switch
    {
        PostPlatform.X => "X",
        PostPlatform.Bluesky => "Bluesky",
        PostPlatform.LinkedIn => "LinkedIn",
        PostPlatform.Facebook => "Facebook",
        _ => "Discord"
    };

    /// <summary>
    /// The post as written for <paramref name="platform"/>: each <c>@Alias</c> of someone in
    /// <paramref name="people"/> becomes their handle there (X, Bluesky), the name they go by there
    /// (LinkedIn, Facebook), or their name where they've nothing set. Any other @ is left as typed.
    /// </summary>
    public static string Render(string text, IReadOnlyList<PostPerson> people, PostPlatform platform)
    {
        if (String.IsNullOrEmpty(text) || people.Count == 0)
            return text ?? "";

        var byAlias = people
            .Where(p => p.Alias.Length > 0)
            .GroupBy(p => p.Alias, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return MentionPattern().Replace(text, match => byAlias.TryGetValue(match.Groups[1].Value, out var person)
            ? Mention(person, platform)
            : match.Value);
    }

    /// <summary>The people in <paramref name="people"/> the post mentions, each once.</summary>
    public static IReadOnlyList<PostPerson> Mentioned(string text, IReadOnlyList<PostPerson> people)
    {
        if (String.IsNullOrEmpty(text) || people.Count == 0)
            return [];
        var aliases = MentionPattern().Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return people.Where(p => aliases.Contains(p.Alias)).ToList();
    }

    /// <summary>What one person's mention becomes on a network.</summary>
    public static string Mention(PostPerson person, PostPlatform platform)
    {
        var there = person.On(platform);
        if (there.Length == 0)
            return person.Name;

        return platform switch
        {
            PostPlatform.X => "@" + there.TrimStart('@'),
            // A Bluesky handle is a domain: a bare username links to nobody, so it's taken as theirs on bsky.social.
            PostPlatform.Bluesky => "@" + BlueskyHandle(there),
            // A user ID is Discord's own mention, which links wherever it's sent; a username links when the
            // person is in the server or the chat it's sent to.
            PostPlatform.Discord => DiscordIdPattern().IsMatch(there) ? $"<@{there}>" : "@" + there.TrimStart('@'),
            _ => there.TrimStart('@')
        };
    }

    /// <summary>A Bluesky handle as a domain: "jon" is "jon.bsky.social".</summary>
    public static string BlueskyHandle(string handle)
    {
        var bare = handle.Trim().TrimStart('@');
        return bare.Contains('.') ? bare : bare + ".bsky.social";
    }

    /// <summary>
    /// The post's length as the network counts it: X weighs links at 23 and most characters outside Latin
    /// scripts (CJK, emoji) at 2; Bluesky counts what reads as one character; LinkedIn, Facebook and Discord count code points.
    /// </summary>
    public static int Count(string text, PostPlatform platform)
    {
        var normalized = (text ?? "").Normalize(NormalizationForm.FormC);
        return platform switch
        {
            PostPlatform.X => CountX(normalized),
            PostPlatform.Bluesky => new StringInfo(normalized).LengthInTextElements,
            _ => normalized.EnumerateRunes().Count()
        };
    }

    static int CountX(string text)
    {
        var total = 0;
        var last = 0;
        foreach (Match link in LinkPattern().Matches(text))
        {
            total += WeightX(text[last..link.Index]) + LinkWeight;
            last = link.Index + link.Length;
        }
        return total + WeightX(text[last..]);
    }

    static int WeightX(string text) => text.EnumerateRunes().Sum(r => IsLight(r.Value) ? 1 : 2);

    /// <summary>twitter-text's ranges that count as one; everything else counts as two.</summary>
    static bool IsLight(int codePoint) => codePoint is (>= 0 and <= 4351) or (>= 8192 and <= 8205) or (>= 8208 and <= 8223) or (>= 8242 and <= 8247);

    /// <summary>An @ not inside a word or an email address, then the alias: letters, digits, _ and inner dots.</summary>
    [GeneratedRegex(@"(?<![\w@.])@([\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*)")]
    private static partial Regex MentionPattern();

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();

    /// <summary>
    /// A handle typed or pasted for X or Bluesky, as kept: a profile link becomes the handle in it
    /// (x.com/jon, bsky.app/profile/jon.bsky.social), and a leading @ goes.
    /// </summary>
    public static string CleanHandle(string? typed)
    {
        var text = (typed ?? "").Trim();
        var link = ProfileLinkPattern().Match(text);
        if (link.Success)
            text = Uri.UnescapeDataString(link.Groups[1].Value);
        return text.TrimStart('@').Trim();
    }

    /// <summary>
    /// A Discord username or user ID typed or pasted, as kept: a profile link (discord.com/users/123…) becomes the
    /// ID in it, a leading @ goes, and a username is lower case, as Discord keeps it.
    /// </summary>
    public static string CleanDiscord(string? typed)
    {
        var text = (typed ?? "").Trim();
        var link = DiscordLinkPattern().Match(text);
        if (link.Success)
            return link.Groups[1].Value;
        return text.TrimStart('@').Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Where to see who a box names, so a handle can be checked before it's saved: the profile on X and Bluesky (and on
    /// Discord for a user ID; a username has no page of its own), and a people search on LinkedIn and Facebook, whose
    /// boxes hold a name, which is <paramref name="name"/> when left blank. Null when there's nothing to look at.
    /// </summary>
    public static string? ProfileUrl(PostPlatform platform, string? typed, string? name = null)
    {
        switch (platform)
        {
            case PostPlatform.X:
                var x = CleanHandle(typed);
                return x.Length == 0 ? null : "https://x.com/" + Uri.EscapeDataString(x);

            case PostPlatform.Bluesky:
                var bluesky = CleanHandle(typed);
                return bluesky.Length == 0 ? null : "https://bsky.app/profile/" + Uri.EscapeDataString(BlueskyHandle(bluesky));

            case PostPlatform.Discord:
                var discord = CleanDiscord(typed);
                return DiscordIdPattern().IsMatch(discord) ? "https://discord.com/users/" + discord : null;

            default:
                var given = (typed ?? "").Trim().TrimStart('@');
                var linkedIn = platform == PostPlatform.LinkedIn;
                // A profile link pasted is opened as it is; a profile's own name in its link (jon-smith-1a2b3c,
                // jon.smith2) is its page; anything else is a name, searched for.
                if (given.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(given, UriKind.Absolute, out var pasted))
                    return pasted.ToString();
                if (ProfileSlugPattern().IsMatch(given))
                    return linkedIn
                        ? "https://www.linkedin.com/in/" + Uri.EscapeDataString(given)
                        : "https://www.facebook.com/" + Uri.EscapeDataString(given);
                var who = given.Length > 0 ? given : (name ?? "").Trim();
                if (who.Length == 0)
                    return null;
                return linkedIn
                    ? "https://www.linkedin.com/search/results/people/?keywords=" + Uri.EscapeDataString(who)
                    : "https://www.facebook.com/search/people/?q=" + Uri.EscapeDataString(who);
        }
    }

    /// <summary>An alias made from a name: its first word, keeping only what an alias can hold ("Jon Smith" is "Jon").</summary>
    public static string AliasFrom(string name)
    {
        var first = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return new string(first.Where(c => Char.IsLetterOrDigit(c) || c == '_').ToArray());
    }

    /// <summary>A name as first and last: the first word, and the rest.</summary>
    public static (string First, string Last) SplitName(string name)
    {
        var words = name.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        return words.Length switch
        {
            0 => ("", ""),
            1 => (words[0], ""),
            _ => (words[0], words[1].Trim())
        };
    }

    [GeneratedRegex(@"^(?:https?://)?(?:www\.|m\.|mobile\.)?(?:x\.com|twitter\.com|bsky\.app/profile)/@?([^/?#\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileLinkPattern();

    /// <summary>
    /// A LinkedIn or Facebook profile's name as its link has it: one word with a dash, a dot or a digit in it
    /// (jon-smith-1a2b3c, jon.smith2), which a person's name hasn't.
    /// </summary>
    [GeneratedRegex(@"^(?=[\w.\-]*[\d.\-])[\w][\w.\-]*$")]
    private static partial Regex ProfileSlugPattern();

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?discord(?:app)?\.com/users/(\d{17,20})", RegexOptions.IgnoreCase)]
    private static partial Regex DiscordLinkPattern();

    /// <summary>A Discord user ID: a snowflake, 17 to 20 digits.</summary>
    [GeneratedRegex(@"^\d{17,20}$")]
    private static partial Regex DiscordIdPattern();

    /// <summary>What an alias can be: what <see cref="MentionPattern"/> reads after the @.</summary>
    [GeneratedRegex(@"^[\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)*$")]
    public static partial Regex AliasPattern();
}

/// <summary>
/// The Post tab: one post written once, with <c>@Alias</c> for the people in Settings, shown as each network
/// needs it - X, Bluesky, LinkedIn, Facebook, Discord - to copy and paste into each. Nothing is posted from here and
/// nothing is kept but the post being written, so it's still there after Notcho restarts.
/// </summary>
[Singleton]
public sealed class PostService
{
    readonly PostSettings settings;
    readonly IClipboardWatcher clipboard;
    readonly ClipboardService history;
    readonly PostServiceLocalized l;

    public PostService(PostSettings settings, IClipboardWatcher clipboard, ClipboardService history, Notcho.Services.PostServiceLocalized l)
    {
        this.l = l;
        this.settings = settings;
        this.clipboard = clipboard;
        this.history = history;
        // People added, changed or restored from a backup: every mention may read differently.
        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(PostSettings.PostPeople))
                this.Raise();
        };
    }

    /// <summary>What the tab shows changed. While the post is typed in the panel, the tab follows in place.</summary>
    public event EventHandler? Changed;

    /// <summary>The post as written, with <c>@Alias</c> mentions.</summary>
    public string Text => this.settings.PostDraft;

    public IReadOnlyList<PostPerson> People => this.settings.PostPeople;

    /// <summary>The network the tab shows the post for.</summary>
    public PostPlatform Platform => this.settings.PostPlatform;

    /// <summary>The post is being typed in the panel: the tab isn't built again under the text box.</summary>
    public bool IsTyping { get; private set; }

    /// <summary>The tab shows the people to mention instead of the post. Not kept: it opens on the post.</summary>
    public bool Picking { get; private set; }

    /// <summary>The network the post was last copied for, until the post or the network changes.</summary>
    public PostPlatform? Copied { get; private set; }

    /// <summary>The post as written for the network showing.</summary>
    public string Rendered => PostText.Render(this.Text, this.People, this.Platform);

    /// <summary>The post's length as the network showing counts it.</summary>
    public int Count => PostText.Count(this.Rendered, this.Platform);

    public int Limit => PostText.Limit(this.Platform);

    /// <summary>The post's length as <paramref name="platform"/> counts it, written for it.</summary>
    public int CountOn(PostPlatform platform) => PostText.Count(PostText.Render(this.Text, this.People, platform), platform);

    public void SetTyping(bool typing)
    {
        if (this.IsTyping == typing)
            return;
        this.IsTyping = typing;
        this.Raise();
    }

    public void SetText(string? text)
    {
        text ??= "";
        if (text == this.Text)
            return;
        this.settings.PostDraft = text;
        this.Copied = null;
        this.Raise();
    }

    public void Choose(PostPlatform platform)
    {
        if (platform == this.Platform)
            return;
        this.settings.PostPlatform = platform;
        this.Raise();
    }

    public void SetPicking(bool picking)
    {
        if (this.Picking == picking)
            return;
        this.Picking = picking;
        this.Raise();
    }

    /// <summary>Adds <c>@Alias</c> to the end of the post and goes back to it.</summary>
    public void Mention(PostPerson person)
    {
        var text = this.Text;
        var gap = text.Length == 0 || Char.IsWhiteSpace(text[^1]) ? "" : " ";
        this.Picking = false;
        this.SetText(text + gap + "@" + person.Alias + " ");
    }

    /// <summary>Puts the post, as written for the network showing, on the clipboard.</summary>
    public void Copy()
    {
        var rendered = this.Rendered;
        if (String.IsNullOrWhiteSpace(rendered))
            return;
        this.clipboard.SetText(rendered);
        this.Copied = this.Platform;
        this.Raise();
    }

    /// <summary>The newest text on the clipboard becomes the post. Nothing on it: nothing happens.</summary>
    public void Paste()
    {
        var newest = this.history.Items.MaxBy(i => i.Copied)?.Text;
        if (!String.IsNullOrWhiteSpace(newest))
            this.SetText(newest);
    }

    public void Clear() => this.SetText("");

    // ---------------------------------------------------------------------------------------------
    // People, from Settings
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds someone, or changes the person who had the alias <paramref name="replacing"/>. Returns why they
    /// can't be saved, or null when they were.
    /// </summary>
    public string? Save(PostPerson person, string? replacing)
    {
        var alias = person.Alias.Trim().TrimStart('@');
        if (alias.Length == 0)
            return this.l.NeedsAlias;
        if (!PostText.AliasPattern().IsMatch(alias))
            return this.l.AliasCharacters;

        var people = this.People.ToList();
        var taken = people.Any(p => p.Alias.Equals(alias, StringComparison.OrdinalIgnoreCase)
            && !p.Alias.Equals(replacing, StringComparison.OrdinalIgnoreCase));
        if (taken)
            return this.l.AliasTakenFormat(alias);

        var saved = person with
        {
            Alias = alias,
            FirstName = person.FirstName.Trim(),
            LastName = person.LastName.Trim(),
            X = PostText.CleanHandle(person.X),
            Bluesky = PostText.CleanHandle(person.Bluesky),
            LinkedIn = person.LinkedIn.Trim().TrimStart('@'),
            Facebook = person.Facebook.Trim().TrimStart('@'),
            Discord = PostText.CleanDiscord(person.Discord)
        };
        var at = replacing == null ? -1 : people.FindIndex(p => p.Alias.Equals(replacing, StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
            people[at] = saved;
        else
            people.Add(saved);
        this.settings.PostPeople = people.OrderBy(p => p.Alias, StringComparer.OrdinalIgnoreCase).ToList();
        return null;
    }

    public void Remove(PostPerson person)
        => this.settings.PostPeople = this.People.Where(p => !p.Alias.Equals(person.Alias, StringComparison.OrdinalIgnoreCase)).ToList();

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}
