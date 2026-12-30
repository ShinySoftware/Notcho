using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The search over the Apps list, typed into the shared quick entry popup (see <see cref="EntryWindow"/>), as the panel
/// can't take the keyboard everywhere: it starts from the search already there, and Return searches and closes it.
/// </summary>
[Singleton]
public sealed class UninstallSearchEntry
{
    readonly IQuickEntryService quickEntry;
    readonly UninstallService apps;
    readonly UninstallSearchEntryLocalized l;

    public UninstallSearchEntry(IQuickEntryService quickEntry, UninstallService apps, Notcho.Services.UninstallSearchEntryLocalized l)
    {
        this.quickEntry = quickEntry;
        this.apps = apps;
        this.l = l;
    }

    /// <summary>Opens the popup over the app in front.</summary>
    public void Show() => EntryWindow.Show(this.quickEntry, 520, () =>
    {
        var prompt = new PromptView
        {
            Placeholder = this.l.Prompt,
            Text = this.apps.Search,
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
            this.apps.SetSearch(e.Text);
        };
        return prompt;
    });
}
