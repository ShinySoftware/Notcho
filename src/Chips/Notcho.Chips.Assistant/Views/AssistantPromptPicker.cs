using Microsoft.Extensions.Logging;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The saved prompts offered over the conversation's message box while it starts with a slash and a name being typed
/// (<see cref="AssistantPromptRules.Matching"/>): a press puts the prompt's text in the box, its placeholders filled in, to
/// be read over and sent. Its slots are made once and shown, hidden and relabelled in place as the box changes, as nothing
/// added to a view on screen is ever drawn on a Mac. Hidden, it takes no room.
/// </summary>
sealed class AssistantPromptPicker : HorizontalStackLayout
{
    readonly AssistantSettings settings;
    readonly ILogger logger;
    readonly IClipboard clipboard;
    readonly List<(Border Slot, Label Name)> slots = [];
    IReadOnlyList<AssistantPrompt> offered = [];
    Editor? box;

    public AssistantPromptPicker(AssistantSettings settings, IClipboard clipboard, ILogger logger, string hint)
    {
        this.settings = settings;
        this.clipboard = clipboard;
        this.logger = logger;
        this.Spacing = 4;
        this.IsVisible = false;
        this.AutomationId = "Assistant prompts";
        SemanticProperties.SetDescription(this, hint);
        for (var i = 0; i < AssistantPromptRules.MostOffered; i++)
        {
            var index = i;
            var name = Ui.Label("", 11, color: Ui.Text);
            name.VerticalOptions = LayoutOptions.Center;
            var slot = new Border
            {
                StrokeThickness = 0,
                BackgroundColor = Ui.Raised,
                Padding = new Thickness(8, 4),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                IsVisible = false,
                Content = new HorizontalStackLayout { Spacing = 4, Children = { Ui.Symbol("text.bubble", 10, Ui.Blue).CenteredVertically(), name } }
            };
            slot.Named("assistant.prompt");
            this.slots.Add((slot, name));
            this.Children.Add(slot.Pressable(() => _ = this.PickAsync(index)));
        }
    }

    /// <summary>Whether it shows a prompt or more, which takes room from the conversation under it.</summary>
    public event EventHandler? ShownChanged;

    /// <summary>Follows the conversation's message box (the AgentView's own, found as it loads).</summary>
    public void Follow(Editor composer)
    {
        if (this.box == composer)
            return;
        if (this.box != null)
            this.box.TextChanged -= this.OnTyped;
        this.box = composer;
        composer.TextChanged += this.OnTyped;
        this.Offer(composer.Text);
    }

    /// <summary>Lets the box go, as the conversation goes.</summary>
    public void Leave()
    {
        if (this.box != null)
            this.box.TextChanged -= this.OnTyped;
        this.box = null;
        this.Offer(null);
    }

    void OnTyped(object? sender, TextChangedEventArgs e) => this.Offer(e.NewTextValue);

    void Offer(string? text)
    {
        this.offered = AssistantPromptRules.Matching(text, this.settings.AssistantPrompts);
        for (var i = 0; i < this.slots.Count; i++)
        {
            var (slot, name) = this.slots[i];
            var shown = i < this.offered.Count;
            slot.IsVisible = shown;
            if (shown)
            {
                name.Text = "/" + this.offered[i].Name;
                ToolTipProperties.SetText(slot, FirstLine(this.offered[i].Text));
            }
        }
        var visible = this.offered.Count > 0;
        if (visible == this.IsVisible)
            return;
        this.IsVisible = visible;
        this.ShownChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The prompt's text in the box, filled in, with the keyboard back in the box to read it over and send it.</summary>
    async Task PickAsync(int index)
    {
        if (index >= this.offered.Count || this.box is not { } composer)
            return;
        var prompt = this.offered[index];
        string? pasted = null;
        if (AssistantPromptRules.NeedsClipboard(prompt.Text))
        {
            try
            {
                pasted = this.clipboard.HasText ? await this.clipboard.GetTextAsync() : null;
            }
            catch (Exception ex)
            {
                this.logger.LogDebug(ex, "The clipboard couldn't be read for a saved prompt");
            }
        }
        composer.Text = AssistantPromptRules.Expand(prompt.Text, new AssistantPromptValues(DateTimeOffset.Now, pasted));
        Usage.Action("assistant.prompt", ("how", "picked"));
        Ui.Platform.TakeKeyboard(composer);
    }

    static string FirstLine(string text)
    {
        var line = text.Split('\n', 2)[0].Trim();
        return line.Length > 120 ? line[..120] + "…" : line;
    }
}
