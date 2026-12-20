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

    public override PeekPart? Peek(PeekKit kit) => this.controls.IsMuted ? PeekKit.GlyphPart("speaker.slash.fill", Ui.Text) : null;

    /// <summary>The speaker, and how loud it is when medium. A click mutes or unmutes.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        var muted = this.controls.IsMuted;
        var ink = muted ? Ui.Red : Ui.Text;
        if (size != WidgetSize.Medium)
            return size == WidgetSize.Small ? PeekKit.GlyphPart(muted ? "speaker.slash.fill" : "speaker.wave.2.fill", ink) : null;
        string Level() => this.controls.Volume is { } v ? $"{Math.Round(v * 100):0}%" : "—";
        var view = PeekKit.Badge(muted ? "speaker.slash.fill" : "speaker.wave.2.fill", ink, muted ? this.l.Muted : Level(), ink, out var width, out var label, muted ? null : "888%");
        if (!muted)
            kit.Follow(() => label.Text = Level());
        return new PeekPart(view, width);
    }

    public override bool WidgetPressed()
    {
        this.controls.ToggleMute();
        return true;
    }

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

    /// <summary>
    /// The battery's look, then its charge: a bolt while charging, a plug inside it on the charger but not charging
    /// (full, or held below full), and the battery alone on battery, orange then red as it runs low. The charge is
    /// given the room of "100%" whatever it says, so the wing keeps its width as the number changes.
    /// </summary>
    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Read() is not { } battery)
            return null;
        var look = BatteryLook.Of(battery);
        View lead = PeekKit.Icon(look.Symbol, look.Tint);
        if (look.Plugged)
            lead = WithPlug(lead, BatteryLook.PlugInk(battery), PeekKit.IconWidth, PeekKit.IconSize);
        var row = PeekKit.Row(lead, BatteryLook.Percent(battery), look.Ink, out var width, out _, widest: "888%");
        return new PeekPart(row, width);
    }

    /// <summary>With what it's doing after the charge, from medium.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
        => size == WidgetSize.Medium && this.Read() is { } battery && this.Peek(kit) is { } part
            ? PeekKit.More(part, battery.Charging ? this.l.Charging : battery.OnPower ? this.l.OnPower : this.l.OnBattery, out _)
            : base.Widget(kit, size);

    public override View? Plate(PlateKit kit)
    {
        if (this.Read() is not { } battery)
            return null;
        var look = BatteryLook.Of(battery);
        var state = battery.Charging ? this.l.Charging : battery.OnPower ? this.l.OnPower : this.l.OnBattery;
        View symbol = kit.Symbol(look.Symbol, look.Tint);
        if (look.Plugged)
            symbol = WithPlug(symbol, BatteryLook.PlugInk(battery), Ui.SymbolBox(kit.M.Symbol), kit.M.Symbol);
        return kit.Tile(this, kit.Row(symbol, kit.Lines(kit.Main(BatteryLook.Percent(battery), look.Ink), kit.Sub(state))));
    }

    /// <summary>
    /// The battery with a small plug in the middle of its body, as macOS draws it on the charger: SF Symbols have no
    /// such battery, so the plug is laid over it, a touch left of centre to miss the battery's tip.
    /// </summary>
    static View WithPlug(View battery, Color ink, double box, double size)
    {
        var plug = new Image
        {
            Source = Ui.SymbolSource(BatteryLook.PlugSymbol, size * 0.5, ink),
            WidthRequest = box * 0.45,
            HeightRequest = box * 0.45,
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            TranslationX = -box * 0.05,
            InputTransparent = true
        };
        return new Grid { WidthRequest = box, HeightRequest = box, VerticalOptions = LayoutOptions.Center, Children = { battery, plug } };
    }
}

/// <summary>
/// How the battery is drawn, worked out from a reading alone so it can be tested: which symbol (its fill as near the
/// charge as SF Symbols have it, or the bolt while charging), whether a plug goes inside it, and its colours.
/// </summary>
/// <param name="Symbol">The battery symbol: <c>battery.100percent.bolt</c> while charging, else the level nearest the charge.</param>
/// <param name="Tint">The symbol's colour: green while charging, orange at 20% or less on battery, red at 10% or less, else white.</param>
/// <param name="Ink">The charge's colour: white, or the battery's orange or red when it's running low.</param>
/// <param name="Plugged">On the charger but not charging (full, or held below full), so a plug goes inside the battery.</param>
readonly record struct BatteryLook(string Symbol, Color Tint, Color Ink, bool Plugged)
{
    /// <summary>The plug drawn inside the battery when it's on the charger but not charging.</summary>
    public const string PlugSymbol = "powerplug.fill";

    /// <summary>At or below this on battery, the battery turns orange.</summary>
    public const double Low = 20;

    /// <summary>At or below this on battery, the battery turns red, as the menu bar's does.</summary>
    public const double VeryLow = 10;

    /// <summary>The look for a reading. Low colours only on battery: on the charger, a low charge is on its way up.</summary>
    public static BatteryLook Of(BatteryReading reading)
    {
        var percent = Math.Clamp(reading.Percent, 0, 100);
        if (reading.Charging)
            return new BatteryLook("battery.100percent.bolt", Ui.Green, Ui.Text, false);
        if (reading.OnPower)
            return new BatteryLook(Level(percent), Ui.Text, Ui.Text, true);
        var ink = percent <= VeryLow ? Ui.Red : percent <= Low ? Ui.Orange : Ui.Text;
        return new BatteryLook(Level(percent), ink, ink, false);
    }

    /// <summary>
    /// The plug's colour inside the battery: black where the fill is under it (half charged or more, as the fill runs
    /// from the left past the middle), white over the empty part, so it reads either way.
    /// </summary>
    public static Color PlugInk(BatteryReading reading) => Math.Clamp(reading.Percent, 0, 100) >= 50 ? Colors.Black : Ui.Text;

    /// <summary>The charge as the notch and plate say it: "85%".</summary>
    public static string Percent(BatteryReading reading) => $"{Math.Clamp(reading.Percent, 0, 100):0}%";

    /// <summary>
    /// The battery symbol whose fill is nearest the charge. SF Symbols draw it in quarters, and the bolt only on a full
    /// one, so charging can't show its level in the symbol: the number beside it does.
    /// </summary>
    public static string Level(double percent) => percent switch
    {
        >= 88 => "battery.100percent",
        >= 63 => "battery.75percent",
        >= 38 => "battery.50percent",
        >= 13 => "battery.25percent",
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

    /// <summary>The time; the date before it when medium, as the system's own clock has it.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        if (size == WidgetSize.Large)
            return null;
        string Text()
        {
            var now = time.GetLocalNow();
            return size == WidgetSize.Medium ? $"{now:ddd d MMM}  {now:t}" : now.ToString("t");
        }
        var width = PeekKit.TextWidth(Text()) + 6;
        var label = PeekKit.Text(Text(), PeekKit.RightTextSize, Ui.Text, width);
        label.HorizontalTextAlignment = TextAlignment.Center;
        label.VerticalOptions = LayoutOptions.Center;
        kit.Follow(() => label.Text = Text());
        return new PeekPart(label, width);
    }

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

/// <summary>Every feature there is, on a plate or not: the way to whatever hasn't a place on one.</summary>
sealed class AllNotchosItem(INotches notches, CoreItemsLocalized l) : NotchItem
{
    public override string Id => "AllNotchos";
    public override string Name => l.ItemAllNotchos;
    public override string Symbol => "square.grid.3x3";
    public override Color Color => Ui.Text;
    public override string Tab => NotchTabInfo.AllTabsId;
    public override int? PlateSettingsOrder => 26;

    public override View? Plate(PlateKit kit) => kit.Tile(this, kit.Symbol(this.Symbol, this.Color), () => notches.OpenPinned(NotchTabInfo.AllTabsId));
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
