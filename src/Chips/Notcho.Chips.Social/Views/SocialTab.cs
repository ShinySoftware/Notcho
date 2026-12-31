using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Social tab: a chip per category across the top, then the chosen category's posts from Bluesky and
/// X, newest first - who wrote it and how long ago, the post, and its replies, reposts and likes. A click
/// opens the post on the network's site.
/// </summary>
sealed class SocialTab : VerticalStackLayout
{
    readonly ILauncher launcher;
    const double ListHeight = 330;
    static readonly Color BlueskyBlue = Color.FromArgb("#1185FE");

    readonly SocialTabLocalized l;

    public SocialTab(SocialService social, RemoteImages images, Action openSettings, TimeProvider time, SocialTabLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.l = l;
        this.Spacing = 10;

        var chips = social.Chips;
        if (chips.Count == 0)
        {
            this.Children.Add(TabParts.Empty(
                "bubble.left.and.bubble.right.fill",
                BlueskyBlue,
                l.Social,
                l.EmptyText,
                l.AddAccountsInSettings,
                openSettings));
            return;
        }

        this.Children.Add(TabParts.Header(chips, social.Filter, social.SetFilter, openSettings));

        var posts = social.Posts(out var loading, out var problems);
        if (posts.Count == 0)
        {
            var message = loading ? l.Fetching
                : problems.Count > 0 ? String.Join("\n", problems)
                : l.NoPosts;
            this.Children.Add(TabParts.Message(message));
            return;
        }

        var now = time.GetUtcNow();
        this.Children.Add(TabParts.List(this, posts, p => this.Row(p, images, now), problems.Count > 0 ? ListHeight - 24 : ListHeight));
        // Some accounts answered and some didn't: say so under the posts.
        if (problems.Count > 0)
            this.Children.Add(Ui.Label(problems.Count > 1 ? l.ProblemAndMoreFormat(problems[0], problems.Count - 1) : problems[0], 11, color: Ui.Orange));
    }

    View Row(SocialPost post, RemoteImages images, DateTimeOffset now)
    {
        var tint = post.Network == SocialNetwork.X ? Ui.Secondary : BlueskyBlue;
        var avatar = TabParts.Avatar(images, post.Avatar, post.Author.Length > 0 ? post.Author[..1].ToUpperInvariant() : "?", 32, tint);

        var name = Ui.Label(post.Author, 12, bold: true);
        name.HorizontalOptions = LayoutOptions.Start;
        var meta = new HorizontalStackLayout { Spacing = 6, Children = { name, Ui.Label("@" + post.Handle, 11, color: Ui.Tertiary) } };
        if (post.Published is { } published)
            meta.Children.Add(Ui.Label("· " + TabParts.Age(now - published), 11, color: Ui.Tertiary));
        if (post.Network == SocialNetwork.X)
            meta.Children.Add(Ui.Label("· X", 11, bold: true, color: Ui.Secondary));

        var body = new VerticalStackLayout { Spacing = 3 };
        if (post.RepostedBy != null)
        {
            body.Children.Add(new HorizontalStackLayout
            {
                Spacing = 4,
                Children = { Ui.Symbol("arrow.2.squarepath", 9, Ui.Green), Ui.Label(this.l.RepostedByFormat(post.RepostedBy), 10, color: Ui.Green) }
            });
        }
        body.Children.Add(meta);
        body.Children.Add(TabParts.Wrapped(Ui.Label(post.Text, 12, color: Ui.Text), 4));
        body.Children.Add(new HorizontalStackLayout
        {
            Spacing = 14,
            Children =
            {
                Stat("bubble.left", post.Replies),
                Stat("arrow.2.squarepath", post.Reposts),
                Stat("heart", post.Likes)
            }
        });

        var grid = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { avatar.At(column: 0), body.At(column: 1) }
        };
        return TabParts.Row(grid, () => TabParts.Open(this.launcher, post.Link), this.l.PostDescriptionFormat(post.Author, post.Text));
    }

    static View Stat(string symbol, int count)
        => new HorizontalStackLayout
        {
            Spacing = 3,
            Children = { Ui.Symbol(symbol, 10, Ui.Tertiary), Ui.Label(TabParts.Count(count), 10, color: Ui.Tertiary) }
        };
}
