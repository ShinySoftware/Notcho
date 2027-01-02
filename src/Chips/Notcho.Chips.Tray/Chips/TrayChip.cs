using Shiny;
using Shiny.Net.Discovery;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The tray: files dropped on the notch, shared, revealed or sent to another Notcho nearby (Notcho Drop, with its page in
/// Settings). Files dragged over the notch open it; how many it holds shows on the closed notch and the plate.
/// </summary>
public sealed class TrayChip : NotchoChip
{
    public override string Id => "tray";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(TrayLibrary.ChipId);
        chip.Requires(ComputersLibrary.ChipId);
        chip.Services.AddTrayChipServices();
        // A paired computer with Drop on is trusted, alongside Drop's own list.
        chip.NotchoFeature<DropFeature>();
        // Trusted and paired computers know this one by it (Drop's and Notcho pairing's): restored only where there's none.
        chip.Services.AddSingleton(new PairingIdentity("DropIdentity"));
        // mDNS: Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux. One for Notcho Drop and AirPlay both.
        if (chip.Services.All(d => d.ServiceType != typeof(IMdnsManager)))
            chip.Services.AddMdns();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DropSettings>();
        chip.GuideStep(TrayGuide.Dropped, GuideGoals.Files, s => s
            .Order(0)
            .Title<TrayChipLocalized>(l => l.GuideDrop)
            .Detail<TrayChipLocalized>(l => l.GuideDropDetail)
            .ShowMe("tray"));
        chip.Tab((sp, host) =>
        {
            var tray = sp.GetRequiredService<FileTrayService>();
            tray.Prune();
            // Share's set of files, when the Share chip runs: the tray shares a link to files through it.
            var fileShare = sp.GetServices<IFileShare>().FirstOrDefault();
            return new TrayTab(tray, sp.GetRequiredService<DropService>(), sp.GetRequiredService<TraySelection>(), fileShare, host.OpenTab, sp.GetRequiredService<TrayTabLocalized>(), host.DropTargets).Tour("tray.tab");
        }, t =>
        {
            t.Id = "Tray";
            t.Symbol = "tray.and.arrow.down.fill";
            t.Name = sp => sp.GetRequiredService<TrayChipLocalized>().Tray;
            t.Keywords = sp => sp.GetRequiredService<TrayChipLocalized>().TrayKeywords;
            t.About = sp => sp.GetRequiredService<TrayChipLocalized>().TrayAbout;
            t.Group = TabGroup.Files;
            t.GroupOrder = 0;
            t.StripByDefault = 5;
            // Files are dropped on the notch: not a desktop widget.
            t.CanBeWidget = false;
            t.IsDropTab = true;
            t.RebuildOn<FileTrayService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOn<TraySelection>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.DropTarget<TrayDropTarget>();
        // The tray beside the work, in a side notch.
        chip.SideShelf<TrayShelf>();
        chip.DropTarget<TrustDropTarget>();
        chip.SettingsPage<DropPage>();
        // The Assistant sees what's in the tray, reads a file's text and saves text into it.
        chip.AiTools<TrayAiTools>();
        chip.Tour("tray", 1, t =>
        {
            t.Named<TrayChipLocalized>(l => l.TourName);
            t.Step("tray.tab", s => s.OnTab("Tray").Title<TrayChipLocalized>(l => l.Tray).Text<TrayChipLocalized>(l => l.TourTray).Placement(Shiny.Maui.Controls.TooltipPlacement.Bottom));
            t.Step("tray.send-to", s => s.OnTab("Tray").Otherwise("tray.tab").Title<TrayChipLocalized>(l => l.TourDropTitle).Text<TrayChipLocalized>(l => l.TourDrop));
        });
        chip.Notch<DropNotch>();
        chip.Item<TrayItem>();
        chip.Services.AddSingleton<DropStart>();
        chip.Lifecycle<DropStart>();
    }
}

/// <summary>Notcho Drop listening for others nearby, from launch.</summary>
sealed class DropStart(DropService drop) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        drop.Start();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Another Notcho offering files opens the tray, so the offer can be answered; the offer and the Drop picker hold the panel
/// open, and let go once answered or closed, as any panel does.
/// </summary>
sealed class DropNotch(DropService drop) : NotchBehaviour
{
    /// <summary>An offer or the picker was holding the panel open, at the last change.</summary>
    bool held;

    public override void Attach(INotch notch) => this.On(h => drop.Changed += h, h => drop.Changed -= h, () =>
    {
        if (drop.Pending != null && !notch.IsShowing("Tray"))
            notch.Open("Tray");
        else
            notch.Rebuild("Tray");
        var held = drop.Pending != null || drop.Picking != null;
        if (this.held && !held)
            notch.CloseSoon();
        this.held = held;
    });

    public override bool HoldsOpen(INotch notch) => drop.Pending != null || drop.Picking != null;
}

/// <summary>Into the tray: where files dropped on the notch go unless they're dropped on another target.</summary>
sealed class TrayDropTarget(FileTrayService tray, TrayChipLocalized l) : IFileDropTarget
{
    public string Id => "tray";
    public int Order => 0;
    public string Symbol => "tray.and.arrow.down.fill";
    public Color Tint => Ui.Teal;
    public string Title => l.AddToTray;
    public string Detail => l.AddToTrayDetail;
    public bool Offers(IReadOnlyList<string> paths) => true;

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        tray.Add(paths);
        notch.Open("Tray");
    }
}

/// <summary>Trusting the apps dragged in (see <see cref="Platform.IFileActions.RemoveQuarantineAsync"/>): anything else in the drag still goes in the tray.</summary>
sealed class TrustDropTarget(FileTrayService tray, TrayChipLocalized l) : IFileDropTarget
{
    public string Id => "trust";
    public int Order => 2;
    public string Symbol => "checkmark.shield.fill";
    public Color Tint => Ui.Green;
    public string Title => l.RemoveQuarantine;
    public string Detail => l.RemoveQuarantineDetail;
    public bool Offers(IReadOnlyList<string> paths) => paths.Any(tray.Actions.CanRemoveQuarantine);

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        var apps = paths.Where(tray.Actions.CanRemoveQuarantine).ToList();
        tray.Add(paths.Except(apps));
        foreach (var app in apps)
            _ = tray.RemoveQuarantineAsync(app);
        notch.Open("Tray");
    }
}

/// <summary>How many files the tray holds, on the closed notch and the plate.</summary>
sealed class TrayItem : NotchItem
{
    readonly FileTrayService tray;
    readonly TrayChipLocalized l;

    public TrayItem(FileTrayService tray, TrayChipLocalized l)
    {
        this.tray = tray;
        this.l = l;
        tray.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Tray";
    public override string Name => this.l.ItemTray;
    public override string Symbol => "tray.and.arrow.down.fill";
    public override Color Color => Ui.Teal;
    public override string Tab => "Tray";
    public override int? PeekSettingsOrder => 16;
    public override int PeekOrder => 190;
    public override int? PlateSettingsOrder => 16;
    public override string Key => this.tray.Files.Count.ToString();

    public override PeekPart? Peek(PeekKit kit)
        => this.tray.Files.Count is > 0 and var n ? PeekKit.BadgePart("tray.and.arrow.down.fill", Ui.Teal, PeekKit.Badged(n), Ui.Text) : null;

    public override View? Plate(PlateKit kit)
    {
        var count = this.tray.Files.Count;
        if (count == 0)
            return null;
        var main = kit.Main(count > 99 ? "99+" : count.ToString());
        var sub = kit.Sub(this.l.Files);
        sub.MaximumWidthRequest = kit.TitleWidth;
        var text = kit.M.TwoLines ? kit.Lines(main, sub) : kit.Row(main, kit.Sub(this.l.Files));
        return kit.Tile(this, kit.Row(kit.Symbol(this.Symbol, this.Color), text));
    }
}
