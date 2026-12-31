using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Code tab: a chip per account across the top and Inbox / Issues / PRs / Builds beside them, then your
/// notifications (like github.com/notifications), or the open issues, pull requests or CI runs across those
/// accounts - GitHub, GitLab, Azure DevOps and Gitea alike. A click opens it in the browser.
/// </summary>
sealed class CodeTab : VerticalStackLayout
{
    readonly ILauncher launcher;
    const double ListHeight = 320;
    static readonly Color Open = Color.FromArgb("#3FB950");
    static readonly Color Draft = Color.FromArgb("#8B949E");
    static readonly Color Failed = Color.FromArgb("#F85149");
    static readonly Color Running = Color.FromArgb("#D29922");
    static readonly Color Unread = Color.FromArgb("#4493F8");
    static readonly Color Merged = Color.FromArgb("#AB7DF8");

    readonly CodeTabLocalized l;

    public CodeTab(CodeService code, RemoteImages images, Action openSettings, TimeProvider time, CodeTabLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.l = l;
        this.Spacing = 10;

        var chips = code.Chips;
        if (chips.Count == 0)
        {
            this.Children.Add(TabParts.Empty(
                "chevron.left.forwardslash.chevron.right",
                Ui.Purple,
                l.Code,
                l.EmptyText,
                l.AddAccountsInSettings,
                openSettings));
            return;
        }

        this.Children.Add(TabParts.Header(chips, code.Filter, code.SetFilter, openSettings, this.Views(code)));

        var now = time.GetUtcNow();
        var mixed = code.Mixed;
        IReadOnlyList<string> problems;
        string footer;
        if (code.View == CodeView.Inbox)
        {
            this.AddInbox(code, mixed, now, openSettings);
            return;
        }
        if (code.View == CodeView.Builds)
        {
            var builds = code.Builds(out var loading, out problems);
            if (builds.Count == 0)
            {
                this.Children.Add(TabParts.Message(loading ? l.FetchingRuns : problems.Count > 0 ? String.Join("\n", problems) : l.NoRuns));
                return;
            }
            this.Children.Add(TabParts.List(this, builds, b => this.BuildRow(b.Build, b.Account, mixed, now), ListHeight));
            var failing = builds.Count(b => b.Build.State == BuildState.Failed);
            var running = builds.Count(b => b.Build.State is BuildState.Running or BuildState.Queued);
            footer = (running > 0, failing > 0) switch
            {
                (true, true) => l.RunsGoingFailedFormat(builds.Count, running, failing),
                (true, false) => l.RunsGoingFormat(builds.Count, running),
                (false, true) => l.RunsFailedFormat(builds.Count, failing),
                _ => l.RunsFormat(builds.Count)
            };
        }
        else
        {
            var items = code.Items(out var loading, out problems, out var total);
            if (items.Count == 0)
            {
                var none = code.View == CodeView.Issues ? l.NoOpenIssues : l.NoOpenPullRequests;
                this.Children.Add(TabParts.Message(loading ? l.Fetching : problems.Count > 0 ? String.Join("\n", problems) : none));
                return;
            }
            this.Children.Add(TabParts.List(this, items, i => this.ItemRow(i.Item, i.Account, images, mixed, now), ListHeight));
            footer = total > items.Count ? l.MostRecentOfFormat(items.Count, total) : l.OpenFormat(total);
        }

        var problem = this.Problem(problems);
        this.Children.Add(Ui.Label(problem ?? footer, 11, color: problem != null ? Ui.Orange : Ui.Tertiary));
    }

    /// <summary>The first problem, with how many more there are; null with none.</summary>
    string? Problem(IReadOnlyList<string> problems)
        => problems.Count == 0 ? null : problems.Count > 1 ? this.l.ProblemAndMoreFormat(problems[0], problems.Count - 1) : problems[0];

    View Views(CodeService code)
    {
        var row = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        foreach (var (view, name) in new[] { (CodeView.Inbox, this.l.Inbox), (CodeView.Issues, this.l.Issues), (CodeView.PullRequests, this.l.PullRequests), (CodeView.Builds, this.l.Builds) })
        {
            var v = view;
            row.Children.Add(Ui.Chip(name, () => code.SetView(v), code.View == v, Ui.Purple));
        }
        return row;
    }

    View ItemRow(CodeItem item, CodeAccount account, RemoteImages images, bool mixed, DateTimeOffset now)
    {
        var (symbol, color) = item switch
        {
            { IsPullRequest: true, IsDraft: true } => ("arrow.triangle.pull", Draft),
            { IsPullRequest: true } => ("arrow.triangle.pull", Open),
            _ => ("smallcircle.filled.circle", Open)
        };

        var meta = new HorizontalStackLayout { Spacing = 6 };
        if (mixed)
            meta.Children.Add(Ui.Label(CodeSources.Name(account.Provider), 10, bold: true, color: Ui.Purple));
        meta.Children.Add(Ui.Label($"{item.Repo} {item.Number}", 10, bold: true, color: Ui.Secondary));
        meta.Children.Add(Ui.Label(TabParts.Age(now - item.Updated), 10, color: Ui.Tertiary));
        if (item.IsDraft)
            meta.Children.Add(Ui.Label(this.l.Draft, 10, bold: true, color: Draft));
        if (item.State != null)
            meta.Children.Add(Ui.Label(item.State, 10, bold: true, color: Ui.Teal));

        var by = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                TabParts.Avatar(images, item.AuthorAvatar, item.Author.Length > 0 ? item.Author[..1].ToUpperInvariant() : "?", 14, Ui.Purple),
                Ui.Label(item.Author, 10, color: Ui.Tertiary)
            }
        };
        if (item.Comments > 0)
            by.Children.Add(new HorizontalStackLayout { Spacing = 3, Children = { Ui.Symbol("bubble.left", 9, Ui.Tertiary), Ui.Label(item.Comments.ToString(), 10, color: Ui.Tertiary) } });
        foreach (var label in item.Labels.Take(3))
            by.Children.Add(Label(label));

        var body = new VerticalStackLayout { Spacing = 3, Children = { meta, TabParts.Wrapped(Ui.Label(item.Title, 13, bold: true), 2), by } };
        var kind = item.IsPullRequest ? this.l.PullRequest : this.l.Issue;
        return TabParts.Row(Lead(symbol, color, body), () => TabParts.Open(this.launcher, item.Link), this.l.ItemDescriptionFormat(kind, item.Number, item.Repo, item.Title));
    }

    View BuildRow(CodeBuild build, CodeAccount account, bool mixed, DateTimeOffset now)
    {
        var (symbol, color, word) = build.State switch
        {
            BuildState.Succeeded => ("checkmark.circle.fill", Open, this.l.Succeeded),
            BuildState.Failed => ("xmark.circle.fill", Failed, this.l.Failed),
            BuildState.Running => ("arrow.triangle.2.circlepath", Running, this.l.Running),
            BuildState.Queued => ("clock", Running, this.l.Queued),
            BuildState.Cancelled => ("minus.circle", Draft, this.l.Cancelled),
            _ => ("questionmark.circle", Draft, this.l.Unknown)
        };

        var meta = new HorizontalStackLayout { Spacing = 6 };
        if (mixed)
            meta.Children.Add(Ui.Label(CodeSources.Name(account.Provider), 10, bold: true, color: Ui.Purple));
        meta.Children.Add(Ui.Label(build.Repo, 10, bold: true, color: Ui.Secondary));
        if (build.Branch != null)
            meta.Children.Add(Ui.Label(build.Branch, 10, color: Ui.Teal));
        if (build.Started is { } started)
            meta.Children.Add(Ui.Label(TabParts.Age(now - started), 10, color: Ui.Tertiary));

        var title = build.Title is { Length: > 0 } t && t != build.Name ? $"{build.Name} · {t}" : build.Name;
        var details = new List<string> { word };
        if (build.Duration is { } duration)
            details.Add(this.Took(duration));
        if (build.Actor != null)
            details.Add(build.Actor);

        var body = new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                meta,
                TabParts.Wrapped(Ui.Label(title, 13, bold: true), 2),
                Ui.Label(String.Join(" · ", details), 10, color: build.State == BuildState.Failed ? Failed : Ui.Tertiary)
            }
        };
        return TabParts.Row(Lead(symbol, color, body), () => TabParts.Open(this.launcher, build.Link), this.l.BuildDescriptionFormat(build.Name, build.Repo, word));
    }

    // ---------------------------------------------------------------------------------------------
    // Inbox
    // ---------------------------------------------------------------------------------------------

    /// <summary>A line of the inbox: a repository's heading when grouped, or a notification.</summary>
    sealed record InboxLine(string? Repo, IReadOnlyList<CodeNotification> InRepo, CodeNotification? Notification);

    void AddInbox(CodeService code, bool mixed, DateTimeOffset now, Action openSettings)
    {
        if (code.InboxNeedsToken)
        {
            var azureOnly = code.Filter != CodeService.All && code.Accounts.Where(a => a.Key == code.Filter).All(a => !CodeSources.For(a.Provider).HasInbox);
            this.Children.Add(TabParts.Empty(
                "tray.and.arrow.down.fill",
                Ui.Purple,
                this.l.Inbox,
                azureOnly ? this.l.InboxNoAzure : this.l.InboxNeedsToken,
                this.l.AddTokenInSettings,
                openSettings));
            return;
        }

        var all = code.Notifications(out var loading, out var problems);
        var filter = code.InboxFilter;
        this.Children.Add(this.InboxBar(code, all, filter));

        var shown = all.Where(n => n.Matches(filter)).ToList();
        var problem = this.Problem(problems);
        if (shown.Count == 0)
        {
            var none = filter == InboxFilter.All ? this.l.AllCaughtUp : this.l.NothingWithFilter;
            this.Children.Add(TabParts.Message(loading ? this.l.FetchingNotifications : problem ?? none));
            return;
        }

        var grouped = code.InboxGrouped;
        var lines = grouped
            ? shown.GroupBy(n => (n.Provider, n.Host, n.Repo))
                .OrderByDescending(g => g.Max(n => n.Updated))
                .SelectMany(g =>
                {
                    var items = g.ToList();
                    return items.Select(n => new InboxLine(null, [], n)).Prepend(new InboxLine(g.Key.Repo, items, null));
                })
                .ToList()
            : shown.Select(n => new InboxLine(null, [], n)).ToList();
        this.Children.Add(TabParts.List(this, lines, line => line.Notification is { } n ? this.NotificationRow(code, n, mixed, grouped, now) : this.RepoHeading(code, line.Repo ?? "", line.InRepo), ListHeight, first: 9));

        var unread = shown.Count(n => n.Unread);
        var footer = unread > 0 ? this.l.UnreadOfFormat(unread, shown.Count) : this.l.NoneUnreadFormat(shown.Count);
        this.Children.Add(Ui.Label(problem ?? footer, 11, color: problem != null ? Ui.Orange : Ui.Tertiary));
    }

    /// <summary>The filter chips, each with its count, then grouping and Mark all read.</summary>
    View InboxBar(CodeService code, IReadOnlyList<CodeNotification> all, InboxFilter selected)
    {
        var strip = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var (filter, name) in new[]
        {
            (InboxFilter.All, this.l.FilterAll),
            (InboxFilter.Unread, this.l.FilterUnread),
            (InboxFilter.ReviewRequested, this.l.FilterReviews),
            (InboxFilter.Mentioned, this.l.FilterMentions),
            (InboxFilter.Assigned, this.l.FilterAssigned),
            (InboxFilter.Participating, this.l.FilterParticipating)
        })
        {
            var f = filter;
            var count = CodeService.Count(all, f);
            var text = f == InboxFilter.All || count == 0 ? name : $"{name} {count}";
            strip.Children.Add(Ui.Chip(text, () => code.SetInboxFilter(f), f == selected, Unread));
        }

        var grouped = code.InboxGrouped;
        var unread = all.Where(n => n.Matches(selected) && n.Unread && CodeService.KeepsRead(n.Provider)).ToList();
        var right = new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton(grouped ? "folder" : "list.bullet", () => code.SetInboxGrouped(!grouped), 12, Ui.Secondary, grouped ? this.l.GroupedHint : this.l.ListedHint, Ui.Raised, new Thickness(7, 5)),
                Ui.SymbolButton("envelope.open.fill", () => code.MarkRead(unread), 12, unread.Count > 0 ? Ui.Secondary : Ui.Tertiary, this.l.MarkAllRead, Ui.Raised, new Thickness(7, 5))
            }
        };

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = strip }.At(column: 0),
                right.At(column: 1)
            }
        };
    }

    /// <summary>A repository's heading, with a check to be done with everything listed under it.</summary>
    View RepoHeading(CodeService code, string repo, IReadOnlyList<CodeNotification> items)
    {
        var name = Ui.Label(repo.Length > 0 ? repo : this.l.Elsewhere, 11, bold: true, color: Ui.Secondary);
        name.VerticalOptions = LayoutOptions.Center;
        var count = Ui.Label(items.Count.ToString(), 10, color: Ui.Tertiary);
        count.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            Padding = new Thickness(8, 6, 4, 0),
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                name.At(column: 0),
                count.At(column: 1),
                Ui.SymbolButton("checkmark", () => code.MarkDone(items), 10, Ui.Tertiary, this.l.MarkAllInRepoDoneFormat(items.Count, repo), padding: new Thickness(5)).At(column: 2)
            }
        };
    }

    /// <summary>
    /// A notification: an unread dot, what it's about, and why it's here. The click opens it; Mark read and
    /// Done sit beside it rather than inside, so a click on them never also opens it.
    /// </summary>
    View NotificationRow(CodeService code, CodeNotification n, bool mixed, bool grouped, DateTimeOffset now)
    {
        var (symbol, color) = Subject(n);

        var meta = new HorizontalStackLayout { Spacing = 6 };
        if (mixed)
            meta.Children.Add(Ui.Label(CodeSources.Name(n.Provider), 10, bold: true, color: Ui.Purple));
        var where = grouped ? n.Number : n.Number != null ? $"{n.Repo} {n.Number}" : n.Repo;
        if (where is { Length: > 0 })
            meta.Children.Add(Ui.Label(where, 10, bold: true, color: Ui.Secondary));
        meta.Children.Add(Ui.Label(TabParts.Age(now - n.Updated), 10, color: Ui.Tertiary));
        if (this.Reason(n.Reason) is { } reason)
            meta.Children.Add(Pill(reason, n.Reason == NotificationReason.ReviewRequested ? Running : n.Reason is NotificationReason.Mentioned or NotificationReason.TeamMentioned ? Unread : Ui.Secondary));

        var title = TabParts.Wrapped(Ui.Label(n.Title, 13, bold: n.Unread, color: n.Unread ? Ui.Text : Ui.Secondary), 2);
        var body = new VerticalStackLayout { Spacing = 3, Children = { meta, title } };
        var row = TabParts.Row(Lead(symbol, color, body), () => code.Open(n, link => TabParts.Open(this.launcher, link)), n.Unread ? this.l.UnreadDescriptionFormat(n.Title, n.Repo) : this.l.NotificationDescriptionFormat(n.Title, n.Repo));

        var dot = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            BackgroundColor = n.Unread ? Unread : Colors.Transparent,
            WidthRequest = 6,
            HeightRequest = 6,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 13, 0, 0)
        };

        var actions = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
        if (n.Unread && CodeService.KeepsRead(n.Provider))
            actions.Children.Add(Ui.SymbolButton("envelope.open.fill", () => code.MarkRead([n]), 10, Ui.Tertiary, this.l.MarkRead, padding: new Thickness(5)));
        actions.Children.Add(Ui.SymbolButton("checkmark", () => code.MarkDone([n]), 10, Ui.Tertiary, this.l.Done, padding: new Thickness(5)));

        return new Grid
        {
            ColumnSpacing = 2,
            ColumnDefinitions = [new ColumnDefinition(6), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { dot.At(column: 0), row.At(column: 1), actions.At(column: 2) }
        };
    }

    static (string Symbol, Color Color) Subject(CodeNotification n) => n.Subject switch
    {
        NotificationSubject.Issue => ("smallcircle.filled.circle", Open),
        NotificationSubject.PullRequest => ("arrow.triangle.pull", Open),
        NotificationSubject.Release => ("tag", Ui.Teal),
        NotificationSubject.Discussion => ("bubble.left.and.bubble.right.fill", Merged),
        NotificationSubject.Commit => ("circle", Ui.Secondary),
        NotificationSubject.Build => ("gearshape.fill", n.Reason == NotificationReason.CiActivity ? Failed : Ui.Secondary),
        NotificationSubject.Alert => ("exclamationmark.shield.fill", Ui.Orange),
        _ => ("bell.fill", Ui.Secondary)
    };

    /// <summary>The reason as GitHub words it on its notifications page; none where the server doesn't say.</summary>
    string? Reason(NotificationReason reason) => reason switch
    {
        NotificationReason.ReviewRequested => this.l.ReasonReviewRequested,
        NotificationReason.Mentioned => this.l.ReasonMention,
        NotificationReason.TeamMentioned => this.l.ReasonTeamMention,
        NotificationReason.Assigned => this.l.ReasonAssigned,
        NotificationReason.Author => this.l.ReasonAuthor,
        NotificationReason.Comment => this.l.ReasonComment,
        NotificationReason.StateChange => this.l.ReasonStateChange,
        NotificationReason.CiActivity => this.l.ReasonCiActivity,
        NotificationReason.Subscribed => this.l.ReasonSubscribed,
        NotificationReason.Manual => this.l.ReasonManual,
        NotificationReason.Invitation => this.l.ReasonInvitation,
        NotificationReason.SecurityAlert => this.l.ReasonSecurityAlert,
        _ => null
    };

    /// <summary>A small outlined word, for a notification's reason.</summary>
    static View Pill(string text, Color color) => new Border
    {
        StrokeThickness = 1,
        Stroke = color.WithAlpha(0.6f),
        StrokeShape = new RoundRectangle { CornerRadius = 7 },
        Padding = new Thickness(6, 0),
        HeightRequest = 15,
        VerticalOptions = LayoutOptions.Center,
        Content = Ui.Label(text, 9, bold: true, color: color)
    };

    /// <summary>A status symbol at the top left, the rest beside it.</summary>
    static Grid Lead(string symbol, Color color, View body)
    {
        var icon = Ui.Symbol(symbol, 13, color);
        icon.VerticalOptions = LayoutOptions.Start;
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { icon.At(column: 0), body.At(column: 1) }
        };
    }

    string Took(TimeSpan d) => d switch
    {
        { TotalMinutes: < 1 } => this.l.SecondsFormat((int)d.TotalSeconds),
        { TotalHours: < 1 } => this.l.MinutesSecondsFormat((int)d.TotalMinutes, d.Seconds),
        _ => this.l.HoursMinutesFormat((int)d.TotalHours, d.Minutes)
    };

    /// <summary>A label's name on a pill of its own colour, lifted where too dark to read on the notch.</summary>
    static View Label(CodeLabel label)
    {
        var color = Color.FromArgb("#" + label.Color.TrimStart('#'));
        var ink = color.GetLuminosity() < 0.45f ? color.WithLuminosity(0.7f) : color;
        return new Border
        {
            StrokeThickness = 1,
            Stroke = ink.WithAlpha(0.6f),
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            BackgroundColor = color.WithAlpha(0.18f),
            Padding = new Thickness(6, 0),
            HeightRequest = 15,
            VerticalOptions = LayoutOptions.Center,
            Content = Ui.Label(label.Name, 9, bold: true, color: ink)
        };
    }
}
