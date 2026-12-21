using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>Voice notes: recorded on the tab or from a deck key, the recording's length on the closed notch and the plate.</summary>
public sealed class NotesChip : NotchoChip
{
    public override string Id => "notes";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Requires(TrayLibrary.ChipId);
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<NotesTab>(t =>
        {
            t.Id = "Notes";
            t.Symbol = "waveform";
            t.Name = sp => sp.GetRequiredService<NotesChipLocalized>().Notes;
            t.Keywords = sp => sp.GetRequiredService<NotesChipLocalized>().NotesKeywords;
            t.About = sp => sp.GetRequiredService<NotesChipLocalized>().NotesAbout;
            t.Group = TabGroup.Files;
            t.GroupOrder = 3;
            t.RebuildOn<VoiceNotesService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.Notch<NotesNotch>();
        chip.Item<RecordingItem>();
        chip.DeckActions<NotesDeckActions>();
    }
}

/// <summary>A recording keeps the panel open and counts by the second; once it's done, the panel goes back to closing on its own.</summary>
sealed class NotesNotch(VoiceNotesService notes) : NotchBehaviour
{
    public override void Attach(INotch notch) => this.On(h => notes.Changed += h, h => notes.Changed -= h, () =>
    {
        notch.Tick();
        if (!notes.IsRecording)
            notch.CloseSoon();
    });

    public override bool HoldsOpen(INotch notch) => notes.IsRecording;

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Notes") && notes.IsRecording;
}

/// <summary>A voice note being recorded: its length, read again every second; on the plate with a stop button.</summary>
sealed class RecordingItem : NotchItem
{
    readonly VoiceNotesService notes;
    readonly NotesChipLocalized l;

    public RecordingItem(VoiceNotesService notes, NotesChipLocalized l)
    {
        this.notes = notes;
        this.l = l;
        notes.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "VoiceRecording";
    public override string Name => this.l.ItemVoiceRecording;
    public override string Symbol => "mic.fill";
    public override Color Color => Ui.Red;
    public override string Tab => "Notes";
    public override int? PeekSettingsOrder => 10;
    public override int PeekOrder => 30;
    public override int? PlateSettingsOrder => 10;
    public override string Key => this.notes.IsRecording.ToString();

    public override PeekPart? Peek(PeekKit kit)
        => this.notes.IsRecording ? kit.TickingBadge("mic.fill", Ui.Red, () => VoiceNotesService.Format(this.notes.Elapsed), Ui.Red, widest: "88:88") : null;

    public override View? Plate(PlateKit kit)
    {
        if (!this.notes.IsRecording)
            return null;
        string Text() => VoiceNotesService.Format(this.notes.Elapsed);
        var length = kit.Main(Text(), Ui.Red, kit.Widest("88:88", kit.M.Title));
        kit.Tick(() => length.Text = Text());
        var body = kit.Row(kit.Symbol(this.Symbol, Ui.Red), kit.Lines(length, kit.Sub(this.l.VoiceRecording)));
        var button = Ui.SymbolButton("stop.fill", () => _ = this.notes.ToggleRecordingAsync(), kit.M.Symbol * 0.7, Ui.Red, this.l.Stop);
        return kit.Tile(this, body, null, button);
    }
}

/// <summary>Recording a note from the deck. Ids are saved in deck layouts: never renamed.</summary>
sealed class NotesDeckActions : IDeckActionSource
{
    public int Order => 50;

    readonly VoiceNotesService notes;
    readonly NotesChipLocalized l;

    public NotesDeckActions(VoiceNotesService notes, NotesChipLocalized l)
    {
        this.notes = notes;
        this.l = l;
        notes.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.Actions =
        [
            new DeckAction
            {
                Id = "notes.record", Name = l.RecordNote, Group = l.GroupNotes, Look = Look("microphone", "record", Red, stateful: true),
                Run = (_, _) => notes.ToggleRecordingAsync(), State = _ => new DeckActionState(notes.IsRecording), Describe = _ => l.Record
            }
        ];
    }

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions { get; }
}
