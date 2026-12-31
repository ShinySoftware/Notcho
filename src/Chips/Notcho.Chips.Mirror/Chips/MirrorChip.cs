using Shiny.Maui.Controls.Camera;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Mirror: the camera, to check yourself before a call, brightened on the camera itself where it can be (see
/// <see cref="ICameraControls"/>). Only on a head with a camera handler, which registers it with <see cref="MirrorHosting.UseNotchMirror"/>.
/// </summary>
public sealed class MirrorChip : NotchoChip
{
    public override string Id => "mirror";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(TrayLibrary.ChipId);
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<MirrorSettings>();
        chip.Services.AddSingleton<IPhotoSource, MirrorPhotoSource>();
        chip.Lifecycle<MirrorBubble>();
        // Offered to other features (On air's tab) without their knowing the Mirror.
        chip.Services.AddSingleton<ICameraBubble>(sp => sp.GetRequiredService<MirrorBubble>());
        chip.DeckActions<MirrorDeckActions>();
        chip.QuickTools<MirrorQuickTools>();
        chip.Tab((sp, host) => new MirrorTab(sp.GetRequiredService<MirrorSettings>(), sp.GetRequiredService<FileTrayService>(), sp.GetRequiredService<PhotoRequests>(), host, sp.GetService<ICameraControls>(), sp.GetService<ISystemEdgeLight>(), sp.GetRequiredService<ILauncher>(), sp.GetRequiredService<MirrorTabLocalized>()), t =>
        {
            t.Id = MirrorPhotoSource.MirrorTabId;
            t.Symbol = "person.crop.square.fill";
            t.Name = sp => sp.GetRequiredService<MirrorChipLocalized>().Mirror;
            t.Keywords = sp => sp.GetRequiredService<MirrorChipLocalized>().MirrorKeywords;
            t.About = sp => sp.GetRequiredService<MirrorChipLocalized>().MirrorAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 10;
            t.CanBeWidget = false;
        });
    }
}

/// <summary>The camera bubble's Deck key: up or away, lit while it's up. Its id is saved in deck layouts: never renamed.</summary>
sealed class MirrorDeckActions : IDeckActionSource
{
    readonly MirrorBubble bubble;
    readonly IReadOnlyList<DeckAction> actions;

    public MirrorDeckActions(MirrorBubble bubble, MirrorChipLocalized l)
    {
        this.bubble = bubble;
        bubble.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.actions =
        [
            new DeckAction
            {
                Id = "mirror.bubble", Name = l.CameraBubble, Group = l.Mirror, Look = DeckKit.Look("video", "video", "#FF375F", stateful: true),
                Available = () => bubble.IsSupported,
                Run = (_, _) => DeckKit.Done(bubble.Toggle),
                State = _ => new DeckActionState(bubble.IsOpen),
                Describe = _ => l.CameraBubble
            }
        ];
    }

    public int Order => 87;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];
}

/// <summary>The camera bubble's button for the bar under every tab and the closed notch, lit while it's up.</summary>
sealed class MirrorQuickTools : IQuickToolSource
{
    readonly MirrorBubble bubble;
    readonly MirrorChipLocalized l;

    public MirrorQuickTools(MirrorBubble bubble, MirrorChipLocalized l)
    {
        this.bubble = bubble;
        this.l = l;
        bubble.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "mirror";

    public string Name => this.l.Mirror;

    public int Order => 30;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.bubble.IsSupported
        ? [new QuickTool("mirror.bubble", this.l.CameraBubble, "person.crop.circle", Ui.Pink, _ => this.bubble.Toggle()) { IsOn = this.bubble.IsOpen }]
        : [];
}

/// <summary>The Mirror as somewhere another feature can ask for a photo (a selfie for the Assistant): its tab's camera.</summary>
sealed class MirrorPhotoSource(MirrorChipLocalized l) : IPhotoSource
{
    public const string MirrorTabId = "Mirror";

    public string? TabId => MirrorTabId;

    public string Title => l.TakeSelfie;

    public string Symbol => "camera.fill";
}

public static class MirrorHosting
{
    /// <summary>
    /// The Mirror tab, on a head with a camera handler (Shiny's CameraView has none on GTK). Without this call there's no
    /// tab and no setting for it. A head that can reach a webcam's own controls also registers an <see cref="ICameraControls"/>.
    /// </summary>
    public static MauiAppBuilder UseNotchMirror(this MauiAppBuilder builder)
    {
        builder.UseShinyCamera();
        return builder.AddNotchoChip<MirrorChip>();
    }
}
