using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>AirPlay's keys, on the latest device to start mirroring. Ids are saved in deck layouts: never renamed.</summary>
sealed class AirPlayDeckActions : IDeckActionSource
{
    readonly AirPlayService receiver;
    readonly AirPlayDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public AirPlayDeckActions(AirPlayService receiver, AirPlayDeckActionsLocalized l)
    {
        this.receiver = receiver;
        this.l = l;
        this.actions = this.Build().ToList();
        receiver.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 70;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = "airplay.screenshot", Name = this.l.AirPlayScreenshot, Group = this.l.GroupAirPlay, Look = Look("camera"),
            Available = () => this.receiver.IsAvailable,
            Run = async (_, _) =>
            {
                if (this.receiver.Latest is { } device)
                    await this.receiver.ScreenshotAsync(device);
            },
            Describe = _ => this.l.Screenshot
        };
        yield return new DeckAction
        {
            Id = "airplay.record", Name = this.l.AirPlayRecord, Group = this.l.GroupAirPlay, Look = Look("video", "record", Red, stateful: true),
            Available = () => this.receiver.IsAvailable && this.receiver.CanRecord,
            Run = async (_, _) =>
            {
                if (this.receiver.Latest is { } device)
                    await this.receiver.ToggleRecordingAsync(device);
            },
            State = _ => new DeckActionState(this.receiver.Latest?.IsRecording == true),
            Describe = _ => this.l.Record
        };
        yield return new DeckAction
        {
            Id = "airplay.ontop", Name = this.l.AirPlayOnTop, Group = this.l.GroupAirPlay, Look = Look("pin", "pin", Blue, stateful: true),
            Available = () => this.receiver.IsAvailable,
            Run = (_, _) => Done(() =>
            {
                if (this.receiver.Latest is { } device)
                    this.receiver.ToggleKeepOnTop(device);
            }),
            State = _ => new DeckActionState(this.receiver.Latest?.KeepOnTop == true),
            Describe = _ => this.l.OnTop
        };

    }
}
