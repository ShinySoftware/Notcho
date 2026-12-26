using Shiny;
using Shiny.Net.Discovery;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// AirPlay: phones, tablets and Macs mirror their screen to Notcho, each in a window, screenshotted or recorded into
/// the capture folder (<see cref="CaptureShelf"/>), alongside the Capture tab's own. Only on a head that can show mirrored screens, which registers it with <see cref="AirPlayHosting.UseNotchAirPlay"/>.
/// </summary>
public sealed class AirPlayChip : NotchoChip
{
    public override string Id => "airplay";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(CaptureLibrary.ChipId);
        chip.Services.AddAirPlayChipServices();
        // Devices that paired with this receiver know it by this: restored only where there's none.
        chip.Services.AddSingleton(new PairingIdentity("AirPlayIdentity"));
        // mDNS: Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux. One for Notcho Drop and AirPlay both.
        if (chip.Services.All(d => d.ServiceType != typeof(IMdnsManager)))
            chip.Services.AddMdns();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<AirPlaySettings>();
        chip.Tab((sp, host) => new AirPlayTab(sp.GetRequiredService<AirPlayService>(), sp.GetRequiredService<AirPlaySettings>(), host.OpenSettings, sp.GetRequiredService<AirPlayTabLocalized>(), sp.GetRequiredService<AirPlayPageLocalized>()), t =>
        {
            t.Id = "AirPlay";
            t.Symbol = "airplayvideo";
            t.Name = sp => sp.GetRequiredService<AirPlayChipLocalized>().AirPlay;
            t.Keywords = sp => sp.GetRequiredService<AirPlayChipLocalized>().AirPlayKeywords;
            t.About = sp => sp.GetRequiredService<AirPlayChipLocalized>().AirPlayAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 5;
            t.CanBeWidget = false;
            t.IsAvailable = sp => sp.GetRequiredService<AirPlayService>().IsAvailable;
            // On or off, and the settings picked on the tab, so the chip picked lights.
            t.RebuildOnSettings<AirPlaySettings>(nameof(AirPlaySettings.AirPlayEnabled), nameof(AirPlaySettings.AirPlayRequireCode), nameof(AirPlaySettings.AirPlayResolution),
                nameof(AirPlaySettings.AirPlayRecordingMode), nameof(AirPlaySettings.AirPlayCanvas), nameof(AirPlaySettings.AirPlayBackground));
        });
        chip.SettingsPage<AirPlayPage>();
        chip.Notch<AirPlayNotch>();
        chip.Item<AirPlayItem>();
        chip.DeckActions<AirPlayDeckActions>();
        chip.Services.AddSingleton<AirPlayStart>();
        chip.Lifecycle<AirPlayStart>();
        chip.UpdateBlocker<AirPlayUpdateBlocker>();
    }
}

public static class AirPlayHosting
{
    /// <summary>
    /// AirPlay: phones, tablets and Macs mirror their screen to Notcho. Advertised with the mDNS Notcho registers (the
    /// platform's own Bonjour on macOS). The head registers its <see cref="Platform.IAirPlayDisplay"/>. Without this call
    /// there's no receiver and no setting for it.
    /// </summary>
    public static MauiAppBuilder UseNotchAirPlay(this MauiAppBuilder builder) => builder.AddNotchoChip<AirPlayChip>();
}

/// <summary>The receiver advertising, from launch, when it's on.</summary>
sealed class AirPlayStart(AirPlayService receiver) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        receiver.Start();
        return Task.CompletedTask;
    }
}

/// <summary>A code to type on a device opens the notch on it. A device's recording counts by the second on the tab.</summary>
sealed class AirPlayNotch(AirPlayService receiver) : NotchBehaviour
{
    public override void Attach(INotch notch) => this.On(h => receiver.Changed += h, h => receiver.Changed -= h, () =>
    {
        notch.Rebuild("AirPlay");
        notch.Tick();
        if (receiver.Code != null && !notch.IsOpen)
            notch.Open("AirPlay");
    });

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("AirPlay") && receiver.Devices.Any(d => d.IsRecording);
}

/// <summary>
/// The receiver, like a Live Activity (whatever's turned on): the code a device is asking for, or a device's recording and
/// its length.
/// </summary>
sealed class AirPlayItem : NotchItem
{
    readonly AirPlayService receiver;

    public AirPlayItem(AirPlayService receiver)
    {
        this.receiver = receiver;
        receiver.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "AirPlay";
    public override string Name => "AirPlay";
    public override string Symbol => "airplayvideo";
    public override Color Color => Ui.Blue;
    public override string Tab => "AirPlay";
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 50;
    public override bool PlateBadge => true;
    public override int PlateBadgeOrder => 4;
    public override bool IsAvailable => this.receiver.IsAvailable;

    /// <summary>Which badge shows ("code", "recording" or none): a change rebuilds what shows it.</summary>
    public override string Key => this.receiver.Code != null ? "code" : this.receiver.Devices.Any(d => d.IsRecording) ? "recording" : "";

    /// <summary>The code, or the recording device and its length; null when there's neither.</summary>
    Func<string>? Text()
    {
        if (this.receiver.Code is { } code)
            return () => this.receiver.Code ?? code;
        if (this.receiver.Devices.FirstOrDefault(d => d.IsRecording) is { } recording)
            return () => $"{recording.Name} · {(recording.RecordingElapsed.TotalHours >= 1 ? recording.RecordingElapsed.ToString(@"h\:mm\:ss") : recording.RecordingElapsed.ToString(@"m\:ss"))}";
        return null;
    }

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Text() is not { } text)
            return null;
        var asking = this.Key == "code";
        return kit.TickingBadge(asking ? "lock.fill" : "record.circle.fill", asking ? Ui.Blue : Ui.Red, text, asking ? Ui.Text : Ui.Red, widest: asking ? "8888" : null);
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.Text() is not { } text)
            return null;
        var asking = this.Key == "code";
        var label = kit.Main(text(), asking ? Ui.Text : Ui.Red);
        label.MaximumWidthRequest = kit.TitleWidth;
        kit.Tick(() => label.Text = text());
        var (symbol, color) = asking ? ("lock.fill", Ui.Blue) : ("record.circle.fill", Ui.Red);
        return kit.Tile(this.Id, this.Name, this.Tab, kit.Row(kit.Symbol(symbol, color), kit.Lines(label, kit.Sub("AirPlay"))));
    }
}
