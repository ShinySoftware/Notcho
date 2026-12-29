using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The search over the Assistant's conversations, where the panel can be typed in (<see cref="Platform.IPlatformUi.CanTypeInPanel"/>).
/// As Tasks' boxes do, it lets the panel take the keyboard only while the pointer is on it or it's typed in, so a click
/// anywhere else in the panel never takes the keyboard from the app in front, and while it has the keyboard the panel
/// stays open. The tab is built again for each search's results, this box with it, so what's typed is kept in
/// <see cref="AssistantService"/> and the new box takes the keyboard back: typing goes on without a click.
/// </summary>
sealed class AssistantSearchBox : Border
{
    /// <summary>Long enough for the tab built again to put its own box in, which takes the typing over.</summary>
    static readonly TimeSpan LetGoAfter = TimeSpan.FromMilliseconds(200);

    readonly AssistantService assistant;
    readonly Entry entry;
    bool pointerOn;
    bool mayType;

    public AssistantSearchBox(AssistantService assistant, string placeholder)
    {
        this.assistant = assistant;
        this.StrokeThickness = 0;
        this.BackgroundColor = Ui.Raised;
        this.Padding = new Thickness(8, 0);
        this.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 };

        this.entry = new Entry
        {
            AutomationId = "assistant-search",
            Text = assistant.SearchText,
            Placeholder = placeholder,
            FontSize = 12,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Search
        };
        SemanticProperties.SetDescription(this.entry, placeholder);
        this.entry.TextChanged += (_, e) => assistant.Search(e.NewTextValue ?? "");
        this.entry.Completed += (_, _) => assistant.Search(this.entry.Text ?? "", now: true);
        this.entry.Focused += (_, _) =>
        {
            this.Let(true);
            assistant.StartSearchTyping(this, () => this.HasKeyboard);
        };
        this.entry.Unfocused += (_, _) =>
        {
            this.Let(this.pointerOn);
            this.Dispatcher.DispatchDelayed(LetGoAfter, () =>
            {
                if (!this.entry.IsFocused)
                    assistant.StopSearchTyping(this);
            });
        };
        this.entry.Loaded += (_, _) => this.TakeOver();
        this.entry.Unloaded += (_, _) =>
        {
            this.Let(false);
            assistant.StopSearchTyping(this);
        };

        this.Content = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { Ui.Symbol("magnifyingglass", 12, Ui.Secondary).CenteredVertically().At(column: 0), this.entry.At(column: 1) }
        };
        Ui.Platform.TrackHover(this, over =>
        {
            this.pointerOn = over;
            this.Let(over || this.entry.IsFocused);
        });
    }

    /// <summary>In the panel, focused, and allowed the keyboard: typed in now.</summary>
    bool HasKeyboard => this.mayType && this.entry.IsFocused && this.entry.Window != null;

    /// <summary>The box made for a search's results takes the keyboard the box before it had, with the cursor at the end.</summary>
    void TakeOver()
    {
        if (!this.assistant.SearchTakesOver())
            return;
        this.Let(true);
        Ui.Platform.TakeKeyboard(this.entry);
        this.entry.CursorPosition = this.entry.Text?.Length ?? 0;
    }

    void Let(bool may)
    {
        if (may == this.mayType)
            return;
        this.mayType = may;
        Ui.Platform.AllowTyping(this.entry, may, this.entry.Unfocus);
    }
}
