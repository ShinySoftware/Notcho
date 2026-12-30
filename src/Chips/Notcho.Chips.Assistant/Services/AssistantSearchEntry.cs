using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The search over the Assistant's conversations where the panel can't be typed in (Linux on Wayland itself): typed into the shared
/// quick entry popup (see <see cref="EntryWindow"/>), starting from the search already there; Return searches and closes it.
/// </summary>
[Singleton]
public sealed class AssistantSearchEntry
{
    readonly IQuickEntryService quickEntry;
    readonly AssistantService assistant;
    readonly AssistantSearchEntryLocalized l;

    public AssistantSearchEntry(IQuickEntryService quickEntry, AssistantService assistant, Notcho.Services.AssistantSearchEntryLocalized l)
    {
        this.quickEntry = quickEntry;
        this.assistant = assistant;
        this.l = l;
    }

    View Prompt()
    {
        var prompt = new PromptView
        {
            Placeholder = this.l.Prompt,
            Text = this.assistant.SearchText,
            ShowMicrophone = false,
            ClearOnSubmit = false,
            AccentColor = Ui.Blue,
            SurfaceColor = Ui.Surface,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary
        };
        prompt.Submitted += (_, e) =>
        {
            this.quickEntry.Hide();
            this.assistant.Search(e.Text, now: true);
        };
        return prompt;
    }

    public void Show() => EntryWindow.Show(this.quickEntry, 520, this.Prompt);
}
