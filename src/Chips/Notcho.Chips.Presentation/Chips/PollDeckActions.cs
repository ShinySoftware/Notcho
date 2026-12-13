using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The audience view's saved polls on deck keys: open one (picked on the key), open the next in order, and its results
/// on the slides. Each turns the audience view on first when it's off, as its code key does. Ids and the poll parameter
/// are saved in deck layouts: never renamed.
/// </summary>
sealed class PollDeckActions : IDeckActionSource
{
    /// <summary>The poll key's parameter, saved in deck layouts: never renamed.</summary>
    public const string PollParameter = "poll";

    /// <summary>How much of a poll's question a key's label takes.</summary>
    const int LabelLength = 18;

    readonly IReadOnlyList<DeckAction> actions;

    public PollDeckActions(PollLibrary polls, AudienceRoom room, IAudienceSwitch audience, PresentationDeckActionsLocalized l)
    {
        polls.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        audience.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);

        async Task On()
        {
            if (!audience.IsRunning)
                await audience.StartAsync();
        }

        this.actions =
        [
            // The poll picked on the key, loaded with no votes and opened; a key with none picked opens the first.
            new DeckAction
            {
                Id = "presentation.poll", Name = l.OpenPoll, Group = l.GroupPresent, Look = Look("chart", "chart", Green, stateful: true),
                Parameters =
                [
                    new DeckParameter(PollParameter, l.Poll, DeckParameterKind.Choice)
                    {
                        Choices = () => polls.Ready.Select(p => new DeckChoice(p.Id, p.Title)).ToList()
                    }
                ],
                Available = () => audience.IsAvailable,
                Run = async (k, _) =>
                {
                    if (PollOf(k, polls) is not { } poll)
                        return;
                    await On();
                    polls.Use(poll.Id, open: true);
                },
                State = k => new DeckActionState(room.Poll is { State: PollState.Open } open && open.SavedId != null && open.SavedId == PollOf(k, polls)?.Id),
                Describe = k => PollOf(k, polls) is { } poll ? Short(poll.Title) : l.Poll
            },
            // The saved poll after the one loaded last, opened; nothing once the last has been.
            new DeckAction
            {
                Id = "presentation.pollnext", Name = l.NextPoll, Group = l.GroupPresent, Look = Look("skip-forward", accent: Green),
                Available = () => audience.IsAvailable,
                Run = async (_, _) =>
                {
                    if (polls.Next == null)
                        return;
                    await On();
                    polls.UseNext(open: true);
                },
                State = _ => new DeckActionState(false, polls.Next is { } next ? Short(next.Title) : l.NoMorePolls),
                Describe = _ => l.NextPoll
            },
            // The results on the slides, closing the poll first if it's still open; again, the slides.
            new DeckAction
            {
                Id = "presentation.pollresults", Name = l.PollResults, Group = l.GroupPresent, Look = Look("chart", "chart", Yellow, stateful: true),
                Available = () => audience.IsAvailable,
                Run = (_, _) => Done(() =>
                {
                    if (room.Poll is { State: PollState.Open } && room.Screen != AudienceScreen.Poll)
                        room.ClosePoll();
                    room.TogglePollOnScreen();
                }),
                State = _ => new DeckActionState(room.Screen == AudienceScreen.Poll),
                Describe = _ => l.Results
            }
        ];
    }

    /// <summary>The ready poll a key opens: its own, or the first for a key with none picked. Null when there's none.</summary>
    public static SavedPoll? PollOf(Deck.DeckKey key, PollLibrary polls)
    {
        var ready = polls.Ready;
        return key.Parameter(PollParameter) is { Length: > 0 } id ? ready.FirstOrDefault(p => p.Id == id) : ready.FirstOrDefault();
    }

    static string Short(string text) => text.Length > LabelLength ? text[..(LabelLength - 1)].TrimEnd() + "…" : text;

    public IEnumerable<DeckDialAction> Dials => [];

    public int Order => 86;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;
}
