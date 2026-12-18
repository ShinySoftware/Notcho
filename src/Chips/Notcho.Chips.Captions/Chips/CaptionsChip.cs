using Microsoft.Extensions.Logging;
using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Live captions: what the presenter says, written over the screen as it's said, for the people in the room who can't
/// hear it. No tab: a Settings page under Presenting (on and off, the look, where it sits), a deck key, an optional
/// shortcut and a badge on the closed notch while they're up. The words come from the computer's microphone as Speech
/// picks it, or from a paired phone's (the Deck's Microphone page offers Captions beside Dictation and the Assistant).
/// Only where the head has an <see cref="ICaptionOverlay"/>: macOS and Windows.
/// </summary>
public sealed class CaptionsChip : NotchoChip
{
    public override string Id => "captions";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Services.AddCaptionsChipServices();
        chip.Services.AddSingleton<ICaptionsHearing, CaptionsHearing>();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<CaptionsSettings>();
        chip.SettingsPage<CaptionsPage>();
        chip.Item<CaptionsItem>();
        chip.Notch<CaptionsNotch>();
        chip.DeckActions<CaptionsDeckActions>();
        chip.Services.AddSingleton<CaptionsStart>();
        chip.Lifecycle<CaptionsStart>();
        chip.GuideStep(CaptionsService.ShownStep, GuideGoals.Present, s => s
            .New("7.2")
            .Order(40)
            .Title<CaptionsChipLocalized>(l => l.GuideCaptions)
            .Detail<CaptionsChipLocalized>(l => l.GuideCaptionsDetail)
            .AvailableWhen(sp => sp.GetRequiredService<CaptionsService>().IsSupported)
            .DoItSettings<CaptionsChipLocalized>(l => l.GuideOpen, CaptionsService.PageId));
    }
}

/// <summary>
/// Captions on the closed notch while they're up: the bubble and the last few words, small, or what they're waiting for.
/// The words change in place each second (<see cref="CaptionsNotch"/>), never rebuilding the notch for every word.
/// </summary>
sealed class CaptionsItem : NotchItem
{
    readonly CaptionsService captions;
    readonly CaptionsChipLocalized l;

    public CaptionsItem(CaptionsService captions, IDispatcher dispatcher, CaptionsChipLocalized l)
    {
        this.captions = captions;
        this.l = l;
        captions.Changed += (_, _) => dispatcher.Dispatch(this.RaiseChanged);
    }

    public override string Id => "Captions";
    public override string Name => this.l.Captions;
    public override string Symbol => "captions.bubble";
    public override Color Color => Ui.Yellow;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 58;
    public override bool IsAvailable => this.captions.IsSupported;

    public override string Key => this.captions.IsOn ? $"on|{this.captions.IsHearing}|{this.captions.Problem}" : "";

    public override PeekPart? Peek(PeekKit kit)
    {
        if (!this.captions.IsOn)
            return null;
        if (this.captions.Problem is { } problem)
        {
            var part = PeekKit.BadgePart("exclamationmark.triangle.fill", Ui.Orange, this.l.Captions, Ui.Orange);
            ToolTipProperties.SetText(part.View, problem);
            return part;
        }
        return kit.TickingBadge(this.Symbol, Ui.Yellow, this.Words, Ui.Text, widest: "MMMMMMMMMMMMMM");
    }

    /// <summary>The last words, or what captions are waiting for when there are none.</summary>
    string Words()
    {
        var latest = this.captions.Latest;
        if (latest.Length > 0)
            return latest;
        return this.captions.IsHearing ? this.l.Listening : this.l.Waiting;
    }
}

/// <summary>The closed notch's words tick each second while captions are up, and the badge comes and goes with them at once.</summary>
sealed class CaptionsNotch(CaptionsService captions) : NotchBehaviour
{
    public override void Attach(INotch notch)
        => this.On(h => captions.Changed += h, h => captions.Changed -= h, notch.RefreshPeek);

    public override bool NeedsSeconds(INotch notch) => captions.IsOn;
}

/// <summary>Captions from the deck, a toggle lit while they're up. The id is saved in deck layouts: never renamed.</summary>
sealed class CaptionsDeckActions : IDeckActionSource
{
    public CaptionsDeckActions(CaptionsService captions, CaptionsChipLocalized l)
    {
        captions.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.Actions =
        [
            new DeckAction
            {
                Id = "captions.toggle", Name = l.LiveCaptions, Group = l.Captions, Look = Look("message", "message", Yellow, stateful: true),
                Available = () => captions.IsSupported,
                Run = (_, _) => captions.ToggleAsync(),
                State = _ => captions.IsOn ? new DeckActionState(true, captions.FromPhone ? l.Phone : l.On) : DeckActionState.Off,
                Describe = _ => l.LiveCaptions
            }
        ];
    }

    public int Order => 33;

    public IEnumerable<DeckAction> Actions { get; }

    public event EventHandler? Changed;
}

/// <summary>
/// Follows Settings and the slide show from launch, watches the shortcut that turns captions on and off, and takes them
/// down as Notcho quits.
/// </summary>
sealed class CaptionsStart : IChipLifecycle
{
    readonly CaptionsService captions;
    readonly CaptionsSettings settings;
    readonly IGlobalKey? key;
    readonly ILogger logger;

    public CaptionsStart(CaptionsService captions, CaptionsSettings settings, IEnumerable<IGlobalKey> keys, ILogger<CaptionsStart> logger)
    {
        this.captions = captions;
        this.settings = settings;
        this.key = keys.FirstOrDefault();
        this.logger = logger;
    }

    /// <summary>The head can watch a shortcut in other apps.</summary>
    public bool CanWatch => this.key is { CanWatchShortcuts: true };

    public Task StartAsync(CancellationToken ct)
    {
        this.captions.Start();
        if (this.key != null)
            this.key.Changed += this.OnKey;
        this.settings.Changed += (_, name) =>
        {
            if (name == nameof(CaptionsSettings.CaptionsKey))
                this.Watch();
        };
        this.Watch();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(CaptionsService.KeyOwner);
        try
        {
            await this.captions.TurnOffAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Captions didn't stop as Notcho quit");
        }
    }

    void Watch()
    {
        if (this.key is not { CanWatchShortcuts: true } global || !this.captions.IsSupported)
            return;
        if (KeyShortcuts.Normalise(this.settings.CaptionsKey) is { } shortcut)
            global.Watch(CaptionsService.KeyOwner, shortcut);
        else
            global.Stop(CaptionsService.KeyOwner);
    }

    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Owner != CaptionsService.KeyOwner || e.Event != GlobalKeyEvent.Down)
            return;
        _ = this.captions.ToggleAsync();
    }
}
