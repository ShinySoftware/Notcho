using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Meeting controls: a key that mutes the microphone for every app, a red crossed-out microphone on the closed notch
/// while it's muted (a click unmutes), a deck key, and the page in Settings with the key. Joining a meeting is the
/// calendar's, beside the meeting itself.
/// </summary>
public sealed class MeetingChip : NotchoChip
{
    public override string Id => "meeting";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddMeetingChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<MeetingSettings>();
        chip.SettingsPage<MeetingPage>();
        chip.Lifecycle<MicMuteService>();
        chip.Item<MicMutedItem>();
        chip.DeckActions<MeetingDeckActions>();
    }
}

/// <summary>A red crossed-out microphone on the closed notch and the plate while the microphone is muted: a click unmutes it.</summary>
sealed class MicMutedItem : NotchItem
{
    readonly MicMuteService mute;
    readonly MeetingChipLocalized l;

    public MicMutedItem(MicMuteService mute, MeetingChipLocalized l)
    {
        this.mute = mute;
        this.l = l;
        mute.Changed += (_, _) => this.RaiseChanged();
    }

    /// <summary>Not "Mute", the sound's tile.</summary>
    public override string Id => "MicMuted";
    public override string Name => this.l.MicrophoneMuted;
    public override string Symbol => "mic.slash.fill";
    public override Color Color => Ui.Red;
    public override bool AlwaysInPeek => true;
    // Beside Dictation's microphone, which can't hear anything while this shows.
    public override int PeekOrder => 55;
    public override bool PlateBadge => true;
    public override int PlateBadgeOrder => 2;
    public override bool IsAvailable => this.mute.IsSupported;
    public override string Key => this.mute.IsMuted.ToString();

    public override PeekPart? Peek(PeekKit kit)
    {
        if (!this.mute.IsMuted)
            return null;
        var part = PeekKit.GlyphPart(this.Symbol, Ui.Red);
        ToolTipProperties.SetText(part.View, this.l.ClickToUnmute);
        return part;
    }

    /// <summary>The crossed-out microphone unmutes it, however the notch opens.</summary>
    public override bool PeekPressed()
    {
        if (!this.mute.IsMuted)
            return false;
        this.mute.SetMuted(false);
        return true;
    }

    public override View? Plate(PlateKit kit)
    {
        if (!this.mute.IsMuted)
            return null;
        var body = kit.Row(kit.Symbol(this.Symbol, Ui.Red), kit.Lines(kit.Main(this.l.Muted, Ui.Red), kit.Sub(this.l.ClickToUnmute)));
        return kit.Tile(this, body, () => this.mute.SetMuted(false));
    }
}

/// <summary>The meeting's deck key: mute or unmute the microphone. Ids are saved in deck layouts: never renamed.</summary>
sealed class MeetingDeckActions : IDeckActionSource
{
    readonly MicMuteService mute;
    readonly IDispatcher dispatcher;
    readonly MeetingChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public MeetingDeckActions(MicMuteService mute, IDispatcher dispatcher, MeetingChipLocalized l)
    {
        this.mute = mute;
        this.dispatcher = dispatcher;
        this.l = l;
        this.actions = this.Build().ToList();
        mute.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 62;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = "meeting.togglemute", Name = this.l.ToggleMute, Group = this.l.GroupMeeting, Look = Look("microphone", "mute", Red, stateful: true),
            Available = () => this.mute.IsSupported,
            // The microphone is the system's: changed on the main thread, where its listeners hear of it.
            Run = (_, _) => Done(() => this.dispatcher.Dispatch(this.mute.Toggle)),
            State = _ => new DeckActionState(this.mute.IsMuted, this.mute.IsMuted ? this.l.Muted : null),
            Describe = _ => this.l.Microphone
        };
    }
}
