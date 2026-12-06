using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Muted, on the closed notch; the volume on the plate, where a click mutes or unmutes.</summary>
sealed class MuteItem : NotchItem
{
    readonly SystemControlsService controls;
    readonly CoreItemsLocalized l;

    public MuteItem(SystemControlsService controls, CoreItemsLocalized l)
    {
        this.controls = controls;
        this.l = l;
        controls.ChangedExternally += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Mute";
    public override string Name => this.l.ItemMute;
    public override string Symbol => "speaker.slash.fill";
    public override Color Color => Ui.Secondary;
    public override int? PeekSettingsOrder => 18;
    public override int PeekOrder => 110;
    public override int? PlateSettingsOrder => 18;
    public override string Key => this.controls.IsMuted.ToString();

    public override PeekPart? Peek(PeekKit kit) => this.controls.IsMuted ? PeekKit.GlyphPart("speaker.slash.fill", Ui.Secondary) : null;

    public override View? Plate(PlateKit kit)
    {
        var muted = this.controls.IsMuted;
        var volume = this.controls.Volume;
        string Level() => this.controls.Volume is { } v ? $"{Math.Round(v * 100):0}%" : "—";
        var symbol = muted ? "speaker.slash.fill" : volume is < 0.34f ? "speaker.wave.1.fill" : volume is < 0.67f ? "speaker.wave.2.fill" : "speaker.wave.3.fill";
        var level = kit.Main(muted ? this.l.Muted : Level(), muted ? Ui.Red : Ui.Text, kit.Widest(this.l.Muted.Length > 4 ? this.l.Muted : "888%", kit.M.Title));
        if (!muted)
            kit.Tick(() => level.Text = Level());
        var body = kit.Row(kit.Symbol(symbol, muted ? Ui.Red : Ui.Text), kit.Lines(level, kit.Sub(this.l.Volume)));
        return kit.Tile(this, body, this.controls.ToggleMute);
    }
}

/// <summary>The battery, where there is one: how full, and whether it's charging. Read at most every half minute.</summary>
sealed class BatteryItem : NotchItem
{
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(30);

    readonly IBatteryReader? battery;
    readonly TimeProvider time;
    readonly CoreItemsLocalized l;
    (BatteryReading? Reading, DateTimeOffset At) last = (null, DateTimeOffset.MinValue);

    public BatteryItem(IEnumerable<IBatteryReader> battery, TimeProvider time, CoreItemsLocalized l)
    {
        this.battery = battery.FirstOrDefault();
        this.time = time;
        this.l = l;
        if (this.battery != null)
        {
            this.battery.Changed += (_, _) =>
            {
                // Read again now, not when the last reading runs out.
                this.last = (null, DateTimeOffset.MinValue);
                this.RaiseChanged();
            };
        }
    }

    public override string Id => "Battery";
    public override string Name => this.l.ItemBattery;
    public override string Symbol => "battery.75percent";
    public override Color Color => Ui.Green;
    public override string Tab => "Stats";
    public override int? PeekSettingsOrder => 19;
    public override int PeekOrder => 100;
    public override int? PlateSettingsOrder => 19;
    public override string? PeekSettingsNote => this.l.PeekBatteryNote;
    public override bool IsAvailable => this.battery != null;

    public override string Key => this.Read() is { } b ? $"{b.Percent:0}|{b.Charging}|{b.OnPower}" : "";

    BatteryReading? Read()
    {
        if (this.battery == null)
            return null;
        var now = this.time.GetUtcNow();
        if (now - this.last.At >= ReadEvery)
            this.last = (this.battery.Read(), now);
        return this.last.Reading;
    }

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Read() is not { } battery)
            return null;
        var low = battery.Percent <= 20 && !battery.OnPower;
        var ink = battery.Charging ? Ui.Green : low ? Ui.Red : Ui.Text;
        return PeekKit.BadgePart(SymbolOf(battery), ink, $"{Math.Clamp(battery.Percent, 0, 100):0}%", low ? Ui.Red : Ui.Text, widest: "888%");
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.Read() is not { } battery)
            return null;
        var low = battery.Percent <= 20 && !battery.OnPower;
        var ink = battery.Charging ? Ui.Green : low ? Ui.Red : Ui.Text;
        var state = battery.Charging ? this.l.Charging : battery.OnPower ? this.l.OnPower : this.l.OnBattery;
        return kit.Tile(this, kit.Row(kit.Symbol(SymbolOf(battery), ink), kit.Lines(kit.Main($"{Math.Clamp(battery.Percent, 0, 100):0}%", low ? Ui.Red : Ui.Text), kit.Sub(state))));
    }

    static string SymbolOf(BatteryReading b) => b switch
    {
        { Charging: true } => "battery.100percent.bolt",
        { Percent: >= 88 } => "battery.100percent",
        { Percent: >= 63 } => "battery.75percent",
        { Percent: >= 38 } => "battery.50percent",
        { Percent: >= 13 } => "battery.25percent",
        _ => "battery.0percent"
    };
}

/// <summary>The time and date, on the plate; a click opens the Calendar.</summary>
sealed class ClockItem(TimeProvider time, CoreItemsLocalized l) : NotchItem
{
    public override string Id => "Clock";
    public override string Name => l.ItemClock;
    public override string Symbol => "clock.fill";
    public override Color Color => Ui.Teal;
    public override string Tab => "Calendar";
    public override int? PlateSettingsOrder => 23;
    public override bool PlateOnByDefault => true;

    public override View? Plate(PlateKit kit)
    {
        var now = time.GetLocalNow();
        var clock = kit.Main(now.ToString("t"), width: kit.Widest(now.ToString("t"), kit.M.Title) + 8);
        var date = kit.Sub(now.ToString("ddd d MMM"));
        kit.Tick(() =>
        {
            var at = time.GetLocalNow();
            clock.Text = at.ToString("t");
            date.Text = at.ToString("ddd d MMM");
        });
        return kit.Tile(this, kit.Lines(clock.Centered(), date.Centered()));
    }
}

/// <summary>Your favourite tabs from the strip, as icons on the plate, each opening its tab.</summary>
sealed class LaunchersItem : NotchItem
{
    readonly AppSettings settings;
    readonly INotches notches;
    readonly CoreItemsLocalized l;

    public LaunchersItem(AppSettings settings, INotches notches, CoreItemsLocalized l)
    {
        this.settings = settings;
        this.notches = notches;
        this.l = l;
        settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.StripTabs))
                this.RaiseChanged();
        };
    }

    public override string Id => "Launchers";
    public override string Name => this.l.ItemLaunchers;
    public override string Symbol => "square.grid.2x2.fill";
    public override Color Color => Ui.Blue;
    public override int? PlateSettingsOrder => 24;
    public override string? PlateSettingsNote => this.l.PlateLaunchersNote;

    IReadOnlyList<NotchTabInfo> Tabs => this.settings.StripTabs
        .Select(id => this.notches.AvailableTabs.FirstOrDefault(t => t.Id == id))
        .OfType<NotchTabInfo>()
        .ToList();

    public override string Key => String.Join(',', this.Tabs.Select(t => t.Id));

    public override View? Plate(PlateKit kit)
    {
        var tabs = this.Tabs;
        if (tabs.Count == 0)
            return null;
        var icons = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
        foreach (var tab in tabs)
        {
            Border? button = null;
            button = Ui.SymbolButton(tab.Symbol, () => kit.OpenTab(tab.Id, button!), kit.M.Symbol * 0.85, Ui.Text, tab.Name, padding: new Thickness(kit.M.Spacing * 0.6));
            ToolTipProperties.SetText(button, tab.Name);
            icons.Children.Add(button);
        }
        return kit.Tile(this, icons, () => { });
    }
}
