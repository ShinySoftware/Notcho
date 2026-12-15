using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using Shiny.Glint.Client;
using Shiny.Maui.Controls.Cells;
using static Notcho.Chips.SettingsKit;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Feedback: a message to Shiny Software (with a name and email if given, kept for the next), sent to Glint
/// with Notcho's version and the computer's system. Crash and error reports are always sent, and the footer says so. Under
/// it, Share usage data: which features are used (<see cref="Usage"/>), sent while it's on. Opened from Settings ▸ General ▸
/// About too.
/// </summary>
sealed class FeedbackPage(FeedbackSettings settings, GlintClient glint, FeedbackPageLocalized l) : ChipSettingsPage
{
    /// <summary>The page's id, which Settings ▸ General ▸ About opens by.</summary>
    public const string PageId = "Feedback";

    /// <summary>What's typed, kept while the page is built again (a switch flipped) and cleared once it's sent.</summary>
    static string draft = "";

    public override string Id => PageId;
    public override string Title => l.Feedback;
    public override string Keywords => l.SettingsKeywords;
    public override string? Description => l.Description;
    public override string? Symbol => "bubble.left.and.bubble.right.fill";

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.MessageSection());
        if (glint.IsConfigured)
            sections.Add(this.UsageSection());
    }

    /// <summary>The switch for usage data: acts at once, as the client asks it before each thing it sends.</summary>
    TableSection UsageSection()
    {
        var section = Section(l.UsageData, l.UsageDataFooter);
        section.Cells.Add(Switch(l.ShareUsage, "chart.bar.fill", Ui.Blue, settings.FeedbackShareUsage, on => settings.FeedbackShareUsage = on));
        return section;
    }

    TableSection MessageSection()
    {
        var section = Section(l.SendFeedback, l.SendFeedbackFooter);
        if (!glint.IsConfigured)
        {
            section.Cells.Add(new LabelCell { Title = l.NotSetUp, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange), IsSelectable = false });
            return section;
        }

        var editor = new Editor
        {
            Text = draft,
            Placeholder = l.MessagePlaceholder,
            HeightRequest = 130,
            FontSize = 13,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        editor.TextChanged += (_, e) => draft = e.NewTextValue ?? "";
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(12, 8), Children = { Ui.Label(l.Message, 14), editor } }
        });

        // Kept for next time once the message is sent, never as they're typed: Send is this form's save.
        var name = new EntryCell { Title = l.Name, ValueText = settings.FeedbackName, Placeholder = l.Optional };
        var email = new EntryCell { Title = l.Email, ValueText = settings.FeedbackEmail, Placeholder = l.EmailPlaceholder };
        section.Cells.Add(name);
        section.Cells.Add(email);

        var status = new LabelCell { Title = "", IsSelectable = false, IsVisible = false };
        var send = Button(l.Send, () => { });
        send.Command = new Command(async () =>
        {
            var message = (editor.Text ?? "").Trim();
            if (message.Length == 0)
            {
                Show(status, l.WriteFirst, Ui.Orange);
                return;
            }
            send.IsEnabled = false;
            Show(status, l.Sending, Ui.Secondary);
            var problem = await glint.SendFeedbackAsync(message, name.ValueText, email.ValueText);
            send.IsEnabled = true;
            if (problem != null)
            {
                Show(status, l.FailedFormat(problem), Ui.Red);
                return;
            }
            settings.FeedbackName = (name.ValueText ?? "").Trim();
            settings.FeedbackEmail = (email.ValueText ?? "").Trim();
            draft = "";
            editor.Text = "";
            Show(status, l.Sent, Ui.Green);
        });
        section.Cells.Add(send);
        section.Cells.Add(status);
        return section;
    }

    static void Show(LabelCell status, string text, Color color)
    {
        status.Title = text;
        status.TitleColor = color;
        status.IsVisible = true;
    }
}
