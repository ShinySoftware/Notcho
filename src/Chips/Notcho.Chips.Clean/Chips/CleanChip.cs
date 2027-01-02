using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Clean: the keyboard blocked (and the screen black, and the mouse and trackpad too, as the mode says) for a minute or
/// so, to wipe the computer without typing into anything. Its tab (Keyboard and screen, a part of the Clean tab beside the
/// disk space), its page, and a quick tool and a deck key for each mode. Only where the head can block input: macOS and Windows.
/// </summary>
public sealed class CleanChip : NotchoChip
{
    public override string Id => "clean";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCleanChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<CleanSettings>();
        chip.Tab<CleanTab>(t =>
        {
            t.Id = CleanService.TabId;
            // A part of the Clean tab (Tidy's, by id), beside the disk space, under its switch.
            t.PartOf = "Tidy";
            t.Symbol = "bubbles.and.sparkles";
            t.Name = sp => sp.GetRequiredService<CleanChipLocalized>().KeyboardAndScreen;
            t.Keywords = sp => sp.GetRequiredService<CleanChipLocalized>().CleanKeywords;
            t.About = sp => sp.GetRequiredService<CleanChipLocalized>().CleanAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 9;
            t.IsAvailable = sp => sp.GetRequiredService<CleanService>().IsSupported;
            t.RebuildOn<CleanService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<CleanSettings>(nameof(CleanSettings.CleanSeconds));
        });
        chip.SettingsPage<CleanPage>();
        chip.DeckActions<CleanDeckActions>();
        chip.Lifecycle<CleanService>();
    }
}

/// <summary>
/// A deck key for each mode: a press starts that clean, and another (any of them) finishes whichever is running. The
/// phone's keys work while the computer's don't, so they're a way out too. Ids are saved in deck layouts: never renamed.
/// </summary>
sealed class CleanDeckActions : IDeckActionSource
{
    readonly CleanService clean;
    readonly IDispatcher dispatcher;
    readonly CleanChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public CleanDeckActions(CleanService clean, IDispatcher dispatcher, CleanChipLocalized l)
    {
        this.clean = clean;
        this.dispatcher = dispatcher;
        this.l = l;
        this.actions = CleanModes.All.Select(this.Action).ToList();
        clean.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 95;

    public IEnumerable<DeckAction> Actions => this.actions;

    public event EventHandler? Changed;

    /// <summary>The deck action's id for a mode.</summary>
    public static string IdOf(CleanMode mode) => mode switch
    {
        CleanMode.Keyboard => "clean.keyboard",
        CleanMode.Screen => "clean.screen",
        _ => "clean.everything"
    };

    DeckAction Action(CleanMode mode)
    {
        var (name, icon) = mode switch
        {
            CleanMode.Keyboard => (this.l.CleanKeyboard, "lock"),
            CleanMode.Screen => (this.l.CleanScreen, "moon"),
            _ => (this.l.CleanEverything, "shield")
        };
        return new DeckAction
        {
            Id = IdOf(mode), Name = name, Group = this.l.Clean, Look = Look(icon, "x-circle", Blue, stateful: true),
            Available = () => this.clean.IsSupported,
            // Windows are made on the main thread; the deck's presses come on the server's.
            Run = (_, _) => Done(() => this.dispatcher.Dispatch(() => this.clean.Toggle(mode))),
            State = _ => this.clean.Session is { } session && session.Mode == mode
                ? new DeckActionState(true, Durations.Format(this.clean.Remaining))
                : DeckActionState.Off,
            // Its button folds the panel away as it starts, out of the way of the screen being cleaned.
            Button = _ => new ActionButton(CleanLook.Symbol(mode), CleanLook.Tint(mode)),
            FoldsPanel = true,
            Describe = _ => name
        };
    }
}

/// <summary>How each mode is shown wherever it's offered: its name, symbol and colour.</summary>
static class CleanLook
{
    public static string Name(CleanMode mode, CleanChipLocalized l) => mode switch
    {
        CleanMode.Keyboard => l.CleanKeyboard,
        CleanMode.Screen => l.CleanScreen,
        _ => l.CleanEverything
    };

    public static string Symbol(CleanMode mode) => mode switch
    {
        CleanMode.Keyboard => "keyboard",
        CleanMode.Screen => "display",
        _ => "hand.raised.fill"
    };

    public static Color Tint(CleanMode mode) => mode switch
    {
        CleanMode.Keyboard => Ui.Blue,
        CleanMode.Screen => Ui.Teal,
        _ => Ui.Purple
    };
}
