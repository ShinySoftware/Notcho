using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shiny;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Persisted preferences, on Shiny's default store: NSUserDefaults on macOS, a settings file elsewhere.
/// </summary>
public sealed class AppSettings : ChipSettings, INotchSettings
{
    /// <summary>The sample script, in the language Notcho shows: settings are made by their chip, so looked up here (see <see cref="Strings"/>).</summary>

    public const double MinTeleprompterWidth = 640;
    public const double MaxTeleprompterWidth = 1000;
    public const double MinTeleprompterHeight = 80;
    public const double MaxTeleprompterHeight = 400;

    /// <summary>
    /// What the closed notch (and the volume/brightness HUD) is painted with. Unless changed, Liquid Glass where the head
    /// has it (macOS 26 and later) and black elsewhere: left unset, so each computer synced takes its own.
    /// </summary>
    public NotchFill ClosedNotchFill
    {
        get => this.Text(nameof(this.ClosedNotchFill)) is { Length: > 0 } text ? NotchFill.Parse(text) : DefaultClosedFill;
        set => this.Set(nameof(this.ClosedNotchFill), value.Serialize());
    }

    /// <summary>The closed notch's fill until one is chosen: see <see cref="ClosedNotchFill"/>.</summary>
    public static NotchFill DefaultClosedFill => Views.Ui.Platform is { CanLiquidGlass: true } ? NotchFill.Liquid : NotchFill.Black;

    /// <summary>Forgets the closed notch's fill, so it's <see cref="DefaultClosedFill"/> again.</summary>
    public void ResetClosedNotchFill() => this.Set(nameof(this.ClosedNotchFill), "");

    /// <summary>
    /// What the open panel is painted with. Frosted glass unless changed; a head that can't blur behind its
    /// window draws the glass's tint instead. Black, once chosen, is kept as a choice like any other.
    /// </summary>
    public NotchFill OpenNotchFill
    {
        get => this.Text(nameof(this.OpenNotchFill)) is { Length: > 0 } text ? NotchFill.Parse(text) : NotchFill.Frosted;
        set => this.Set(nameof(this.OpenNotchFill), value.Serialize());
    }

    public bool UseHardwareNotch
    {
        get => this.Bool(nameof(this.UseHardwareNotch), true);
        set => this.Set(nameof(this.UseHardwareNotch), value);
    }

    public const double MaxNotchWingWidth = 160;
    public const double DefaultNotchWingWidth = 84;
    public const double MaxNotchExtraHeight = 24;

    /// <summary>
    /// How far the collapsed notch reaches out left of the camera, in points; 0 is the camera's own edge.
    /// A wish, not a promise: a wing never goes narrower than what it is showing needs.
    /// </summary>
    public double NotchLeftWidth
    {
        get => this.Double(nameof(this.NotchLeftWidth), DefaultNotchWingWidth);
        set => this.Set(nameof(this.NotchLeftWidth), Math.Clamp(Math.Round(value), 0, MaxNotchWingWidth));
    }

    /// <summary>As <see cref="NotchLeftWidth"/>, right of the camera.</summary>
    public double NotchRightWidth
    {
        get => this.Double(nameof(this.NotchRightWidth), DefaultNotchWingWidth);
        set => this.Set(nameof(this.NotchRightWidth), Math.Clamp(Math.Round(value), 0, MaxNotchWingWidth));
    }

    /// <summary>
    /// Both wings the same width, so the camera stays centred: one slider in Settings, and the wider of
    /// the two wings' content sets both.
    /// </summary>
    public bool NotchWidthsLocked
    {
        get => this.Bool(nameof(this.NotchWidthsLocked), true);
        set => this.Set(nameof(this.NotchWidthsLocked), value);
    }

    /// <summary>Points the collapsed notch hangs below the camera. At 0 it is exactly the camera's height.</summary>
    public double NotchExtraHeight
    {
        get => this.Double(nameof(this.NotchExtraHeight), 0);
        set => this.Set(nameof(this.NotchExtraHeight), Math.Clamp(Math.Round(value), 0, MaxNotchExtraHeight));
    }

    /// <summary>
    /// The displays the notch is on, by <c>NotchDisplay.Id</c>. Empty, or none of them connected, is the
    /// primary display alone. Displays picked but unplugged stay listed, so plugging one back in brings
    /// its notch back.
    /// </summary>
    public IReadOnlyList<string> NotchDisplays
    {
        get => this.List(nameof(this.NotchDisplays)) ?? [];
        set => this.Set(nameof(this.NotchDisplays), value.Distinct().ToArray());
    }

    /// <summary>
    /// The closed notch stays where it is. Unlocked, it can be dragged along the top of a display without a
    /// camera notch. Locked unless changed, so a click that slips doesn't move it.
    /// </summary>
    public bool NotchPositionLocked
    {
        get => this.Bool(nameof(this.NotchPositionLocked), true);
        set => this.Set(nameof(this.NotchPositionLocked), value);
    }

    /// <summary>
    /// Where the notch was dragged to on each display without a camera notch, as "id|fraction": the fraction
    /// of the display's width at the notch's centre. A display not listed has it centred.
    /// </summary>
    public IReadOnlyList<string> NotchPositions
    {
        get => this.List(nameof(this.NotchPositions)) ?? [];
        set => this.Set(nameof(this.NotchPositions), value.ToArray());
    }

    /// <summary>Where the notch sits on this display (see <see cref="NotchPositions"/>); 0.5, centred, when it was never moved.</summary>
    public double NotchPosition(string? displayId)
    {
        var saved = this.NotchPositions
            .Select(p => p.Split('|'))
            .Where(p => p.Length == 2 && p[0] == displayId)
            .Select(p => System.Double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0.5)
            .FirstOrDefault(0.5);
        return Math.Clamp(saved, 0, 1);
    }

    /// <summary>Remembers where the notch was dragged to on a display.</summary>
    public void SetNotchPosition(string displayId, double position)
    {
        var others = this.NotchPositions.Where(p => !p.StartsWith(displayId + "|", StringComparison.Ordinal));
        this.NotchPositions = others.Append($"{displayId}|{Math.Clamp(position, 0, 1).ToString("0.####", CultureInfo.InvariantCulture)}").ToList();
    }

    /// <summary>
    /// The open panel's strip of tabs goes along its bottom, under the tab, rather than at the top under the
    /// camera. Along the bottom unless changed.
    /// </summary>
    public bool TabStripAtBottom
    {
        get => this.Bool(nameof(this.TabStripAtBottom), true);
        set => this.Set(nameof(this.TabStripAtBottom), value);
    }

    public const double MinPanelHeight = 160;
    public const double MaxPanelHeight = 760;

    /// <summary>
    /// The open panel's height below the neck on each display where its handle was dragged, as "id|height"
    /// in points; the primary display's id is empty. One height for every tab but the Teleprompter, which
    /// has its own. A display not listed fits the panel to each tab.
    /// </summary>
    public IReadOnlyList<string> PanelHeights
    {
        get => this.List(nameof(this.PanelHeights)) ?? [];
        set => this.Set(nameof(this.PanelHeights), value.ToArray(), notify: false);
    }

    /// <summary>The panel's height on a display (see <see cref="PanelHeights"/>), or null to fit each tab.</summary>
    public double? PanelHeight(string? displayId)
    {
        var key = displayId ?? "";
        return this.PanelHeights
            .Select(p => p.Split('|'))
            .Where(p => p.Length == 2 && p[0] == key)
            .Select(p => System.Double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Clamp(v, MinPanelHeight, MaxPanelHeight) : (double?)null)
            .FirstOrDefault();
    }

    /// <summary>Remembers the panel's height on a display, or forgets it (null) so the panel fits each tab again.</summary>
    public void SetPanelHeight(string? displayId, double? height)
    {
        var key = displayId ?? "";
        var others = this.PanelHeights.Where(p => !p.StartsWith(key + "|", StringComparison.Ordinal));
        this.PanelHeights = height is { } h
            ? others.Append($"{key}|{Math.Clamp(Math.Round(h), MinPanelHeight, MaxPanelHeight).ToString(CultureInfo.InvariantCulture)}").ToList()
            : others.ToList();
    }

    public const double MinStandInNotchWidth = 40;
    public const double MinStandInCameraHeight = 24;
    public const double MaxStandInCameraHeight = 48;
    public const double MaxStandInNotchWidth = 400;

    /// <summary>
    /// On a display without a camera notch, how tall the closed notch is before any extra height, in points:
    /// the stand-in camera's height. Never less than the artwork in the left wing needs.
    /// </summary>
    public double StandInCameraHeight
    {
        get => this.Double(nameof(this.StandInCameraHeight), 32);
        set => this.Set(nameof(this.StandInCameraHeight), Math.Clamp(Math.Round(value), MinStandInCameraHeight, MaxStandInCameraHeight));
    }

    /// <summary>
    /// On a display without a camera notch, the narrowest the closed notch gets, in points. There's no camera
    /// for an empty notch to vanish into, so with nothing to show this is what there is to hover.
    /// </summary>
    public double StandInMinWidth
    {
        get => this.Double(nameof(this.StandInMinWidth), 120);
        set => this.Set(nameof(this.StandInMinWidth), Math.Clamp(Math.Round(value), MinStandInNotchWidth, MaxStandInNotchWidth));
    }

    /// <summary>
    /// What the closed notch shows, by <c>PeekItem</c> name. A new install starts with what's playing, the memory in use
    /// and the battery, and the recordings and the teleprompter, which show only while they run. Before 6.0.1 the default
    /// was what's playing and the weather (<see cref="PeekItemsBefore601"/>), which an install from then keeps
    /// (<see cref="SettlePeekItems"/>).
    /// </summary>
    public IReadOnlyList<string> PeekItems
    {
        get => this.List(nameof(this.PeekItems)) ?? ["Music", "Memory", "Battery", "VoiceRecording", "ScreenRecording", "Teleprompter"];
        set => this.Set(nameof(this.PeekItems), value.Distinct().ToArray());
    }

    /// <summary>What the closed notch showed by default before 6.0.1.</summary>
    public static readonly IReadOnlyList<string> PeekItemsBefore601 = ["Music", "Weather", "VoiceRecording", "ScreenRecording", "Teleprompter"];

    /// <summary>Whether <see cref="SettlePeekItems"/> has run here. This computer's own: never backed up or synced.</summary>
    public bool PeekItemsSettled
    {
        get => this.Bool(nameof(this.PeekItemsSettled), false);
        set => this.Set(nameof(this.PeekItemsSettled), value, notify: false);
    }

    /// <summary>
    /// Once, at the first launch that has the new default: someone who used Notcho before and never chose what the closed
    /// notch shows has the old default written down, so an update doesn't change their notch; a new install is left
    /// with the new one.
    /// </summary>
    public void SettlePeekItems()
    {
        if (this.PeekItemsSettled)
            return;
        var usedBefore = this.HasOpenedATab() || this.ToursVersion.Length > 0;
        if (usedBefore && !this.Contains(nameof(this.PeekItems)))
            this.PeekItems = PeekItemsBefore601;
        this.PeekItemsSettled = true;
    }

    /// <summary>
    /// Previews of new versions (betas, prereleases on GitHub) are offered as updates, as well as releases. Off unless
    /// turned on: a preview can be rough.
    /// </summary>
    public bool UpdatePreviews
    {
        get => this.Bool(nameof(this.UpdatePreviews), false);
        set => this.Set(nameof(this.UpdatePreviews), value);
    }

    /// <summary>
    /// A new release installs by itself, restarting Notcho, once nothing is going on that a restart would cut short (a
    /// phone on the Deck, presentation mode, AirPlay, a timer, Keep Awake; see <see cref="Notcho.Chips.IUpdateBlocker"/>),
    /// rather than asking. Off unless turned on.
    /// </summary>
    public bool UpdateAutomatically
    {
        get => this.Bool(nameof(this.UpdateAutomatically), false);
        set => this.Set(nameof(this.UpdateAutomatically), value);
    }

    /// <summary>A soft sound as the notch opens and folds away. On unless turned off.</summary>
    public bool NotchSounds
    {
        get => this.Bool(nameof(this.NotchSounds), true);
        set => this.Set(nameof(this.NotchSounds), value);
    }

    /// <summary>The notch opens on a click instead of on hover. It still folds away when the pointer leaves.</summary>
    public bool ClickToOpen
    {
        get => this.Bool(nameof(this.ClickToOpen), false);
        set => this.Set(nameof(this.ClickToOpen), value);
    }

    /// <summary>
    /// The music buttons on the closed notch, by <c>PeekMusicButton</c> name. None unless asked for, and only
    /// shown with <see cref="ClickToOpen"/>: with hovering, the notch would open before they could be clicked.
    /// </summary>
    public IReadOnlyList<string> PeekMusicButtons
    {
        get => this.List(nameof(this.PeekMusicButtons)) ?? [];
        set => this.Set(nameof(this.PeekMusicButtons), value.Distinct().ToArray());
    }

    public const double MaxHoverOpenDelay = 1500;

    /// <summary>
    /// How long the pointer has to rest on the notch before hovering opens it, in milliseconds, so passing
    /// over it on the way to the menu bar doesn't. Leaving before then calls it off.
    /// </summary>
    public double HoverOpenDelay
    {
        get => this.Double(nameof(this.HoverOpenDelay), 150);
        set => this.Set(nameof(this.HoverOpenDelay), Math.Clamp(Math.Round(value), 0, MaxHoverOpenDelay));
    }

    /// <summary>The volume slider shows along the bottom of the open notch. With one slider off, the other takes the whole width.</summary>
    public bool ShowVolumeSlider
    {
        get => this.Bool(nameof(this.ShowVolumeSlider), true);
        set => this.Set(nameof(this.ShowVolumeSlider), value);
    }

    /// <summary>The display brightness slider shows along the bottom of the open notch, where the display's brightness can be set.</summary>
    public bool ShowBrightnessSlider
    {
        get => this.Bool(nameof(this.ShowBrightnessSlider), true);
        set => this.Set(nameof(this.ShowBrightnessSlider), value);
    }

    public bool ShowVolumeHud
    {
        get => this.Bool(nameof(this.ShowVolumeHud), true);
        set => this.Set(nameof(this.ShowVolumeHud), value);
    }

    public bool ShowBrightnessHud
    {
        get => this.Bool(nameof(this.ShowBrightnessHud), true);
        set => this.Set(nameof(this.ShowBrightnessHud), value);
    }

    /// <summary>Briefly open Now Playing when the song changes, unless the panel is already open.</summary>
    public bool ShowTrackChanges
    {
        get => this.Bool(nameof(this.ShowTrackChanges), true);
        set => this.Set(nameof(this.ShowTrackChanges), value);
    }

    /// <summary>How many tabs fit on the strip at full size, beside the open tab, All tabs, the pin and Settings.</summary>
    public const int MaxStripTabs = 14;

    /// <summary>
    /// A new install's strip: the tabs most people reach for, each chip's tab saying where (see
    /// <see cref="Chips.TabOptions.StripByDefault"/>). Everything else waits in All tabs. Set as the chips start; not a setting.
    /// </summary>
    public IReadOnlyList<string> DefaultStripTabs { get; set; } = [];

    /// <summary>
    /// The favourites on the strip, by name, in the order they show (at most <see cref="MaxStripTabs"/>).
    /// A tab that isn't here is in All tabs, one click away;
    /// a tab added in an update starts there.
    /// </summary>
    /// <remarks>
    /// Never set before (an update from 2.x, or a new install): someone who'd chosen which tabs to show keeps
    /// those on the strip, in their order, up to the limit, the rest going to All tabs; a new install gets
    /// <see cref="DefaultStripTabs"/>.
    /// </remarks>
    /// <summary>Every tab there is, in strip order: for carrying a 2.x choice of tabs over. Set as the chips start; not a setting.</summary>
    public IReadOnlyList<string> AllTabIds { get; set; } = [];

    public IReadOnlyList<string> StripTabs
    {
        get
        {
            if (this.List(nameof(this.StripTabs)) is { } chosen)
                return chosen;
            var hidden = this.List(LegacyHiddenTabs);
            if (hidden == null)
                return DefaultStripTabs;
            return this.DefaultStripTabs.Concat(this.AllTabIds).Distinct().Where(t => !hidden.Contains(t)).Take(MaxStripTabs).ToList();
        }
        set => this.Set(nameof(this.StripTabs), value.Distinct().Take(MaxStripTabs).ToArray());
    }

    /// <summary>
    /// Tabs turned off, by name, from before 3.1: a tab can't be turned off any more, and one that was is in
    /// All tabs. Only read to carry a 2.x choice of tabs over to <see cref="StripTabs"/>.
    /// </summary>
    const string LegacyHiddenTabs = "HiddenTabs";

    /// <summary>
    /// Tabs shown as widgets on the desktop, by name, independently of whether the notch shows them too.
    /// None unless turned on in Settings.
    /// </summary>
    public IReadOnlyList<string> DesktopWidgets
    {
        get => this.List(nameof(this.DesktopWidgets)) ?? [];
        set => this.Set(nameof(this.DesktopWidgets), value.Distinct().ToArray());
    }

    /// <summary>
    /// Desktop widgets kept over app windows rather than behind them, by tab: pinned with the pin on each widget's header.
    /// None unless pinned.
    /// </summary>
    public IReadOnlyList<string> WidgetsOnTop
    {
        get => this.List(nameof(this.WidgetsOnTop)) ?? [];
        set => this.Set(nameof(this.WidgetsOnTop), value.Distinct().ToArray());
    }

    /// <summary>
    /// Where each desktop widget was left: its top left on the screen, in points from the top left of the
    /// primary display. Stored as "Tab|x|y".
    /// </summary>
    public IReadOnlyDictionary<string, Point> WidgetPositions
    {
        get => (this.List(nameof(this.WidgetPositions)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 3
                && System.Double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                && System.Double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            .DistinctBy(p => p[0])
            .ToDictionary(p => p[0], p => new Point(System.Double.Parse(p[1], CultureInfo.InvariantCulture), System.Double.Parse(p[2], CultureInfo.InvariantCulture)));
        set => this.Set(nameof(this.WidgetPositions), value.Select(kv => String.Create(CultureInfo.InvariantCulture, $"{kv.Key}|{Math.Round(kv.Value.X)}|{Math.Round(kv.Value.Y)}")).ToArray(), notify: false);
    }

    // ---------------------------------------------------------------------------------------------
    // The Notcho Plate
    // ---------------------------------------------------------------------------------------------

    /// <summary>The plate: a bar of tiles along an edge of the screen (the bottom, above the Dock or taskbar, unless moved). Off unless turned on.</summary>
    public bool PlateOn
    {
        get => this.Bool(nameof(this.PlateOn), false);
        set => this.Set(nameof(this.PlateOn), value);
    }

    /// <summary>
    /// The plate's tiles, by <c>PlateItem</c> name, in the order they show. Its own list, apart from the notch's:
    /// until it's set, the notch's items in the notch's order, then Keep Awake, the timer or meeting, and the clock,
    /// so turning the plate on shows something straight away.
    /// </summary>
    /// <summary>
    /// The plate's list before it's set, from the closed notch's (see <see cref="Chips.NotchItem.PlateOnByDefault"/>). Set as
    /// the chips start; not a setting.
    /// </summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<string>> PlateDefaults { get; set; } = _ => [];

    public IReadOnlyList<string> PlateItems
    {
        get => this.List(nameof(this.PlateItems)) ?? this.PlateDefaults(this.PeekItems);
        set => this.Set(nameof(this.PlateItems), value.Distinct().ToArray());
    }

    /// <summary>Where the plate sits: a <c>PlatePosition</c> name. Above the Dock unless changed.</summary>
    public PlatePosition PlatePosition
    {
        get => Enum.TryParse<PlatePosition>(this.Text(nameof(this.PlatePosition)), out var p) ? p : PlatePosition.AboveDock;
        set => this.Set(nameof(this.PlatePosition), value.ToString());
    }

    /// <summary>
    /// The edge of the desktop the plate sits along: a <c>PlateEdge</c> name. The bottom unless changed, so a plate set up
    /// before there was a choice stays where it was.
    /// </summary>
    public PlateEdge PlateEdge
    {
        get => Enum.TryParse<PlateEdge>(this.Text(nameof(this.PlateEdge)), out var e) ? e : PlateEdge.Bottom;
        set => this.Set(nameof(this.PlateEdge), value.ToString());
    }

    /// <summary>How the plate and app windows share the screen: a <c>PlateWindowMode</c> name. Windows are kept clear of it unless changed.</summary>
    public PlateWindowMode PlateWindowMode
    {
        get => Enum.TryParse<PlateWindowMode>(this.Text(nameof(this.PlateWindowMode)), out var m) ? m : PlateWindowMode.KeepClear;
        set => this.Set(nameof(this.PlateWindowMode), value.ToString());
    }

    /// <summary>How tall the plate is, its tiles scaled with it: a <c>PlateSize</c> name. Medium unless changed.</summary>
    public PlateSize PlateSize
    {
        get => Enum.TryParse<PlateSize>(this.Text(nameof(this.PlateSize)), out var s) ? s : PlateSize.Medium;
        set => this.Set(nameof(this.PlateSize), value.ToString());
    }

    /// <summary>What the plate is painted with. Frosted glass, as the open notch, unless changed.</summary>
    public NotchFill PlateFill
    {
        get => this.Text(nameof(this.PlateFill)) is { Length: > 0 } text ? NotchFill.Parse(text) : NotchFill.Frosted;
        set => this.Set(nameof(this.PlateFill), value.Serialize());
    }

    /// <summary>Each tile on a rounded card of its own; off, the tiles sit straight on the plate. On unless changed.</summary>
    public bool PlateTileBackgrounds
    {
        get => this.Bool(nameof(this.PlateTileBackgrounds), true);
        set => this.Set(nameof(this.PlateTileBackgrounds), value);
    }

    /// <summary>The display the plate is on, by id; empty for the primary display (and when the one picked isn't connected).</summary>
    public string PlateDisplay
    {
        get => this.Text(nameof(this.PlateDisplay)) ?? "";
        set => this.Set(nameof(this.PlateDisplay), value);
    }

    public const double MaxPlateDelay = 1500;

    /// <summary>Revealed at the bottom: how long the pointer rests on the edge before the plate comes up, in milliseconds.</summary>
    public double PlateShowDelay
    {
        get => this.Double(nameof(this.PlateShowDelay), 150);
        set => this.Set(nameof(this.PlateShowDelay), Math.Clamp(Math.Round(value), 0, MaxPlateDelay));
    }

    /// <summary>Revealed at the bottom: how long after the pointer leaves the plate it goes away, in milliseconds.</summary>
    public double PlateHideDelay
    {
        get => this.Double(nameof(this.PlateHideDelay), 500);
        set => this.Set(nameof(this.PlateHideDelay), Math.Clamp(Math.Round(value), 0, MaxPlateDelay));
    }

    /// <summary>The plate stays out of the way of a full-screen app or video on its display. On unless changed.</summary>
    public bool PlateHideInFullScreen
    {
        get => this.Bool(nameof(this.PlateHideInFullScreen), true);
        set => this.Set(nameof(this.PlateHideInFullScreen), value);
    }

    /// <summary>
    /// Where a floating plate was left on each display: its top left, in points from the top left of the primary
    /// display. Stored as "display|x|y".
    /// </summary>
    public IReadOnlyDictionary<string, Point> PlateFloatingPositions
    {
        get => (this.List(nameof(this.PlateFloatingPositions)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 3
                && System.Double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                && System.Double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            .DistinctBy(p => p[0])
            .ToDictionary(p => p[0], p => new Point(System.Double.Parse(p[1], CultureInfo.InvariantCulture), System.Double.Parse(p[2], CultureInfo.InvariantCulture)));
        set => this.Set(nameof(this.PlateFloatingPositions), value.Select(kv => String.Create(CultureInfo.InvariantCulture, $"{kv.Key}|{Math.Round(kv.Value.X)}|{Math.Round(kv.Value.Y)}")).ToArray(), notify: false);
    }

    /// <summary>
    /// The plates added beside today's, one line each (see <see cref="AddedPlateSettings"/>): what syncs, as
    /// <c>id|on|tile cards|hide in full screen|show delay|hide delay|tiles|fill</c>.
    /// </summary>
    public IReadOnlyList<string> AddedPlates
    {
        get => this.List(nameof(this.AddedPlates)) ?? [];
        set => this.Set(nameof(this.AddedPlates), value.ToArray());
    }

    /// <summary>Where each added plate is on this computer, as <c>id|display|edge|place|window mode|size</c>. Never synced.</summary>
    public IReadOnlyList<string> AddedPlatePlaces
    {
        get => this.List(nameof(this.AddedPlatePlaces)) ?? [];
        set => this.Set(nameof(this.AddedPlatePlaces), value.ToArray());
    }

    /// <summary>
    /// The language Notcho shows itself in, by <see cref="AppLanguage"/> code ("en", "fr", "es"); empty follows
    /// the system. Applied as the app starts, so a change shows the next time Notcho opens.
    /// </summary>
    public string Language
    {
        get => this.Text(nameof(this.Language)) ?? "";
        set => this.Set(nameof(this.Language), value);
    }

    /// <summary>Open at login has been set up on a first launch. It only happens once.</summary>
    public bool LoginItemSetUp
    {
        get => this.Bool(nameof(this.LoginItemSetUp), false);
        set => this.Set(nameof(this.LoginItemSetUp), value, notify: false);
    }

    /// <summary>The release "Don't show again" was ticked for, by version; a newer release asks again.</summary>
    public string? SkippedUpdate
    {
        get => this.Text(nameof(this.SkippedUpdate)) is { Length: > 0 } version ? version : null;
        set => this.Set(nameof(this.SkippedUpdate), value ?? "", notify: false);
    }

    /// <summary>
    /// With click to open, clicking an icon on the closed notch opens that icon's tab (the countdown opens Timer,
    /// the weather Weather); off, every click opens the tab that was open last.
    /// </summary>
    public bool PeekIconsOpenTheirTab
    {
        get => this.Bool(nameof(this.PeekIconsOpenTheirTab), true);
        set => this.Set(nameof(this.PeekIconsOpenTheirTab), value);
    }

    public string LastTab
    {
        get => this.Text(nameof(this.LastTab)) ?? "Media";
        set => this.Set(nameof(this.LastTab), value, notify: false);
    }

    /// <summary>
    /// The last few tabs opened here, most recent first (see <see cref="RecentTabList"/>), for All tabs' Recently used.
    /// The app's own bookkeeping, as <see cref="LastTab"/> is: never backed up or synced, and written without telling
    /// anyone, so opening a tab never rebuilds the notch.
    /// </summary>
    public IReadOnlyList<string> RecentTabs
    {
        get => this.List(nameof(this.RecentTabs)) ?? [];
        set => this.Set(nameof(this.RecentTabs), RecentTabList.Trim(value), notify: false);
    }

    /// <summary>Has a tab ever been opened here: someone who has used Notcho before, not a first run.</summary>
    public bool HasOpenedATab() => this.Contains(nameof(this.LastTab));

    /// <summary>
    /// The Settings window's size when it last closed or was resized, as "1040x760" in points; read through
    /// <see cref="SettingsLayout.Restore"/>, which keeps it within what the window allows. Not backed up: it fits this
    /// computer's displays.
    /// </summary>
    public string SettingsWindowSize
    {
        get => this.Text(nameof(this.SettingsWindowSize)) ?? "";
        set => this.Set(nameof(this.SettingsWindowSize), value, notify: false);
    }

    /// <summary>The tours that have been shown (or skipped), by run key. Not backed up: what this computer has seen.</summary>
    public IReadOnlyList<string> ToursSeen
    {
        get => this.List(nameof(this.ToursSeen)) ?? [];
        set => this.Set(nameof(this.ToursSeen), value.ToArray(), notify: false);
    }

    /// <summary>
    /// Tours start by themselves: what's new after an update, and a chip's tour the first time its tab opens. Off,
    /// they only run from Settings ▸ General ▸ Tours.
    /// </summary>
    public bool ToursAutomatic
    {
        get => this.Bool(nameof(this.ToursAutomatic), true);
        set => this.Set(nameof(this.ToursAutomatic), value);
    }

    /// <summary>
    /// What the person picked on the Get started tab (<see cref="Chips.GuideGoals"/>); null until they've picked, when the
    /// tab asks. Not backed up: what this computer has been set up for.
    /// </summary>
    public IReadOnlyList<string>? GuideGoals
    {
        get => this.List(nameof(this.GuideGoals));
        set => this.Set(nameof(this.GuideGoals), value?.ToArray());
    }

    /// <summary>The Get started steps that have been tried, by id: done for good. Not backed up, with the goals.</summary>
    public IReadOnlyList<string> GuideDone
    {
        get => this.List(nameof(this.GuideDone)) ?? [];
        set => this.Set(nameof(this.GuideDone), value.ToArray());
    }

    /// <summary>
    /// Get started has been put on this computer's strip once (a new install's strip starts with it; someone updating
    /// is given it at their first start), so taking it off is never undone.
    /// </summary>
    public bool GuideOffered
    {
        get => this.Bool(nameof(this.GuideOffered), false);
        set => this.Set(nameof(this.GuideOffered), value, notify: false);
    }

    /// <summary>
    /// The first-run setup window: <see cref="GuideService.FirstSetupPending"/> from a new install's first start until
    /// it's finished or cancelled (it opens again at every start until then, and holds the update check), then
    /// <see cref="GuideService.FirstSetupDone"/>; empty until decided, which someone updating is at once.
    /// </summary>
    public string GuideFirstSetup
    {
        get => this.Text(nameof(this.GuideFirstSetup)) ?? "";
        set => this.Set(nameof(this.GuideFirstSetup), value, notify: false);
    }

    /// <summary>The version the setup window last ran for (or was skipped at); empty before it existed.</summary>
    public string GuideSetupVersion
    {
        get => this.Text(nameof(this.GuideSetupVersion)) ?? "";
        set => this.Set(nameof(this.GuideSetupVersion), value, notify: false);
    }

    /// <summary>The version whose what's-new was last shown; empty before tours existed.</summary>
    public string ToursVersion
    {
        get => this.Text(nameof(this.ToursVersion)) ?? "";
        set => this.Set(nameof(this.ToursVersion), value, notify: false);
    }

    // ---------------------------------------------------------------------------------------------
    // The top plate
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// How wide the plate at the top is on each display, as <c>id|share</c>: 0 (just the notch, as it is unless changed) to
    /// 1 (the whole top of the screen).
    /// </summary>
    public IReadOnlyList<string> TopPlateWidths
    {
        get => this.List(nameof(this.TopPlateWidths)) ?? [];
        set => this.Set(nameof(this.TopPlateWidths), value.ToArray());
    }

    /// <summary>How wide the top plate is on this display (see <see cref="TopPlateWidths"/>).</summary>
    public double TopPlateWidth(string? displayId)
    {
        var saved = this.TopPlateWidths
            .Select(p => p.Split('|'))
            .Where(p => p.Length == 2 && p[0] == (displayId ?? ""))
            .Select(p => System.Double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0)
            .FirstOrDefault();
        return Math.Clamp(saved, 0, 1);
    }

    public void SetTopPlateWidth(string? displayId, double share)
    {
        var id = displayId ?? "";
        var others = this.TopPlateWidths.Where(p => !p.StartsWith(id + "|", StringComparison.Ordinal));
        this.TopPlateWidths = others.Append($"{id}|{Math.Clamp(share, 0, 1).ToString("0.###", CultureInfo.InvariantCulture)}").ToList();
    }

    /// <summary>How the top plate is drawn on each display, as <c>id|style</c>: solid on one without a line.</summary>
    public IReadOnlyList<string> TopPlateStyles
    {
        get => this.List(nameof(this.TopPlateStyles)) ?? [];
        set => this.Set(nameof(this.TopPlateStyles), value.ToArray());
    }

    /// <summary>How the top plate is drawn on this display (see <see cref="TopPlateStyles"/>).</summary>
    public TopPlateStyle TopPlateStyle(string? displayId) => this.TopPlateStyles
        .Select(p => p.Split('|'))
        .Where(p => p.Length == 2 && p[0] == (displayId ?? ""))
        .Select(p => Enum.TryParse<TopPlateStyle>(p[1], out var style) ? style : Services.TopPlateStyle.Solid)
        .FirstOrDefault(Services.TopPlateStyle.Solid);

    public void SetTopPlateStyle(string? displayId, TopPlateStyle style)
    {
        var id = displayId ?? "";
        this.TopPlateStyles = this.TopPlateStyles.Where(p => !p.StartsWith(id + "|", StringComparison.Ordinal)).Append($"{id}|{style}").ToList();
    }

    /// <summary>The shortcuts Settings offers for <see cref="TopPlateAsideKey"/>.</summary>
    public static readonly IReadOnlyList<string> TopPlateAsideKeys = ["Control+Option+Command+P", "Control+Option+Command+Up"];

    /// <summary>The shortcut that moves the top plate aside and brings it back (<see cref="KeyShortcuts"/>), or empty for none.</summary>
    public string TopPlateAsideKey
    {
        get => this.Text(nameof(this.TopPlateAsideKey)) ?? "";
        set => this.Set(nameof(this.TopPlateAsideKey), value);
    }

    /// <summary>
    /// The top plate takes the place of the menu bar (macOS): the system hides its own (its "Automatically hide and show the
    /// menu bar") while Notcho runs, and pushing up past the plate brings it down. On this computer only.
    /// </summary>
    public bool TopPlateIsMenuBar
    {
        get => this.Bool(nameof(this.TopPlateIsMenuBar), false);
        set => this.Set(nameof(this.TopPlateIsMenuBar), value);
    }

    /// <summary>
    /// Notcho turned the system's menu bar hiding on for <see cref="TopPlateIsMenuBar"/>, so it's Notcho's to turn off again
    /// (at quit, or once the plate stops being the menu bar). False when it was already on: that was the person's own.
    /// </summary>
    public bool TopPlateHidMenuBar
    {
        get => this.Bool(nameof(this.TopPlateHidMenuBar), false);
        set => this.Set(nameof(this.TopPlateHidMenuBar), value, notify: false);
    }

    /// <summary>
    /// While the plate is the menu bar, windows that would go under it are moved down to start below it (macOS gives them the
    /// top of the screen once its menu bar hides itself).
    /// </summary>
    public bool TopPlateKeepsWindowsClear
    {
        get => this.Bool(nameof(this.TopPlateKeepsWindowsClear), true);
        set => this.Set(nameof(this.TopPlateKeepsWindowsClear), value);
    }

    /// <summary>The widgets on the top plate, either side of the notch (see <see cref="TopPlateWidgetSetting"/>).</summary>
    public IReadOnlyList<TopPlateWidgetSetting> TopPlateWidgets
    {
        get => this.List(nameof(this.TopPlateWidgets)) is { } lines ? TopPlateWidgetSetting.Parse(lines) : TopPlateWidgetSetting.Defaults(this.PeekItems);
        set => this.Set(nameof(this.TopPlateWidgets), value.Select(w => w.ToString()).ToArray());
    }

    /// <summary>
    /// Left out of a backup: what you've made rather than chosen (tasks, the clipboard, the tape, the
    /// tray's files - which name files on this computer only), and the app's own bookkeeping.
    /// </summary>
    static readonly HashSet<string> NotBackedUp =
    [
        nameof(LoginItemSetUp), nameof(SkippedUpdate), nameof(LastTab), nameof(RecentTabs), nameof(ToursSeen), nameof(ToursVersion), nameof(GuideGoals), nameof(GuideDone), nameof(GuideOffered), nameof(GuideSetupVersion), nameof(GuideFirstSetup), nameof(PeekItemsSettled), nameof(WidgetPositions), nameof(PlateFloatingPositions), nameof(PlateDisplay),
        nameof(SettingsWindowSize), nameof(TopPlateHidMenuBar)
    ];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>
    /// Backed up but never synced: what fits this computer's notch and displays (the notch's size and place on each, the
    /// stand-in's size where there's none, the panel's height), the widgets on its desktop, where and how big its plate is,
    /// and which chips it keeps out of Settings sync.
    /// </summary>
    static readonly HashSet<string> NotSynced =
    [
        nameof(UseHardwareNotch), nameof(NotchLeftWidth), nameof(NotchRightWidth), nameof(NotchWidthsLocked), nameof(NotchExtraHeight),
        nameof(NotchDisplays), nameof(NotchPositionLocked), nameof(NotchPositions), nameof(PanelHeights), nameof(StandInCameraHeight),
        nameof(StandInMinWidth), nameof(DesktopWidgets), nameof(WidgetsOnTop), nameof(PlatePosition), nameof(PlateEdge), nameof(PlateWindowMode), nameof(PlateSize),
        nameof(TopPlateWidths), nameof(TopPlateStyles), nameof(AddedPlatePlaces), nameof(SettingsSyncOff),
        nameof(TopPlateIsMenuBar), nameof(TopPlateHidMenuBar), nameof(TopPlateKeepsWindowsClear)
    ];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>
    /// The chips whose settings Settings sync leaves on this computer, by id: every other chip's travel. Kept as the ones
    /// turned off, so a chip added later syncs from the start.
    /// </summary>
    public IReadOnlyList<string> SettingsSyncOff
    {
        get => this.List(nameof(this.SettingsSyncOff)) ?? [];
        set => this.Set(nameof(this.SettingsSyncOff), value.ToArray());
    }
}
