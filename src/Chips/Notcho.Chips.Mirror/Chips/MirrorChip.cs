using Shiny.Maui.Controls.Camera;
using Notcho.Platform;
using Notcho.Services;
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
        chip.Tab((sp, host) => new MirrorTab(sp.GetRequiredService<MirrorSettings>(), sp.GetRequiredService<FileTrayService>(), sp.GetRequiredService<PhotoRequests>(), host, sp.GetService<ICameraControls>(), sp.GetService<ISystemEdgeLight>(), sp.GetRequiredService<MirrorTabLocalized>()), t =>
        {
            t.Id = MirrorPhotoSource.MirrorTabId;
            t.Symbol = "person.crop.square.fill";
            t.Name = sp => sp.GetRequiredService<MirrorChipLocalized>().Mirror;
            t.Keywords = sp => sp.GetRequiredService<MirrorChipLocalized>().MirrorKeywords;
            t.About = sp => sp.GetRequiredService<MirrorChipLocalized>().MirrorAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 3;
            t.CanBeWidget = false;
        });
    }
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
