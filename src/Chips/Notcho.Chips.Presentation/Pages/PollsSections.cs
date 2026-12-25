using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// The polls' part of Settings ▸ Presentation: how many there are and a button to the poll editor on the Presentation tab,
/// where they're written, given a time limit or a right answer and put in order (see <see cref="PollEditor"/>).
/// </summary>
sealed class PollsSections
{
    readonly PollLibrary polls;
    readonly PollEditor editor;
    readonly PresenterShowService shows;
    readonly PollsSectionsLocalized l;

    public PollsSections(PollLibrary polls, PollEditor editor, PresenterShowService shows, PollsSectionsLocalized l)
    {
        this.polls = polls;
        this.editor = editor;
        this.shows = shows;
        this.l = l;
    }

    /// <summary>The words the search finds Presentation's page by for these.</summary>
    public string Keywords => this.l.Keywords;

    /// <summary>The audience view follows Notcho's own slide show, so its polls are only offered where that runs.</summary>
    public bool IsShown => this.shows.CanPresent;

    public void Build(IList<TableSection> sections)
    {
        var count = this.polls.Polls.Count;
        var section = Section(this.l.PollsTitle, count == 0 ? this.l.NoPolls : this.l.PollsFooter);
        section.Cells.Add(Button(count == 0 ? this.l.NewPoll : this.l.EditPollsFormat(count), () =>
        {
            if (count == 0)
                this.editor.NewInPanel();
            else
                this.editor.ShowInPanel();
        }));
        sections.Add(section);
    }
}
