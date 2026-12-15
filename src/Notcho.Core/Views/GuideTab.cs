using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Get started: what's left to do with Notcho once the setup window (<see cref="SetupPage"/>) has asked what it's for.
/// Each picked goal's steps, as things to do, each with a Do it that takes the person there (or sets it up) and a check
/// that ticks it once Notcho sees it done; what has to be set up first (a permission, a key, a model) is at the top.
/// Before setup has run it offers to run it. Built again as steps are done (<see cref="GuideService.Changed"/>).
/// </summary>
sealed class GuideTab : VerticalStackLayout
{
    /// <summary>How tall the steps' list is at most before it scrolls (the panel's handle shows more).</summary>
    const double ListHeight = 360;
    const double CaptionHeight = 28;

    readonly GuideService guide;
    readonly GuideTabLocalized l;

    public GuideTab(GuideService guide, GuideTabLocalized l)
    {
        this.guide = guide;
        this.l = l;
        this.Children.Add(guide.Goals == null ? this.NotSetUp() : this.Checklist());
    }

    View NotSetUp()
    {
        var start = Ui.Chip(this.l.RunSetup, () => this.guide.ShowSetup(SetupMode.Welcome), selected: true, tint: Ui.Blue, symbol: "checklist", id: "Guide setup");
        start.HorizontalOptions = LayoutOptions.Start;
        return new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Ui.Label(this.l.PickTitle, 17, bold: true),
                GuideViews.Wrapped(this.l.NotSetUpDetail, 12, color: Ui.Secondary),
                start
            }
        };
    }

    View Checklist()
    {
        var steps = this.guide.Steps;
        var done = steps.Count(s => s.Done);
        var stack = new VerticalStackLayout { Spacing = 8 };

        var change = Ui.Chip(this.l.ChangeGoals, () => this.guide.ShowSetup(SetupMode.Goals), id: "Guide change");
        change.VerticalOptions = LayoutOptions.Center;
        var progress = Ui.Label(this.l.ProgressFormat(done, steps.Count), 12, color: Ui.Secondary);
        progress.VerticalOptions = LayoutOptions.Center;
        stack.Children.Add(new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Label(this.l.ChecklistTitle, 17, bold: true).At(column: 0), progress.At(column: 1), change.At(column: 2) }
        });
        stack.Children.Add(GuideViews.Bar(steps.Count == 0 ? 1 : (double)done / steps.Count));

        if (this.guide.AllDone)
            stack.Children.Add(this.AllDone());

        // The steps scroll under the progress, which stays in view.
        var list = new VerticalStackLayout { Spacing = 6 };
        var tall = 0.0;

        // What blocks the rest, first: a feature that silently does nothing is worse than no feature.
        var blocked = steps.Where(s => s.Step.Kind == GuideStepKind.Setup && !s.Done).ToList();
        if (blocked.Count > 0)
        {
            list.Children.Add(Ui.Caption(this.l.FixFirst, Ui.Orange));
            tall += CaptionHeight;
            foreach (var step in blocked)
            {
                list.Children.Add(GuideViews.Row(this.guide, this.l, step));
                tall += RowHeight(step);
            }
        }

        var rest = steps.Where(s => !blocked.Contains(s)).ToList();
        foreach (var goal in rest.Select(s => s.Step.GoalId).Distinct())
        {
            var (symbol, tint) = GuideViews.Look(goal);
            list.Children.Add(new HorizontalStackLayout
            {
                Spacing = 6,
                Margin = new Thickness(0, 6, 0, 0),
                Children = { Ui.Symbol(symbol, 12, tint).CenteredVertically(), Ui.Caption(GuideViews.Title(this.l, goal).ToUpperInvariant()).CenteredVertically() }
            });
            tall += CaptionHeight;
            foreach (var step in rest.Where(s => s.Step.GoalId == goal).OrderBy(s => s.Done))
            {
                list.Children.Add(GuideViews.Row(this.guide, this.l, step));
                tall += RowHeight(step);
            }
        }
        stack.Children.Add(GrowingList.Attach(this, list, Math.Min(tall, ListHeight)));
        return stack;
    }

    /// <summary>About how tall a step's row is, to size the list before it's laid out: one still to do has its detail.</summary>
    static double RowHeight(GuideStepState step) => step.Done ? 38 : 72;

    View AllDone()
    {
        var buttons = new HorizontalStackLayout { Spacing = 8 };
        if (this.guide.IsOnStrip)
            buttons.Children.Add(Ui.Chip(this.l.LeaveStrip, this.guide.LeaveStrip, symbol: "star", id: "Guide leave strip"));
        buttons.Children.Add(Ui.Chip(this.l.PickMore, () => this.guide.ShowSetup(SetupMode.Goals), id: "Guide pick more"));
        return Ui.Card(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol("checkmark.seal.fill", 18, Ui.Green).CenteredVertically(), Ui.Label(this.l.AllDoneTitle, 15, bold: true).CenteredVertically() } },
                GuideViews.Wrapped(this.l.AllDoneDetail, 12, color: Ui.Secondary),
                buttons
            }
        }, new Thickness(12));
    }
}
