using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The setup window: Notcho asks what it's for and sets up just that, a page per goal, rather than showing its parts.
/// The first time it offers to restore a backup instead; after an update with something new (a step marked
/// <see cref="GuideStepBuilder.New"/>) it opens on what's new. Each goal's page does its setup steps there and then (a
/// permission, a key, an account, a phone), ticking each as Notcho sees it done, and lists what to try once set up;
/// those stay on the Get started tab afterwards. Nothing here is required: every page can be left.
/// </summary>
sealed class SetupPage : ContentPage
{
    enum Stage { Welcome, Restore, WhatsNew, Goals, Goal, Done }

    /// <summary>How often a goal's page looks again at what's set up (a permission given in System Settings).</summary>
    static readonly TimeSpan Recheck = TimeSpan.FromSeconds(1.5);

    readonly GuideService guide;
    readonly SettingsBackup backup;
    readonly IFileDialogs? dialogs;
    readonly GuideTabLocalized gl;
    readonly SetupPageLocalized l;
    readonly Notcho.SettingsPageLocalized sl;
    readonly Action close;
    readonly ContentView body = new();
    readonly Grid footer = new() { ColumnSpacing = 10, Padding = new Thickness(28, 14) };
    readonly HashSet<string> ticked = [];
    IDispatcherTimer? timer;

    Stage stage;
    SetupMode mode;
    List<string> goals = [];
    int index;
    /// <summary>The page last said to usage, so a goal's page shown again isn't counted again.</summary>
    string? shownScreen;
    string? password;
    string? restoreStatus;
    bool restored;

    public SetupPage(GuideService guide, SettingsBackup backup, IEnumerable<IFileDialogs> dialogs, GuideTabLocalized gl, SetupPageLocalized l, Notcho.SettingsPageLocalized sl, Action close)
    {
        this.guide = guide;
        this.backup = backup;
        this.dialogs = dialogs.FirstOrDefault();
        this.gl = gl;
        this.l = l;
        this.sl = sl;
        this.close = close;
        this.Title = l.WindowTitle;
        this.BackgroundColor = Ui.Surface;
        this.Content = new Grid
        {
            RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
            Children =
            {
                new ScrollView { Content = this.body, Padding = new Thickness(28, 24, 28, 8) }.At(row: 0),
                new BoxView { Color = Ui.Separator, HeightRequest = 1, VerticalOptions = LayoutOptions.Start }.At(row: 1),
                this.footer.At(row: 1)
            }
        };
    }

    /// <summary>Starts over at <paramref name="at"/>: the window is one, opened again where it's next asked for.</summary>
    public void Start(SetupMode at)
    {
        this.mode = at;
        this.restored = false;
        this.restoreStatus = null;
        this.index = 0;
        this.ticked.Clear();
        switch (at)
        {
            case SetupMode.WhatsNew:
                this.goals = this.guide.NewGoals(this.guide.SetupSince).ToList();
                this.ticked.UnionWith(this.goals);
                this.Show(Stage.WhatsNew);
                break;
            case SetupMode.Goals:
                this.ticked.UnionWith(this.guide.Goals ?? []);
                this.Show(Stage.Goals);
                break;
            default:
                this.Show(Stage.Welcome);
                break;
        }
    }

    /// <summary>Straight to <paramref name="picked"/>'s pages, picking them (DevFlow's way in, for checking a goal's page).</summary>
    public void StartOn(IReadOnlyList<string> picked)
    {
        this.mode = SetupMode.Goals;
        this.BeginGoals(picked.ToList(), add: false);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        this.guide.Changed += this.OnGuideChanged;
        this.timer = this.Dispatcher.CreateTimer();
        this.timer.Interval = Recheck;
        this.timer.Tick += (_, _) =>
        {
            if (this.stage == Stage.Goal)
                this.guide.Recheck();
        };
        this.timer.Start();
    }

    protected override void OnDisappearing()
    {
        this.guide.Changed -= this.OnGuideChanged;
        this.timer?.Stop();
        this.timer = null;
        base.OnDisappearing();
    }

    void OnGuideChanged(object? sender, EventArgs e)
    {
        if (this.stage == Stage.Goal)
            this.Show(Stage.Goal);
    }

    void Show(Stage next)
    {
        this.stage = next;
        // For usage, once per page: a goal's page is shown again as its steps are rechecked.
        var screen = next == Stage.Goal ? $"setup/goal/{this.goals[this.index]}" : $"setup/{next.ToString().ToLowerInvariant()}";
        if (screen != this.shownScreen)
        {
            this.shownScreen = screen;
            Usage.Screen(screen);
        }
        this.footer.Children.Clear();
        this.footer.ColumnDefinitions.Clear();
        this.body.Content = next switch
        {
            Stage.Restore => this.RestoreView(),
            Stage.WhatsNew => this.WhatsNewView(),
            Stage.Goals => this.GoalsView(),
            Stage.Goal => this.GoalView(),
            Stage.Done => this.DoneView(),
            _ => this.WelcomeView()
        };
    }

    // ── pages ────────────────────────────────────────────────────────────────────

    View WelcomeView()
    {
        this.Footer(this.Button(this.l.Skip, this.Skip, id: "Setup skip"));
        return new VerticalStackLayout
        {
            Spacing = 14,
            Children =
            {
                Hero("sparkles", 34, Ui.Purple),
                Ui.Label(this.l.WelcomeTitle, 24, bold: true),
                GuideViews.Wrapped(this.l.WelcomeDetail, 13, color: Ui.Secondary),
                this.Choice("checklist", Ui.Blue, this.l.SetUpFresh, this.l.SetUpFreshDetail, () =>
                {
                    this.ticked.UnionWith(this.guide.Goals ?? []);
                    this.Show(Stage.Goals);
                }, "Setup fresh"),
                this.Choice("clock.arrow.circlepath", Ui.Green, this.l.RestoreTitle, this.l.RestoreDetail, () => this.Show(Stage.Restore), "Setup restore"),
                GuideViews.Wrapped(this.l.UsageNote, 11, color: Ui.Secondary)
            }
        };
    }

    View RestoreView()
    {
        this.Footer(this.Button(this.l.Back, () => this.Show(Stage.Welcome), id: "Setup back"));
        var entry = new Entry { IsPassword = true, Text = this.password, Placeholder = this.sl.BackupPasswordPlaceholder, FontSize = 13 };
        entry.TextChanged += (_, e) => this.password = e.NewTextValue;
        var stack = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Hero("clock.arrow.circlepath", 30, Ui.Green),
                Ui.Label(this.l.RestoreTitle, 22, bold: true),
                GuideViews.Wrapped(this.l.RestoreDetail, 13, color: Ui.Secondary),
                Ui.Label(this.sl.BackupPassword, 13, bold: true),
                entry,
                GuideViews.Wrapped(this.sl.BackupPasswordNote, 11, color: Ui.Secondary)
            }
        };
        var choose = this.Button(this.l.ChooseBackup, () => _ = this.RestoreAsync(), primary: true, id: "Setup choose backup");
        choose.HorizontalOptions = LayoutOptions.Start;
        choose.IsEnabled = this.dialogs != null;
        stack.Children.Add(choose);
        if (this.restoreStatus != null)
            stack.Children.Add(GuideViews.Wrapped(this.restoreStatus, 12, color: Ui.Orange));
        return stack;
    }

    async Task RestoreAsync()
    {
        if (this.dialogs == null)
            return;
        var path = await this.dialogs.OpenAsync(this.sl.RestoreDialogTitle);
        if (path == null)
            return;
        var result = await CoreSettingsPage.RestoreAsync(this.backup, path, this.password, this.sl);
        this.restoreStatus = result.Text;
        this.restored = result.Restored;
        if (result.Restored)
        {
            this.password = null;
            // Someone bringing their settings knows what they use Notcho for: Get started keeps to the basics until asked.
            if (this.guide.Goals == null)
                this.guide.Pick([]);
        }
        this.Show(result.Restored ? Stage.Done : Stage.Restore);
    }

    View WhatsNewView()
    {
        this.Footer(
            this.Button(this.l.NotNow, this.close, id: "Setup not now"),
            this.Button(this.l.SetThemUp, () => this.BeginGoals(this.goals.Where(this.ticked.Contains).ToList(), add: true), primary: true, id: "Setup set them up"));
        return new VerticalStackLayout
        {
            Spacing = 14,
            Children =
            {
                Hero("sparkles", 34, Ui.Purple),
                Ui.Label(this.l.WhatsNewTitleFormat(this.guide.Version), 24, bold: true),
                GuideViews.Wrapped(this.l.WhatsNewDetail, 13, color: Ui.Secondary),
                GuideViews.GoalGrid(this.gl, this.goals, this.ticked, this.goals)
            }
        };
    }

    View GoalsView()
    {
        var pickable = this.guide.PickableGoals;
        var back = this.mode == SetupMode.Welcome
            ? this.Button(this.l.Back, () => this.Show(Stage.Welcome), id: "Setup back")
            : this.Button(this.l.Cancel, this.close, id: "Setup cancel");
        this.Footer(back, this.Button(this.l.Continue, () => this.BeginGoals(pickable.Where(this.ticked.Contains).ToList(), add: false), primary: true, id: "Setup continue"));
        var isNew = this.guide.NewGoals(this.guide.SetupSince);
        return new VerticalStackLayout
        {
            Spacing = 14,
            Children =
            {
                Ui.Label(this.gl.PickTitle, 22, bold: true),
                GuideViews.Wrapped(this.l.PickDetail, 13, color: Ui.Secondary),
                GuideViews.GoalGrid(this.gl, pickable, this.ticked, isNew)
            }
        };
    }

    void BeginGoals(List<string> picked, bool add)
    {
        if (add)
            this.guide.AddGoals(picked);
        else
            this.guide.Pick(picked);
        this.goals = picked;
        this.index = 0;
        this.Show(picked.Count == 0 ? Stage.Done : Stage.Goal);
    }

    /// <summary>One goal: its setup steps to do now, then what to try once it's set up.</summary>
    View GoalView()
    {
        var goal = this.goals[this.index];
        var last = this.index == this.goals.Count - 1;
        this.Footer(
            this.Button(this.l.Back, () =>
            {
                if (this.index == 0)
                {
                    this.Show(this.mode == SetupMode.WhatsNew ? Stage.WhatsNew : Stage.Goals);
                    return;
                }
                this.index--;
                this.Show(Stage.Goal);
            }, id: "Setup back"),
            this.Button(last ? this.l.Finish : this.l.Next, () =>
            {
                if (last)
                {
                    this.Show(Stage.Done);
                    return;
                }
                this.index++;
                this.Show(Stage.Goal);
            }, primary: true, id: "Setup next"),
            this.Progress());

        var (symbol, tint) = GuideViews.Look(goal);
        var steps = this.guide.Steps.Where(s => s.Step.GoalId == goal).ToList();
        var setup = steps.Where(s => s.Step.Kind == GuideStepKind.Setup).ToList();
        var tries = steps.Where(s => s.Step.Kind == GuideStepKind.Try).ToList();

        var stack = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 12,
                    Children = { Ui.Symbol(symbol, 30, tint).CenteredVertically(), Ui.Label(GuideViews.Title(this.gl, goal), 22, bold: true).CenteredVertically() }
                },
                GuideViews.Wrapped(GuideViews.Detail(this.gl, goal), 13, color: Ui.Secondary)
            }
        };

        stack.Children.Add(this.Caption(this.l.SetUpCaption));
        if (setup.Count == 0)
            stack.Children.Add(this.Note("checkmark.circle.fill", Ui.Green, this.l.NothingToSetUp));
        else if (setup.All(s => s.Done))
            stack.Children.Add(this.Note("checkmark.circle.fill", Ui.Green, this.l.Ready));
        foreach (var step in setup)
            stack.Children.Add(GuideViews.Row(this.guide, this.gl, step));

        if (tries.Count > 0)
        {
            stack.Children.Add(this.Caption(this.l.TryCaption));
            foreach (var step in tries)
                stack.Children.Add(GuideViews.Row(this.guide, this.gl, step));
        }
        return stack;
    }

    View DoneView()
    {
        this.Footer(
            this.Button(this.l.Close, this.close, id: "Setup close"),
            this.Button(this.l.OpenGetStarted, () =>
            {
                this.close();
                this.guide.OpenTab(GuideService.TabId);
            }, primary: true, id: "Setup open guide"));

        var stack = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Hero("checkmark.seal.fill", 34, Ui.Green),
                Ui.Label(this.restored ? this.l.RestoredTitle : this.gl.AllDoneTitle, 24, bold: true)
            }
        };
        if (this.restored && this.restoreStatus != null)
            stack.Children.Add(GuideViews.Wrapped(this.restoreStatus, 13, color: Ui.Secondary));
        stack.Children.Add(GuideViews.Wrapped(this.l.DoneDetail, 13, color: Ui.Secondary));
        var left = this.guide.Steps.Count(s => s.Step.Kind == GuideStepKind.Setup && !s.Done);
        if (left > 0)
            stack.Children.Add(this.Note("exclamationmark.triangle.fill", Ui.Orange, this.l.DoneLeftFormat(left)));
        return stack;
    }

    void Skip()
    {
        this.close();
    }

    // ── parts ────────────────────────────────────────────────────────────────────

    /// <summary>The footer: the first button on the left, the rest on the right, the primary last.</summary>
    void Footer(View left, View? primary = null, View? middle = null)
    {
        this.footer.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        this.footer.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        this.footer.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        this.footer.Children.Add(left.At(column: 0));
        if (middle != null)
        {
            middle.HorizontalOptions = LayoutOptions.Center;
            middle.VerticalOptions = LayoutOptions.Center;
            this.footer.Children.Add(middle.At(column: 1));
        }
        if (primary != null)
            this.footer.Children.Add(primary.At(column: 2));
    }

    /// <summary>Dots for the goals' pages, the current one filled.</summary>
    View Progress()
    {
        var dots = new HorizontalStackLayout { Spacing = 6 };
        for (var i = 0; i < this.goals.Count; i++)
            dots.Children.Add(new BoxView { WidthRequest = 7, HeightRequest = 7, CornerRadius = 3.5, Color = i == this.index ? Ui.Blue : Ui.Separator });
        SemanticProperties.SetDescription(dots, this.l.GoalStepFormat(this.index + 1, this.goals.Count));
        return dots;
    }

    Button Button(string text, Action tapped, bool primary = false, string? id = null)
    {
        var button = new Button
        {
            Text = text,
            FontSize = 13,
            Padding = new Thickness(16, 6),
            CornerRadius = 8,
            BackgroundColor = primary ? Ui.Blue : Ui.Raised,
            TextColor = primary ? Colors.White : Ui.Text,
            VerticalOptions = LayoutOptions.Center,
            HeightRequest = 34,
            AutomationId = id
        };
        button.Clicked += (_, _) => tapped();
        return button;
    }

    /// <summary>A big choice on the welcome page.</summary>
    View Choice(string symbol, Color tint, string title, string detail, Action tapped, string id)
    {
        var card = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(16, 14),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            AutomationId = id,
            Content = new Grid
            {
                ColumnSpacing = 14,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children =
                {
                    Ui.Symbol(symbol, 24, tint).CenteredVertically().At(column: 0),
                    new VerticalStackLayout { Spacing = 2, Children = { Ui.Label(title, 15, bold: true), GuideViews.Wrapped(detail, 12, color: Ui.Secondary) } }.At(column: 1),
                    Ui.Symbol("chevron.right", 14, Ui.Tertiary).CenteredVertically().At(column: 2)
                }
            }
        };
        SemanticProperties.SetDescription(card, title);
        return card.Pressable(tapped);
    }

    /// <summary>A page's big symbol, at the start of the line as its title is.</summary>
    static View Hero(string symbol, double size, Color tint)
    {
        var view = Ui.Symbol(symbol, size, tint);
        view.HorizontalOptions = LayoutOptions.Start;
        return view;
    }

    View Caption(string text)
    {
        var caption = Ui.Caption(text);
        caption.Margin = new Thickness(0, 10, 0, 0);
        return caption;
    }

    View Note(string symbol, Color tint, string text) => new HorizontalStackLayout
    {
        Spacing = 8,
        Children = { Ui.Symbol(symbol, 15, tint).CenteredVertically(), GuideViews.Wrapped(text, 13).CenteredVertically() }
    };
}
