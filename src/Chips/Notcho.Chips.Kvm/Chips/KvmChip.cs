using Notcho.Views;
using Notcho.Platform;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Keyboard and Mouse: this computer's keyboard and mouse driving the person's other computers, each put against an edge
/// of this one's screens in Settings, the pointer crossing onto one at its edge and back. A feature of Notcho pairing (a
/// switch per computer in Settings ▸ Computers, off until turned on), its stream and channel, its Settings page, a peek
/// while the pointer's away or this computer's being driven, deck keys, and Get started steps. No tab.
/// </summary>
public sealed class KvmChip : NotchoChip
{
    public override string Id => "kvm";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ComputersLibrary.ChipId);
        // The clipboard, taken across with the pointer.
        chip.Requires(ClipboardLibrary.ChipId);
        chip.Services.AddKvmChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<KvmSettings>();
        chip.NotchoFeature<KvmFeature>();
        chip.NotchoChannel<KvmChannel>();
        chip.NotchoStream<KvmStream>();
        chip.Permission<KvmPermission>();
        chip.SettingsPage<KvmPage>();
        chip.Item<KvmItem>();
        chip.Notch<KvmNotch>();
        chip.DeckActions<KvmDeckActions>();
        chip.PressMigration<KvmPressMigration>();
        chip.Lifecycle<KvmService>();
        chip.GuideStep(KvmGuide.TurnedOn, GuideGoals.Computers, s => s
            .Setup()
            .New("8.0")
            .Order(10)
            .Title<KvmChipLocalized>(l => l.GuideTurnOn)
            .Detail<KvmChipLocalized>(l => l.GuideTurnOnDetail)
            .AvailableWhen(sp => sp.GetRequiredService<KvmService>().IsSupported)
            .DoneWhen(sp => sp.GetRequiredService<KvmService>().Computers.Count > 0)
            .DoItSettings<KvmChipLocalized>(l => l.GuideOpenComputers, ComputersLibrary.PageId));
        chip.GuideStep(KvmGuide.Placed, GuideGoals.Computers, s => s
            .Setup()
            .New("8.0")
            .Order(11)
            .Title<KvmChipLocalized>(l => l.GuidePlace)
            .Detail<KvmChipLocalized>(l => l.GuidePlaceDetail)
            .AvailableWhen(sp => sp.GetRequiredService<KvmService>().CanDrive)
            .DoneWhen(sp => sp.GetRequiredService<KvmService>().Placements.Count > 0 && sp.GetRequiredService<KvmService>().IsTrusted)
            .DoItSettings<KvmChipLocalized>(l => l.GuideOpenKvm, KvmService.TabId));
        chip.GuideStep(KvmGuide.Crossed, GuideGoals.Computers, s => s
            .New("8.0")
            .Order(12)
            .Title<KvmChipLocalized>(l => l.GuideCross)
            .Detail<KvmChipLocalized>(l => l.GuideCrossDetail)
            .AvailableWhen(sp => sp.GetRequiredService<KvmService>().CanDrive));
    }
}

/// <summary>The switch per computer in Settings ▸ Computers: off until turned on, as it lets that computer drive this one.</summary>
sealed class KvmFeature(KvmService kvm, KvmChipLocalized l) : INotchoFeature
{
    public string Id => KvmService.FeatureId;
    public string Name => l.KeyboardAndMouse;
    public string Description => l.FeatureDescription;
    public string Symbol => "keyboard";
    public bool OnAtFirst => false;
    public bool IsAvailable => kvm.IsSupported;
}

/// <summary>The channel for what isn't time-critical: displays, and placing.</summary>
sealed class KvmChannel(KvmService kvm) : INotchoChannel
{
    public string Id => KvmService.ChannelId;
    public string FeatureId => KvmService.FeatureId;
    /// <summary>The clipboard is the biggest message: a picture at its largest, in base64, with room for the rest.</summary>
    public int MaxBytes => KvmClipboard.MaxImageBytes / 3 * 4 + 64 * 1024;

    public Task<byte[]?> ReceiveAsync(NotchoComputer from, byte[] body, CancellationToken cancellationToken)
        => Task.FromResult(kvm.Received(from, body));
}

/// <summary>The stream a computer driving this one sends its keys, clicks and moves down.</summary>
sealed class KvmStream(KvmService kvm) : INotchoStream
{
    public string Id => KvmService.StreamId;
    public string FeatureId => KvmService.FeatureId;

    public Task AcceptAsync(NotchoComputer from, INotchoPipe pipe, CancellationToken cancellationToken)
        => kvm.RunGuestAsync(from, pipe, cancellationToken);
}

/// <summary>
/// Taking and giving input, at the top of Settings ▸ Keyboard and Mouse: Accessibility on a Mac, and on Linux under Wayland
/// the desktop's own remote desktop dialog (allowed once, then kept), so a computer is ready to be driven before anyone
/// crosses onto it. Windows asks for nothing.
/// </summary>
sealed class KvmPermission(KvmService kvm, KvmChipLocalized l) : IChipPermission
{
    public bool OnChipPage => true;
    public int Order => 0;
    public string Name => l.ControlPermission;
    public string Symbol => "keyboard";
    public Color Tint => Ui.Blue;
    public bool IsSupported => kvm.IsSupported && (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux());
    public bool IsAuthorized => kvm.IsTrusted;
    public bool IsDenied => false;
    public string AskTitle => OperatingSystem.IsLinux() ? l.AllowRemoteDesktop : l.AllowControl;

    public Task RequestAsync()
    {
        kvm.RequestTrust();
        return Task.CompletedTask;
    }
}

/// <summary>
/// On the closed notch while the pointer is on another computer ("On Studio"), or while this one is being driven from
/// another ("From MacBook"), so nobody wonders why their mouse moved. A click brings the pointer home.
/// </summary>
sealed class KvmItem : NotchItem
{
    readonly KvmService kvm;
    readonly KvmChipLocalized l;

    public KvmItem(KvmService kvm, KvmChipLocalized l)
    {
        this.kvm = kvm;
        this.l = l;
        kvm.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Kvm";
    public override string Name => this.l.KeyboardAndMouse;
    public override string Symbol => "keyboard";
    public override Color Color => Ui.Blue;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 128;

    string? Text => this.kvm.Away is { } away ? this.l.OnFormat(away.Name)
        : this.kvm.DrivenFrom is { } from ? this.l.FromFormat(from.Name)
        : null;

    public override string Key => this.Text ?? "";

    public override PeekPart? Peek(PeekKit kit)
        => this.Text is { } text ? PeekKit.BadgePart(this.kvm.Away != null ? "cursorarrow" : "keyboard", Ui.Blue, text, Ui.Text) : null;
}

/// <summary>Files dragged over the edge from the computer driving this one pop the notch open on the tray they landed in.</summary>
sealed class KvmNotch(KvmService kvm) : NotchBehaviour
{
    static readonly TimeSpan Hold = TimeSpan.FromSeconds(4);

    public override void Attach(INotch notch)
        => this.On(h => kvm.FilesLanded += h, h => kvm.FilesLanded -= h, () => notch.PopOpen(KvmService.TrayTabId, Hold));
}

/// <summary>
/// The deck's keys: the pointer home, on to the next computer, and kept on this one. Ids are saved in deck layouts: never
/// renamed.
/// </summary>
sealed class KvmDeckActions : IDeckActionSource
{
    readonly KvmService kvm;
    readonly KvmChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public KvmDeckActions(KvmService kvm, KvmChipLocalized l)
    {
        this.kvm = kvm;
        this.l = l;
        kvm.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.actions =
        [
            new DeckAction
            {
                Id = KvmActions.Home, Name = l.Home, Group = l.KeyboardAndMouse, Look = Look("home"),
                Available = () => kvm.CanDrive,
                CatchesOwnKeys = true,
                Run = (_, _) => Done(kvm.GoHome),
                Describe = _ => l.Home
            },
            new DeckAction
            {
                Id = KvmActions.Next, Name = l.Next, Group = l.KeyboardAndMouse, Look = Look("arrow-right"),
                Available = () => kvm.CanDrive,
                CatchesOwnKeys = true,
                Run = (_, _) => Done(kvm.GoNext),
                Describe = _ => l.Next
            },
            new DeckAction
            {
                Id = KvmActions.Lock, Name = l.KeepHere, Group = l.KeyboardAndMouse, Look = Look("lock", stateful: true),
                Available = () => kvm.CanDrive,
                CatchesOwnKeys = true,
                Run = (_, _) => Done(kvm.ToggleLock),
                State = _ => kvm.Locked ? new DeckActionState(true, l.Kept) : DeckActionState.Off,
                Describe = _ => l.KeepHere
            }
        ];
    }

    public int Order => 96;

    public IEnumerable<DeckAction> Actions => this.actions;

    public event EventHandler? Changed;
}

/// <summary>The KVM's actions, saved in deck layouts and bindings: never renamed.</summary>
public static class KvmActions
{
    public const string Home = "kvm.home";
    public const string Next = "kvm.next";
    public const string Lock = "kvm.lock";
}

/// <summary>
/// The KVM's shortcuts (<see cref="KvmSettings.KvmHomeKey"/>, <see cref="KvmSettings.KvmNextKey"/>,
/// <see cref="KvmSettings.KvmLockKey"/>, each with its default until one was picked or turned off) as bindings of its actions.
/// </summary>
sealed class KvmPressMigration(KvmSettings settings) : IPressMigration
{
    public string ChipId => "kvm";

    public IReadOnlyList<string> Settings => [nameof(KvmSettings.KvmHomeKey), nameof(KvmSettings.KvmNextKey), nameof(KvmSettings.KvmLockKey)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var keys = new[] { (settings.KvmHomeKey, KvmActions.Home), (settings.KvmNextKey, KvmActions.Next), (settings.KvmLockKey, KvmActions.Lock) };
        settings.KvmHomeKey = "";
        settings.KvmNextKey = "";
        settings.KvmLockKey = "";
        // Caught in the capture's handler, so a head without shortcuts in other apps still has them.
        return keys
            .Select(k => (Shortcut: KeyShortcuts.Normalise(k.Item1), Action: k.Item2))
            .Where(k => k.Shortcut != null)
            .Select(k => new MovedBinding(PressTriggers.Shortcut, k.Shortcut!, k.Action))
            .ToList();
    }
}
