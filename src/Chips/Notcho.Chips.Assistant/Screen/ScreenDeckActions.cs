using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Screen;

/// <summary>
/// The deck key that stops the Assistant on the screen, lit while it's looking or acting there. Its id is saved in deck
/// layouts: never renamed.
/// </summary>
sealed class ScreenDeckActions : IDeckActionSource
{
    public const string StopId = "assistant.stop";

    readonly ScreenTask task;
    readonly IReadOnlyList<DeckAction> actions;

    public ScreenDeckActions(ScreenTask task, IEnumerable<IAiToolSource> sources, ScreenToolsLocalized l)
    {
        this.task = task;
        var screen = sources.OfType<ScreenTools>().FirstOrDefault();
        this.actions =
        [
            new DeckAction
            {
                Id = StopId,
                Name = l.DeckStop,
                Group = l.DeckGroup,
                Look = Look(Icon("hand", "x"), accent: Red, stateful: true),
                Available = () => screen?.IsSupported == true,
                Run = (_, _) => Done(() =>
                {
                    Usage.Action("assistant.screen.stop", ("from", "deck"));
                    this.task.Stop();
                }),
                State = _ => new DeckActionState(this.task.IsWorking, null),
                Describe = _ => l.DeckStopAbout
            }
        ];
        task.WorkingChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 95;

    public IEnumerable<DeckAction> Actions => this.actions;

    public event EventHandler? Changed;
}
