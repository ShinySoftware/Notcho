using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Code tab: a chip per account across the top and Issues / PRs / Builds beside them, then the open
/// issues, pull requests or CI runs across those accounts - GitHub, GitLab, Azure DevOps and Gitea alike.
/// A click opens it in the browser.
/// </summary>
sealed class CodeTab : VerticalStackLayout
{
    const double ListHeight = 320;
    static readonly Color Open = Color.FromArgb("#3FB950");
    static readonly Color Draft = Color.FromArgb("#8B949E");
    static readonly Color Failed = Color.FromArgb("#F85149");
    static readonly Color Running = Color.FromArgb("#D29922");

    public CodeTab(CodeService code, RemoteImages images, Action openSettings, TimeProvider time)
    {
        this.Spacing = 10;

        var chips = code.Chips;
        if (chips.Count == 0)
        {
            this.Children.Add(TabParts.Empty(
                "chevron.left.forwardslash.chevron.right",
                Ui.Purple,
                "Code",
                "Follow your GitHub, GitLab, Azure DevOps or Gitea accounts for their open issues, pull requests and CI builds.",
                "Add accounts in Settings",
                openSettings));
            return;
        }

        this.Children.Add(TabParts.Header(chips, code.Filter, code.SetFilter, openSettings, Views(code)));

        var now = time.GetUtcNow();
        var mixed = code.Mixed;
        IReadOnlyList<string> problems;
        string footer;
        if (code.View == CodeView.Builds)
        {
            var builds = code.Builds(out var loading, out problems);
            if (builds.Count == 0)
            {
                this.Children.Add(TabParts.Message(loading ? "Fetching the latest runs…" : problems.Count > 0 ? String.Join("\n", problems) : "No CI runs yet."));
                return;
            }
            this.Children.Add(TabParts.List(this, builds, b => BuildRow(b.Build, b.Account, mixed, now), ListHeight));
            var failing = builds.Count(b => b.Build.State == BuildState.Failed);
            var running = builds.Count(b => b.Build.State is BuildState.Running or BuildState.Queued);
            footer = $"The {builds.Count} most recent runs" + (running > 0 ? $", {running} going" : "") + (failing > 0 ? $", {failing} failed" : "") + ".";
        }
        else
        {
            var items = code.Items(out var loading, out problems, out var total);
            if (items.Count == 0)
            {
                var none = code.View == CodeView.Issues ? "No open issues. Nice." : "No open pull requests.";
                this.Children.Add(TabParts.Message(loading ? "Fetching…" : problems.Count > 0 ? String.Join("\n", problems) : none));
                return;
            }
            this.Children.Add(TabParts.List(this, items, i => ItemRow(i.Item, i.Account, images, mixed, now), ListHeight));
            footer = total > items.Count ? $"The {items.Count} most recently updated of {total} open." : $"{total} open.";
        }

        var problem = problems.Count > 0 ? problems[0] + (problems.Count > 1 ? $" (and {problems.Count - 1} more)" : "") : null;
        this.Children.Add(Ui.Label(problem ?? footer, 11, color: problem != null ? Ui.Orange : Ui.Tertiary));
    }

    static View Views(CodeService code)
    {
        var row = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        foreach (var (view, name) in new[] { (CodeView.Issues, "Issues"), (CodeView.PullRequests, "PRs"), (CodeView.Builds, "Builds") })
        {
            var v = view;
            row.Children.Add(Ui.Chip(name, () => code.SetView(v), code.View == v, Ui.Purple));
        }
        return row;
    }

    static View ItemRow(CodeItem item, CodeAccount account, RemoteImages images, bool mixed, DateTimeOffset now)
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
            meta.Children.Add(Ui.Label("Draft", 10, bold: true, color: Draft));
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
        var kind = item.IsPullRequest ? "Pull request" : "Issue";
        return TabParts.Row(Lead(symbol, color, body), () => TabParts.Open(item.Link), $"{kind} {item.Number} in {item.Repo}: {item.Title}. Opens in the browser.");
    }

    static View BuildRow(CodeBuild build, CodeAccount account, bool mixed, DateTimeOffset now)
    {
        var (symbol, color, word) = build.State switch
        {
            BuildState.Succeeded => ("checkmark.circle.fill", Open, "Succeeded"),
            BuildState.Failed => ("xmark.circle.fill", Failed, "Failed"),
            BuildState.Running => ("arrow.triangle.2.circlepath", Running, "Running"),
            BuildState.Queued => ("clock", Running, "Queued"),
            BuildState.Cancelled => ("minus.circle", Draft, "Cancelled"),
            _ => ("questionmark.circle", Draft, "Unknown")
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
            details.Add(Took(duration));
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
        return TabParts.Row(Lead(symbol, color, body), () => TabParts.Open(build.Link), $"{build.Name} in {build.Repo}: {word}. Opens in the browser.");
    }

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

    static string Took(TimeSpan d) => d switch
    {
        { TotalMinutes: < 1 } => $"{(int)d.TotalSeconds}s",
        { TotalHours: < 1 } => $"{(int)d.TotalMinutes}m {d.Seconds}s",
        _ => $"{(int)d.TotalHours}h {d.Minutes}m"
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
