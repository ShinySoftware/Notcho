using Notcho.Platform;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The display's keys: Night Shift on and off, where the head has it. Ids are saved in deck layouts and key bindings:
/// never renamed.
/// </summary>
sealed class DisplayDeckActions(IEnumerable<INightShift> nightShifts, DisplayDeckActionsLocalized l) : IDeckActionSource
{
    public const string NightShiftId = "display.nightshift";

    readonly INightShift? nightShift = nightShifts.FirstOrDefault(n => n.IsSupported);

    /// <summary>With the other keys that do something on the computer.</summary>
    public int Order => 86;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public IEnumerable<DeckAction> Actions =>
    [
        new DeckAction
        {
            Id = NightShiftId, Name = l.NightShift, Group = l.GroupDisplay, Look = Look("moon", "moon", Orange, stateful: true),
            Available = () => this.nightShift != null,
            Run = (_, _) => Done(() => this.nightShift?.Set(!this.nightShift.IsOn)),
            State = _ => this.nightShift?.IsOn == true ? new DeckActionState(true, Value: l.On) : DeckActionState.Off,
            Describe = _ => l.NightShift
        }
    ];

    public IEnumerable<DeckDialAction> Dials => [];
}
