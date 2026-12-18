using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// What the Get started tab and the setup window both draw: a goal's look, words and card, and a step's row with its
/// Do it and Show me. One place, so the two never say a goal or a step differently.
/// </summary>
static class GuideViews
{
    /// <summary>A label that wraps over as many lines as its text needs (<see cref="Ui.Label"/> keeps to one).</summary>
    public static Label Wrapped(string text, double size, bool bold = false, Color? color = null)
    {
        var label = Ui.Label(text, size, bold: bold, color: color);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = -1;
        return label;
    }

    public static (string Symbol, Color Tint) Look(string goal) => goal switch
    {
        GuideGoals.Files => ("tray.and.arrow.down.fill", Ui.Teal),
        GuideGoals.Assistant => ("sparkles", Ui.Purple),
        GuideGoals.Dictation => ("mic.fill", Ui.Red),
        GuideGoals.Present => ("play.rectangle.fill", Ui.Orange),
        GuideGoals.Phone => ("iphone", Ui.Blue),
        GuideGoals.Tidy => ("externaldrive.fill", Ui.Green),
        GuideGoals.Computers => ("laptopcomputer", Ui.Indigo),
        _ => ("cursorarrow", Ui.Indigo)
    };

    public static string Title(GuideTabLocalized l, string goal) => goal switch
    {
        GuideGoals.Files => l.GoalFiles,
        GuideGoals.Assistant => l.GoalAssistant,
        GuideGoals.Dictation => l.GoalDictation,
        GuideGoals.Present => l.GoalPresent,
        GuideGoals.Phone => l.GoalPhone,
        GuideGoals.Tidy => l.GoalTidy,
        GuideGoals.Computers => l.GoalComputers,
        _ => l.GoalBasics
    };

    public static string Detail(GuideTabLocalized l, string goal) => goal switch
    {
        GuideGoals.Files => l.GoalFilesDetail,
        GuideGoals.Assistant => l.GoalAssistantDetail,
        GuideGoals.Dictation => l.GoalDictationDetail,
        GuideGoals.Present => l.GoalPresentDetail,
        GuideGoals.Phone => l.GoalPhoneDetail,
        GuideGoals.Tidy => l.GoalTidyDetail,
        GuideGoals.Computers => l.GoalComputersDetail,
        _ => ""
    };

    /// <summary>A goal to tick or untick, in <paramref name="ticked"/>, changed in place so nothing else is built again.</summary>
    public static View GoalCard(GuideTabLocalized l, string goal, ISet<string> ticked, bool isNew = false)
    {
        var (symbol, tint) = Look(goal);
        var title = Ui.Label(Title(l, goal), 13, bold: true);
        var heading = new HorizontalStackLayout { Spacing = 6, Children = { title.CenteredVertically() } };
        if (isNew)
            heading.Children.Add(new Border
            {
                StrokeThickness = 0,
                BackgroundColor = tint,
                Padding = new Thickness(6, 1),
                StrokeShape = new RoundRectangle { CornerRadius = 6 },
                Content = Ui.Label(l.New, 9, bold: true, color: Colors.White)
            }.CenteredVertically());
        var detail = Wrapped(Detail(l, goal), 11, color: Ui.Secondary);
        var on = ticked.Contains(goal);
        var check = Ui.Symbol(on ? "checkmark.circle.fill" : "circle", 18, on ? tint : Ui.Tertiary);
        check.VerticalOptions = LayoutOptions.Center;
        var card = new Border
        {
            StrokeThickness = 1.5,
            Stroke = on ? tint : Colors.Transparent,
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(12),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            AutomationId = $"Guide goal {goal}",
            Content = new Grid
            {
                ColumnSpacing = 10,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children =
                {
                    Ui.Symbol(symbol, 22, tint).CenteredVertically().At(column: 0),
                    new VerticalStackLayout { Spacing = 2, Children = { heading, detail } }.At(column: 1),
                    check.At(column: 2)
                }
            }
        };
        SemanticProperties.SetDescription(card, Title(l, goal));
        return card.Pressable(() =>
        {
            var now = !ticked.Contains(goal);
            if (now)
                ticked.Add(goal);
            else
                ticked.Remove(goal);
            card.Stroke = now ? tint : Colors.Transparent;
            check.SetSymbol(now ? "checkmark.circle.fill" : "circle", 18, now ? tint : Ui.Tertiary);
        });
    }

    /// <summary>Goal cards two to a row.</summary>
    public static Grid GoalGrid(GuideTabLocalized l, IReadOnlyList<string> goals, ISet<string> ticked, IReadOnlyCollection<string>? isNew = null)
    {
        var grid = new Grid
        {
            ColumnSpacing = 10,
            RowSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)]
        };
        for (var row = 0; row < (goals.Count + 1) / 2; row++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < goals.Count; i++)
            grid.Children.Add(GoalCard(l, goals[i], ticked, isNew?.Contains(goals[i]) == true).At(row: i / 2, column: i % 2));
        return grid;
    }

    /// <summary>One step: done or not (a setup step undone in orange), what to do and why, and its buttons while undone.</summary>
    public static View Row(GuideService guide, GuideTabLocalized l, GuideStepState state)
    {
        var step = state.Step;
        var services = guide.Services;
        var (mark, markTint) = state.Done
            ? ("checkmark.circle.fill", Ui.Green)
            : step.Kind == GuideStepKind.Setup ? ("exclamationmark.triangle.fill", Ui.Orange) : ("circle", Ui.Tertiary);
        var icon = Ui.Symbol(mark, 16, markTint);
        icon.VerticalOptions = LayoutOptions.Start;
        icon.Margin = new Thickness(0, 1, 0, 0);

        var words = new VerticalStackLayout { Spacing = 2, Children = { Wrapped(step.Title(services), 13, bold: !state.Done, color: state.Done ? Ui.Secondary : Ui.Text) } };
        if (!state.Done && step.Detail(services) is { Length: > 0 } detail)
            words.Children.Add(Wrapped(detail, 11, color: Ui.Secondary));

        var grid = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), words.At(column: 1) }
        };
        if (!state.Done)
        {
            var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
            if (step.TourId != null)
                buttons.Children.Add(Ui.Chip(l.ShowMe, () => _ = guide.ShowMeAsync(step), id: $"Guide show {step.Id}"));
            if (step.DoIt != null && step.DoItLabel is { } label)
                buttons.Children.Add(Ui.Chip(label(services), () => _ = guide.DoAsync(step), selected: true, tint: step.Kind == GuideStepKind.Setup ? Ui.Orange : Ui.Blue, id: $"Guide do {step.Id}"));
            grid.Children.Add(buttons.At(column: 2));
        }
        return new Border
        {
            StrokeThickness = 0,
            BackgroundColor = state.Done ? Colors.Transparent : Ui.Raised,
            Padding = new Thickness(10, 8),
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = grid
        };
    }

    /// <summary>A thin progress bar.</summary>
    public static View Bar(double fraction)
    {
        var fill = new BoxView { Color = Ui.Green, HorizontalOptions = LayoutOptions.Start, CornerRadius = 2, HeightRequest = 4 };
        var track = new Grid { HeightRequest = 4, Children = { new BoxView { Color = Ui.Separator, CornerRadius = 2 }, fill } };
        track.SizeChanged += (_, _) => fill.WidthRequest = track.Width * Math.Clamp(fraction, 0, 1);
        return track;
    }
}
