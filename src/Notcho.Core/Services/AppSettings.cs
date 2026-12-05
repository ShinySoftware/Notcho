using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shiny;
using Shiny.Extensions.Stores;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Persisted preferences, on Shiny's default store: NSUserDefaults on macOS, a settings file elsewhere.
/// </summary>
[Singleton]
public sealed class AppSettings
{
    readonly IKeyValueStore store;
    /// <summary>The sample script and the reasons a backup is turned away, in the language Notcho shows.</summary>
    readonly AppSettingsLocalized l;

    public AppSettings(IKeyValueStore store, Notcho.Services.AppSettingsLocalized l)
    {
        this.store = store;
        this.l = l;
    }

    /// <summary>A setting the user controls changed. The argument is the setting's name.</summary>
    public event EventHandler<string>? Changed;

    public string TeleprompterScript
    {
        get => this.Text(nameof(this.TeleprompterScript)) ?? this.l.DefaultScript;
        set => this.Set(nameof(this.TeleprompterScript), value);
    }

    /// <summary>Points scrolled per second.</summary>
    public double TeleprompterSpeed
    {
        get => this.Double(nameof(this.TeleprompterSpeed), 28);
        set => this.Set(nameof(this.TeleprompterSpeed), Math.Clamp(value, 5, 200));
    }

    public double TeleprompterFontSize
    {
        get => this.Double(nameof(this.TeleprompterFontSize), 20);
        set => this.Set(nameof(this.TeleprompterFontSize), Math.Clamp(value, 12, 48));
    }

    public const double MinTeleprompterWidth = 640;
    public const double MaxTeleprompterWidth = 1000;
    public const double MinTeleprompterHeight = 80;
    public const double MaxTeleprompterHeight = 400;

    /// <summary>
    /// The panel's width while the Teleprompter tab shows, in points. At the minimum it is every other
    /// tab's width; any wider and the panel grows sideways for the teleprompter only.
    /// </summary>
    public double TeleprompterWidth
    {
        get => this.Double(nameof(this.TeleprompterWidth), MinTeleprompterWidth);
        set => this.Set(nameof(this.TeleprompterWidth), Math.Clamp(Math.Round(value), MinTeleprompterWidth, MaxTeleprompterWidth));
    }

    /// <summary>How much of the script shows at once: the height of the scrolling text, in points.</summary>
    public double TeleprompterHeight
    {
        get => this.Double(nameof(this.TeleprompterHeight), 150);
        set => this.Set(nameof(this.TeleprompterHeight), Math.Clamp(Math.Round(value), MinTeleprompterHeight, MaxTeleprompterHeight));
    }

    /// <summary>
    /// Offer to follow the reader's voice with speech-to-text: a microphone button on the teleprompter that
    /// scrolls with the words as they're said and marks the one being read. Off unless asked for.
    /// </summary>
    public bool TeleprompterFollowVoice
    {
        get => this.Bool(nameof(this.TeleprompterFollowVoice), false);
        set => this.Set(nameof(this.TeleprompterFollowVoice), value);
    }

    /// <summary>What the closed notch (and the volume/brightness HUD) is painted with. Black unless changed.</summary>
    public NotchFill ClosedNotchFill
    {
        get => NotchFill.Parse(this.Text(nameof(this.ClosedNotchFill)));
        set => this.Set(nameof(this.ClosedNotchFill), value.Serialize());
    }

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
    /// What the closed notch shows, by <c>PeekItem</c> name. What's playing and the weather unless changed;
    /// the system readings only when asked for, since they keep the app sampling every second.
    /// </summary>
    public IReadOnlyList<string> PeekItems
    {
        get => this.List(nameof(this.PeekItems)) ?? ["Music", "Weather", "VoiceRecording", "ScreenRecording", "Teleprompter"];
        set => this.Set(nameof(this.PeekItems), value.Distinct().ToArray());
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

    /// <summary>A new install's strip: the tabs most people reach for. Everything else waits in All tabs.</summary>
    public static readonly IReadOnlyList<string> DefaultStripTabs =
    [
        nameof(NotchTab.Media), nameof(NotchTab.Deck), nameof(NotchTab.Weather), nameof(NotchTab.Calendar), nameof(NotchTab.Stats),
        nameof(NotchTab.Tray), nameof(NotchTab.Calculator), nameof(NotchTab.Timer), nameof(NotchTab.Share), nameof(NotchTab.Passwords)
    ];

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
    public IReadOnlyList<string> StripTabs
    {
        get
        {
            if (this.List(nameof(this.StripTabs)) is { } chosen)
                return chosen;
            var hidden = this.List(LegacyHiddenTabs);
            if (hidden == null)
                return DefaultStripTabs;
            return NotchTabInfo.All.Select(t => t.Tab.ToString()).Where(t => !hidden.Contains(t)).Take(MaxStripTabs).ToList();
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

    /// <summary>The plate: a bar of tiles along the bottom of the screen, above the Dock or taskbar. Off unless turned on.</summary>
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
    public IReadOnlyList<string> PlateItems
    {
        get => this.List(nameof(this.PlateItems)) ?? Views.PlateItemInfo.Defaults(this.PeekItems);
        set => this.Set(nameof(this.PlateItems), value.Distinct().ToArray());
    }

    /// <summary>Where the plate sits: a <c>PlatePosition</c> name. Above the Dock unless changed.</summary>
    public PlatePosition PlatePosition
    {
        get => Enum.TryParse<PlatePosition>(this.Text(nameof(this.PlatePosition)), out var p) ? p : PlatePosition.AboveDock;
        set => this.Set(nameof(this.PlatePosition), value.ToString());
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

    // ---------------------------------------------------------------------------------------------
    // Dictation
    // ---------------------------------------------------------------------------------------------

    /// <summary>Dictation: hold a key in any app, speak, let go, and the words are typed there. Off unless turned on.</summary>
    public bool VoiceTypingOn
    {
        get => this.Bool(nameof(this.VoiceTypingOn), false);
        set => this.Set(nameof(this.VoiceTypingOn), value);
    }

    /// <summary>The key Dictation is held on, by <c>KeyBinding</c> name; empty for the platform's default.</summary>
    public string VoiceTypingKey
    {
        get => this.Text(nameof(this.VoiceTypingKey)) ?? "";
        set => this.Set(nameof(this.VoiceTypingKey), value);
    }

    /// <summary>A double tap of the key starts hands-free listening, until the key is pressed again. On unless turned off.</summary>
    public bool VoiceTypingDoubleTap
    {
        get => this.Bool(nameof(this.VoiceTypingDoubleTap), true);
        set => this.Set(nameof(this.VoiceTypingDoubleTap), value);
    }

    /// <summary>How the text goes in: an <c>InsertMethod</c> name. Pasted unless changed.</summary>
    public string VoiceTypingInsert
    {
        get => this.Text(nameof(this.VoiceTypingInsert)) ?? "Paste";
        set => this.Set(nameof(this.VoiceTypingInsert), value);
    }

    /// <summary>After pasting, what was on the clipboard is put back. On unless turned off.</summary>
    public bool VoiceTypingRestoreClipboard
    {
        get => this.Bool(nameof(this.VoiceTypingRestoreClipboard), true);
        set => this.Set(nameof(this.VoiceTypingRestoreClipboard), value);
    }

    /// <summary>"Um", "uh" and the like are taken out. On unless turned off.</summary>
    public bool VoiceTypingFillers
    {
        get => this.Bool(nameof(this.VoiceTypingFillers), true);
        set => this.Set(nameof(this.VoiceTypingFillers), value);
    }

    /// <summary>A space goes after the text, so the next dictation doesn't run on. On unless turned off.</summary>
    public bool VoiceTypingSpaceAfter
    {
        get => this.Bool(nameof(this.VoiceTypingSpaceAfter), true);
        set => this.Set(nameof(this.VoiceTypingSpaceAfter), value);
    }

    /// <summary>A soft sound when listening starts and when the text has gone in. On unless turned off.</summary>
    public bool VoiceTypingSounds
    {
        get => this.Bool(nameof(this.VoiceTypingSounds), true);
        set => this.Set(nameof(this.VoiceTypingSounds), value);
    }

    /// <summary>Words and phrases replaced in dictated text, "from|to" each (see <c>VoiceTypingText</c>).</summary>
    public IReadOnlyList<string> VoiceTypingReplacements
    {
        get => this.List(nameof(this.VoiceTypingReplacements)) ?? [];
        set => this.Set(nameof(this.VoiceTypingReplacements), value.ToArray());
    }

    /// <summary>The last dictations, newest first: kept on this computer only, and never backed up.</summary>
    public IReadOnlyList<string> VoiceTypingRecent
    {
        get => this.List(nameof(this.VoiceTypingRecent)) ?? [];
        set => this.Set(nameof(this.VoiceTypingRecent), value.ToArray(), notify: false);
    }

    /// <summary>The task list, as JSON (see <see cref="TasksService"/>).</summary>
    public string? Tasks
    {
        get => this.Text(nameof(this.Tasks));
        set => this.Set(nameof(this.Tasks), value ?? "", notify: false);
    }

    /// <summary>The clipboard history, as JSON (see <see cref="ClipboardService"/>).</summary>
    public string? ClipboardHistory
    {
        get => this.Text(nameof(this.ClipboardHistory));
        set => this.Set(nameof(this.ClipboardHistory), value ?? "", notify: false);
    }

    /// <summary>The Clipboard tab's chip: a <c>ClipboardFilter</c> name.</summary>
    public string ClipboardFilter
    {
        get => this.Text(nameof(this.ClipboardFilter)) ?? nameof(Services.ClipboardFilter.All);
        set => this.Set(nameof(this.ClipboardFilter), value, notify: false);
    }

    /// <summary>The calculator's tape of finished sums, as JSON (see <see cref="CalculatorService"/>).</summary>
    public string? CalculatorTape
    {
        get => this.Text(nameof(this.CalculatorTape));
        set => this.Set(nameof(this.CalculatorTape), value ?? "", notify: false);
    }

    /// <summary>The calculator groups thousands (1,234,567) the way the region does.</summary>
    public bool CalculatorGroupDigits
    {
        get => this.Bool(nameof(this.CalculatorGroupDigits), true);
        set => this.Set(nameof(this.CalculatorGroupDigits), value);
    }

    /// <summary>The Units tab's quantity (Length, Mass…), the unit typed in and the number, as last left.</summary>
    public string UnitsQuantity
    {
        get => this.Text(nameof(this.UnitsQuantity)) ?? "Length";
        set => this.Set(nameof(this.UnitsQuantity), value, notify: false);
    }

    public string UnitsFrom
    {
        get => this.Text(nameof(this.UnitsFrom)) ?? "";
        set => this.Set(nameof(this.UnitsFrom), value, notify: false);
    }

    public string UnitsValue
    {
        get => this.Text(nameof(this.UnitsValue)) ?? "1";
        set => this.Set(nameof(this.UnitsValue), value, notify: false);
    }

    /// <summary>The quality last chosen on the Converter tab (High, Medium or Low), which files dropped next start with.</summary>
    public string ConverterQuality
    {
        get => this.Text(nameof(this.ConverterQuality)) ?? "High";
        set => this.Set(nameof(this.ConverterQuality), value, notify: false);
    }

    // The Capture tab's choices, as last left. Bookkeeping the tab writes itself: the tab hears of changes from
    // CaptureService, so none of them notify.

    /// <summary>Screenshot or Record (<see cref="Platform.CaptureMode"/>).</summary>
    public string CaptureMode
    {
        get => this.Text(nameof(this.CaptureMode)) ?? "Screenshot";
        set => this.Set(nameof(this.CaptureMode), value, notify: false);
    }

    /// <summary>What a recording becomes: Movie or Gif.</summary>
    public string CaptureOutput
    {
        get => this.Text(nameof(this.CaptureOutput)) ?? "Movie";
        set => this.Set(nameof(this.CaptureOutput), value, notify: false);
    }

    /// <summary>The display a whole screen is captured from, by id; empty for the primary.</summary>
    public string CaptureDisplay
    {
        get => this.Text(nameof(this.CaptureDisplay)) ?? "";
        set => this.Set(nameof(this.CaptureDisplay), value, notify: false);
    }

    public bool CaptureCursor
    {
        get => this.Bool(nameof(this.CaptureCursor), true);
        set => this.Set(nameof(this.CaptureCursor), value, notify: false);
    }

    public bool CaptureSystemAudio
    {
        get => this.Bool(nameof(this.CaptureSystemAudio), false);
        set => this.Set(nameof(this.CaptureSystemAudio), value, notify: false);
    }

    public bool CaptureMicrophone
    {
        get => this.Bool(nameof(this.CaptureMicrophone), false);
        set => this.Set(nameof(this.CaptureMicrophone), value, notify: false);
    }

    /// <summary>Seconds counted down before a capture, once the area or window is picked: 0, 3, 5 or 10.</summary>
    public double CaptureDelay
    {
        get => this.Double(nameof(this.CaptureDelay), 0);
        set => this.Set(nameof(this.CaptureDelay), Math.Clamp(value, 0, 10), notify: false);
    }

    /// <summary>The folder captures are saved to; empty for where the system saves its own screenshots (see <see cref="CaptureFiles.Folder"/>).</summary>
    public string CaptureFolder
    {
        get => this.Text(nameof(this.CaptureFolder)) ?? "";
        set => this.Set(nameof(this.CaptureFolder), value, notify: false);
    }

    /// <summary>The latest captures' paths, newest first.</summary>
    public IReadOnlyList<string> CaptureRecent
    {
        get => this.List(nameof(this.CaptureRecent)) ?? [];
        set => this.Set(nameof(this.CaptureRecent), value.ToArray(), notify: false);
    }

    /// <summary>
    /// The Translation tab's languages, as last left, by <see cref="TranslationLanguage.Code"/>: from
    /// ("auto" works it out from the text) and into. The text itself is never kept.
    /// </summary>
    public string TranslationFrom
    {
        get => this.Text(nameof(this.TranslationFrom)) ?? TranslationLanguage.AutoCode;
        set => this.Set(nameof(this.TranslationFrom), value, notify: false);
    }

    /// <summary>Spanish until changed, or English for someone whose own language is Spanish.</summary>
    public string TranslationTo
    {
        get => this.Text(nameof(this.TranslationTo)) ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es" ? "en" : "es");
        set => this.Set(nameof(this.TranslationTo), value, notify: false);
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

    /// <summary>Phones, tablets and Macs can mirror their screen to Notcho: it's advertised on the network while on.</summary>
    public bool AirPlayEnabled
    {
        get => this.Bool(nameof(this.AirPlayEnabled), false);
        set => this.Set(nameof(this.AirPlayEnabled), value);
    }

    /// <summary>The name devices list the receiver under. Not the computer's name, which macOS's own receiver already uses.</summary>
    public string AirPlayName
    {
        get => this.Text(nameof(this.AirPlayName)) is { Length: > 0 } name ? name : "Notcho";
        set => this.Set(nameof(this.AirPlayName), value.Trim());
    }

    /// <summary>The display offered to devices, which is what they encode at: "720", "1080", "1440" or "2160" (4K, H.265).</summary>
    public string AirPlayResolution
    {
        get => this.Text(nameof(this.AirPlayResolution)) is { } value && value is "720" or "1080" or "1440" or "2160" ? value : "1080";
        set => this.Set(nameof(this.AirPlayResolution), value);
    }

    /// <summary>A device has to type a code shown on this computer before it can mirror.</summary>
    public bool AirPlayRequireCode
    {
        get => this.Bool(nameof(this.AirPlayRequireCode), false);
        set => this.Set(nameof(this.AirPlayRequireCode), value);
    }

    /// <summary>New device windows float over every other window.</summary>
    public bool AirPlayKeepOnTop
    {
        get => this.Bool(nameof(this.AirPlayKeepOnTop), false);
        set => this.Set(nameof(this.AirPlayKeepOnTop), value, notify: false);
    }

    /// <summary>Recordings are the device's own stream (Original) or re-encoded onto a canvas (Canvas).</summary>
    public string AirPlayRecordingMode
    {
        get => this.Text(nameof(this.AirPlayRecordingMode)) is "Canvas" ? "Canvas" : "Original";
        set => this.Set(nameof(this.AirPlayRecordingMode), value);
    }

    /// <summary>The canvas recordings are letterboxed onto: "1920x1080", "1080x1920", "1280x720" or "1080x1080".</summary>
    public string AirPlayCanvas
    {
        get => this.Text(nameof(this.AirPlayCanvas)) is { } value && value is "1920x1080" or "1080x1920" or "1280x720" or "1080x1080" ? value : "1920x1080";
        set => this.Set(nameof(this.AirPlayCanvas), value);
    }

    /// <summary>The canvas's colour, "#RRGGBB".</summary>
    public string AirPlayBackground
    {
        get => this.Text(nameof(this.AirPlayBackground)) is { Length: 7 } value && value[0] == '#' ? value : "#000000";
        set => this.Set(nameof(this.AirPlayBackground), value);
    }

    /// <summary>The virtual displays there when Notcho last changed them, one line each (see <see cref="VirtualDisplayPlan"/>), made again at start.</summary>
    public IReadOnlyList<string> VirtualDisplays
    {
        get => this.List(nameof(this.VirtualDisplays)) ?? [];
        set => this.Set(nameof(this.VirtualDisplays), value.ToArray(), notify: false);
    }

    /// <summary>The virtual displays are made again when Notcho starts.</summary>
    public bool VirtualDisplaysBringBack
    {
        get => this.Bool(nameof(this.VirtualDisplaysBringBack), true);
        set => this.Set(nameof(this.VirtualDisplaysBringBack), value);
    }

    /// <summary>A virtual display's window floats over everything.</summary>
    public bool VirtualDisplayKeepOnTop
    {
        get => this.Bool(nameof(this.VirtualDisplayKeepOnTop), false);
        set => this.Set(nameof(this.VirtualDisplayKeepOnTop), value, notify: false);
    }

    /// <summary>The devices that have typed the connection code, by their public keys (hex): they aren't asked again.</summary>
    public IReadOnlyList<string> AirPlayPairedDevices
    {
        get => this.List(nameof(this.AirPlayPairedDevices)) ?? [];
        set => this.Set(nameof(this.AirPlayPairedDevices), value.ToArray(), notify: false);
    }

    /// <summary>The folder the Share tab shares. Empty until one is chosen.</summary>
    public string ShareFolder
    {
        get => this.Text(nameof(this.ShareFolder)) ?? "";
        set => this.Set(nameof(this.ShareFolder), value, notify: false);
    }

    /// <summary>People the folder is shared with can upload, make folders and delete, not only download.</summary>
    public bool ShareAllowWrite
    {
        get => this.Bool(nameof(this.ShareAllowWrite), false);
        set => this.Set(nameof(this.ShareAllowWrite), value, notify: false);
    }

    /// <summary>The share asks for an access code before showing the folder.</summary>
    public bool ShareUseCode
    {
        get => this.Bool(nameof(this.ShareUseCode), true);
        set => this.Set(nameof(this.ShareUseCode), value, notify: false);
    }

    /// <summary>The access code, kept so a code already handed out goes on working. Not backed up.</summary>
    public string ShareCode
    {
        get => this.Text(nameof(this.ShareCode)) ?? "";
        set => this.Set(nameof(this.ShareCode), value, notify: false);
    }

    /// <summary>Who may send files to this Notcho from another one nearby (Notcho Drop). Off stops advertising too.</summary>
    public DropReceiving DropReceiving
    {
        get => Enum.TryParse<DropReceiving>(this.Text(nameof(this.DropReceiving)), out var r) ? r : DropReceiving.Everyone;
        set => this.Set(nameof(this.DropReceiving), value.ToString());
    }

    /// <summary>The name other Notchos list this one by; empty for the computer's name. Not backed up.</summary>
    public string DropName
    {
        get => this.Text(nameof(this.DropName)) ?? "";
        set => this.Set(nameof(this.DropName), value);
    }

    /// <summary>Where received files are saved; empty for Downloads. Not backed up.</summary>
    public string DropFolder
    {
        get => this.Text(nameof(this.DropFolder)) ?? "";
        set => this.Set(nameof(this.DropFolder), value);
    }

    /// <summary>
    /// Machines whose files are accepted without asking, as "fingerprint|name|trusted (unix seconds)". Matched on
    /// the fingerprint of their Drop certificate, never the name. Not backed up: trust is this computer's.
    /// </summary>
    public IReadOnlyList<string> DropTrusted
    {
        get => this.List(nameof(this.DropTrusted)) ?? [];
        set => this.Set(nameof(this.DropTrusted), value.ToArray());
    }

    /// <summary>The Passwords tab's options, as last left. The passwords themselves are never kept.</summary>
    public int PasswordLength
    {
        get => (int)this.Double(nameof(this.PasswordLength), 20);
        set => this.Set(nameof(this.PasswordLength), (double)Math.Clamp(value, PasswordService.MinLength, PasswordService.MaxLength), notify: false);
    }

    public bool PasswordAvoidLookAlikes
    {
        get => this.Bool(nameof(this.PasswordAvoidLookAlikes), false);
        set => this.Set(nameof(this.PasswordAvoidLookAlikes), value, notify: false);
    }

    /// <summary>Characters the Passwords tab never uses, whatever kinds are turned on.</summary>
    public string PasswordExcluded
    {
        get => this.Text(nameof(this.PasswordExcluded)) ?? "";
        set => this.Set(nameof(this.PasswordExcluded), value, notify: false);
    }

    public bool PasswordUppercase
    {
        get => this.Bool(nameof(this.PasswordUppercase), true);
        set => this.Set(nameof(this.PasswordUppercase), value, notify: false);
    }

    public bool PasswordLowercase
    {
        get => this.Bool(nameof(this.PasswordLowercase), true);
        set => this.Set(nameof(this.PasswordLowercase), value, notify: false);
    }

    public bool PasswordDigits
    {
        get => this.Bool(nameof(this.PasswordDigits), true);
        set => this.Set(nameof(this.PasswordDigits), value, notify: false);
    }

    public bool PasswordSymbols
    {
        get => this.Bool(nameof(this.PasswordSymbols), true);
        set => this.Set(nameof(this.PasswordSymbols), value, notify: false);
    }

    public int PasswordUppercaseMin
    {
        get => (int)this.Double(nameof(this.PasswordUppercaseMin), 1);
        set => this.Set(nameof(this.PasswordUppercaseMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    public int PasswordLowercaseMin
    {
        get => (int)this.Double(nameof(this.PasswordLowercaseMin), 1);
        set => this.Set(nameof(this.PasswordLowercaseMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    public int PasswordDigitsMin
    {
        get => (int)this.Double(nameof(this.PasswordDigitsMin), 1);
        set => this.Set(nameof(this.PasswordDigitsMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    public int PasswordSymbolsMin
    {
        get => (int)this.Double(nameof(this.PasswordSymbolsMin), 1);
        set => this.Set(nameof(this.PasswordSymbolsMin), (double)Math.Clamp(value, 0, PasswordService.MaxCount), notify: false);
    }

    // Each kind's count is "exactly" rather than "at least".
    public bool PasswordUppercaseExact
    {
        get => this.Bool(nameof(this.PasswordUppercaseExact), false);
        set => this.Set(nameof(this.PasswordUppercaseExact), value, notify: false);
    }

    public bool PasswordLowercaseExact
    {
        get => this.Bool(nameof(this.PasswordLowercaseExact), false);
        set => this.Set(nameof(this.PasswordLowercaseExact), value, notify: false);
    }

    public bool PasswordDigitsExact
    {
        get => this.Bool(nameof(this.PasswordDigitsExact), false);
        set => this.Set(nameof(this.PasswordDigitsExact), value, notify: false);
    }

    public bool PasswordSymbolsExact
    {
        get => this.Bool(nameof(this.PasswordSymbolsExact), false);
        set => this.Set(nameof(this.PasswordSymbolsExact), value, notify: false);
    }

    /// <summary>The calculator's tape of recent sums shows beside the keypad.</summary>
    public bool CalculatorShowTape
    {
        get => this.Bool(nameof(this.CalculatorShowTape), true);
        set => this.Set(nameof(this.CalculatorShowTape), value);
    }

    /// <summary>Every answer goes on the clipboard as = is pressed, ready to paste.</summary>
    public bool CalculatorCopyOnEquals
    {
        get => this.Bool(nameof(this.CalculatorCopyOnEquals), false);
        set => this.Set(nameof(this.CalculatorCopyOnEquals), value);
    }

    /// <summary>While keeping awake, the screen stays on too, rather than only the computer.</summary>
    public bool AwakeKeepDisplayOn
    {
        get => this.Bool(nameof(this.AwakeKeepDisplayOn), true);
        set => this.Set(nameof(this.AwakeKeepDisplayOn), value);
    }

    /// <summary>Start keeping awake, until it's stopped, whenever the app opens.</summary>
    public bool AwakeOnLaunch
    {
        get => this.Bool(nameof(this.AwakeOnLaunch), false);
        set => this.Set(nameof(this.AwakeOnLaunch), value);
    }

    /// <summary>A cup on the closed notch while keeping awake.</summary>
    public bool AwakeShowInPeek
    {
        get => this.Bool(nameof(this.AwakeShowInPeek), true);
        set => this.Set(nameof(this.AwakeShowInPeek), value);
    }

    /// <summary>The microphone voice notes record from, by its device id; null is the system default.</summary>
    public string? VoiceNoteInput
    {
        get => this.Text(nameof(this.VoiceNoteInput)) is { Length: > 0 } id ? id : null;
        set => this.Set(nameof(this.VoiceNoteInput), value ?? "", notify: false);
    }

    /// <summary>The camera the mirror shows, by its id; null is the default camera.</summary>
    public string? MirrorCamera
    {
        get => this.Text(nameof(this.MirrorCamera)) is { Length: > 0 } id ? id : null;
        set => this.Set(nameof(this.MirrorCamera), value ?? "", notify: false);
    }

    /// <summary>The mirror's look, a <c>CameraFilter</c> name.</summary>
    public string MirrorFilter
    {
        get => this.Text(nameof(this.MirrorFilter)) ?? "None";
        set => this.Set(nameof(this.MirrorFilter), value, notify: false);
    }

    /// <summary>Paths in the file tray, in the order they were dropped.</summary>
    public IReadOnlyList<string> TrayFiles
    {
        get => this.List(nameof(this.TrayFiles)) ?? [];
        set => this.Set(nameof(this.TrayFiles), value.ToArray(), notify: false);
    }

    /// <summary>"auto" (the region's units), "c" or "f".</summary>
    public string TemperatureUnit
    {
        get => this.Text(nameof(this.TemperatureUnit)) ?? "auto";
        set => this.Set(nameof(this.TemperatureUnit), value);
    }

    public bool WeatherUseCurrentLocation
    {
        get => this.Bool(nameof(this.WeatherUseCurrentLocation), true);
        set => this.Set(nameof(this.WeatherUseCurrentLocation), value);
    }

    /// <summary>Places added in Settings. Stored as "name|latitude|longitude" strings.</summary>
    public IReadOnlyList<WeatherPlace> WeatherPlaces
    {
        get => (this.List(nameof(this.WeatherPlaces)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 3)
            .Select(p => new WeatherPlace(p[0], System.Double.Parse(p[1], CultureInfo.InvariantCulture), System.Double.Parse(p[2], CultureInfo.InvariantCulture)))
            .ToList();
        set => this.Set(
            nameof(this.WeatherPlaces),
            value.Select(p => String.Join('|', p.Name.Replace("|", " "), p.Latitude.ToString(CultureInfo.InvariantCulture), p.Longitude.ToString(CultureInfo.InvariantCulture))).ToArray()
        );
    }

    /// <summary>The key of the place the Weather tab shows.</summary>
    public string? WeatherSelected
    {
        get => this.Text(nameof(this.WeatherSelected));
        set => this.Set(nameof(this.WeatherSelected), value ?? "", notify: false);
    }

    /// <summary>The leagues the Sports tab follows, by ESPN path ("hockey/nhl"), in the strip's order.</summary>
    public IReadOnlyList<string> SportsLeagues
    {
        get => this.List(nameof(this.SportsLeagues)) ?? SportsLeague.Defaults;
        set => this.Set(nameof(this.SportsLeagues), value.Distinct().ToArray());
    }

    /// <summary>Favourite teams. Stored as "league|id|abbreviation|name|short name|logo|colour|alternate colour" strings.</summary>
    public IReadOnlyList<SportsTeam> SportsTeams
    {
        get => (this.List(nameof(this.SportsTeams)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 8)
            .Select(p => new SportsTeam(p[0], p[1], p[2], p[3], p[4], NullIfEmpty(p[5]), NullIfEmpty(p[6]), NullIfEmpty(p[7])))
            .ToList();
        set => this.Set(
            nameof(this.SportsTeams),
            value.Select(t => String.Join('|', new[] { t.League, t.Id, t.Abbreviation, t.Name, t.ShortName, t.Logo ?? "", t.Color ?? "", t.AlternateColor ?? "" }.Select(s => s.Replace("|", " ")))).ToArray()
        );
    }

    /// <summary>The Sports tab's chip: "mine" for your teams, or a league's key.</summary>
    public string? SportsFilter
    {
        get => this.Text(nameof(this.SportsFilter));
        set => this.Set(nameof(this.SportsFilter), value ?? "", notify: false);
    }

    /// <summary>"league|event id" of the game whose score the closed notch shows while it's on; null for none.</summary>
    public string? SportsPinnedGame
    {
        get => this.Text(nameof(this.SportsPinnedGame)) is { Length: > 0 } key ? key : null;
        set => this.Set(nameof(this.SportsPinnedGame), value ?? "", notify: false);
    }

    static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    /// <summary>The news networks the News tab reads, by key ("cbc"), in Settings' order.</summary>
    public IReadOnlyList<string> NewsNetworks
    {
        get => this.List(nameof(this.NewsNetworks)) ?? NewsNetwork.Defaults;
        set => this.Set(nameof(this.NewsNetworks), value.Distinct().ToArray());
    }

    /// <summary>The categories the News tab has a chip for, by key ("world").</summary>
    public IReadOnlyList<string> NewsCategories
    {
        get => this.List(nameof(this.NewsCategories)) ?? NewsCategory.Defaults;
        set => this.Set(nameof(this.NewsCategories), value.Distinct().ToArray());
    }

    /// <summary>The News tab's chip: a category's key.</summary>
    public string? NewsFilter
    {
        get => this.Text(nameof(this.NewsFilter));
        set => this.Set(nameof(this.NewsFilter), value ?? "", notify: false);
    }

    /// <summary>The RSS tab's feeds. Stored as "url|title" strings, in the order they were added.</summary>
    public IReadOnlyList<RssFeed> RssFeeds
    {
        get => (this.List(nameof(this.RssFeeds)) ?? [])
            .Select(s => s.Split('|', 2))
            .Where(p => p.Length == 2)
            .Select(p => new RssFeed(p[0], p[1]))
            .ToList();
        set => this.Set(nameof(this.RssFeeds), value.Select(f => f.Url.Replace("|", "%7C") + "|" + f.Title).ToArray());
    }

    /// <summary>The RSS tab's chip: a feed's address, or "all".</summary>
    public string? RssFilter
    {
        get => this.Text(nameof(this.RssFilter));
        set => this.Set(nameof(this.RssFilter), value ?? "", notify: false);
    }

    /// <summary>
    /// The Social tab's accounts. Stored as "network|handle|category" strings, in the order they were added.
    /// </summary>
    public IReadOnlyList<SocialAccount> SocialAccounts
    {
        get => (this.List(nameof(this.SocialAccounts)) ?? [])
            .Select(s => s.Split('|', 3))
            .Where(p => p.Length == 3 && Enum.TryParse<SocialNetwork>(p[0], out _))
            .Select(p => new SocialAccount(Enum.Parse<SocialNetwork>(p[0]), p[1], p[2]))
            .ToList();
        set => this.Set(nameof(this.SocialAccounts), value.Select(a => String.Join('|', a.Network, a.Handle.Replace("|", ""), a.Category.Replace("|", " "))).ToArray());
    }

    /// <summary>The Social tab's chip: a category, or "all".</summary>
    public string? SocialFilter
    {
        get => this.Text(nameof(this.SocialFilter));
        set => this.Set(nameof(this.SocialFilter), value ?? "", notify: false);
    }

    /// <summary>
    /// The Post tab's people. Stored as "alias|first|last|x|bluesky|linkedin|facebook|discord" strings, by alias;
    /// those saved before Discord have no last part.
    /// </summary>
    public IReadOnlyList<PostPerson> PostPeople
    {
        get => (this.List(nameof(this.PostPeople)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length is 7 or 8 && p[0].Length > 0)
            .Select(p => new PostPerson(p[0], p[1], p[2], p[3], p[4], p[5], p[6], p.Length > 7 ? p[7] : ""))
            .ToList();
        set => this.Set(nameof(this.PostPeople), value
            .Select(p => String.Join('|', new[] { p.Alias, p.FirstName, p.LastName, p.X, p.Bluesky, p.LinkedIn, p.Facebook, p.Discord }.Select(f => f.Replace("|", ""))))
            .ToArray());
    }

    /// <summary>The post the Post tab is writing, kept so it's still there after a restart.</summary>
    public string PostDraft
    {
        get => this.Text(nameof(this.PostDraft)) ?? "";
        set => this.Set(nameof(this.PostDraft), value, notify: false);
    }

    /// <summary>The network the Post tab shows the post for.</summary>
    public PostPlatform PostPlatform
    {
        get => Enum.TryParse<PostPlatform>(this.Text(nameof(this.PostPlatform)), out var platform) ? platform : PostPlatform.X;
        set => this.Set(nameof(this.PostPlatform), value.ToString(), notify: false);
    }

    /// <summary>The Code tab's accounts. Stored as "provider|host|name|scope" strings, in the order they were added.</summary>
    public IReadOnlyList<CodeAccount> CodeAccounts
    {
        get => (this.List(nameof(this.CodeAccounts)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 4 && Enum.TryParse<CodeProvider>(p[0], out _))
            .Select(p => new CodeAccount(Enum.Parse<CodeProvider>(p[0]), p[1], p[2], p[3]))
            .ToList();
        set => this.Set(nameof(this.CodeAccounts), value.DistinctBy(a => a.Key).Select(a => String.Join('|', a.Provider, a.Host, a.Name, a.Scope)).ToArray());
    }

    /// <summary>The Code tab's chip: an account's key, or "all".</summary>
    public string? CodeFilter
    {
        get => this.Text(nameof(this.CodeFilter));
        set => this.Set(nameof(this.CodeFilter), value ?? "", notify: false);
    }

    /// <summary>What the Code tab lists: a <c>CodeView</c> name.</summary>
    public string CodeView
    {
        get => this.Text(nameof(this.CodeView)) ?? nameof(Services.CodeView.Inbox);
        set => this.Set(nameof(this.CodeView), value, notify: false);
    }

    /// <summary>The Code tab's inbox filter: an <c>InboxFilter</c> name.</summary>
    public string CodeInboxFilter
    {
        get => this.Text(nameof(this.CodeInboxFilter)) ?? nameof(InboxFilter.All);
        set => this.Set(nameof(this.CodeInboxFilter), value, notify: false);
    }

    /// <summary>The Code tab's inbox groups its notifications under their repository, as GitHub's can.</summary>
    public bool CodeInboxGrouped
    {
        get => this.Bool(nameof(this.CodeInboxGrouped), true);
        set => this.Set(nameof(this.CodeInboxGrouped), value, notify: false);
    }

    /// <summary>The Stocks tab's symbols, as Yahoo Finance writes them ("AAPL", "SHOP.TO", "^GSPC"), in order.</summary>
    public IReadOnlyList<string> StockSymbols
    {
        get => this.List(nameof(this.StockSymbols)) ?? StocksService.Defaults;
        set => this.Set(nameof(this.StockSymbols), value.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>
    /// The last speed test's result (see <see cref="SpeedTestResult.Serialize"/>). A measurement of this
    /// computer's connection, so it isn't backed up.
    /// </summary>
    public string? SpeedTestLast
    {
        get => this.Text(nameof(this.SpeedTestLast));
        set => this.Set(nameof(this.SpeedTestLast), value ?? "", notify: false);
    }

    /// <summary>Contacts starred on the Contacts tab, by the device's contact id.</summary>
    public IReadOnlyList<string> ContactFavourites
    {
        get => this.List(nameof(this.ContactFavourites)) ?? [];
        set => this.Set(nameof(this.ContactFavourites), value.Distinct().ToArray(), notify: false);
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

    // ---------------------------------------------------------------------------------------------
    // The deck
    // ---------------------------------------------------------------------------------------------

    /// <summary>The deck's keys, dials and folders, as JSON (see <c>DeckLayout</c>). Null until it's first changed.</summary>
    public string? DeckLayout
    {
        get => this.Text(nameof(this.DeckLayout));
        set => this.Set(nameof(this.DeckLayout), value);
    }

    /// <summary>
    /// Keys may run scripts and Shortcuts. Off unless turned on, and never restored from a backup: a backup
    /// opened on another computer shouldn't arm scripts there.
    /// </summary>
    public bool DeckScriptsEnabled
    {
        get => this.Bool(nameof(this.DeckScriptsEnabled), false);
        set => this.Set(nameof(this.DeckScriptsEnabled), value);
    }

    /// <summary>Turn Remote on when Notcho starts. Off unless asked for.</summary>
    public bool DeckRemoteAtLaunch
    {
        get => this.Bool(nameof(this.DeckRemoteAtLaunch), false);
        set => this.Set(nameof(this.DeckRemoteAtLaunch), value);
    }

    /// <summary>Minutes Remote stays on with no phone connected before it turns itself off; 0 never.</summary>
    public double DeckRemoteAutoOff
    {
        get => this.Double(nameof(this.DeckRemoteAutoOff), 60);
        set => this.Set(nameof(this.DeckRemoteAutoOff), Math.Max(0, Math.Round(value)));
    }

    /// <summary>The notch asks Allow / Deny for each new phone, as well as it giving the right code.</summary>
    public bool DeckAskBeforePairing
    {
        get => this.Bool(nameof(this.DeckAskBeforePairing), false);
        set => this.Set(nameof(this.DeckAskBeforePairing), value);
    }

    /// <summary>
    /// Remote serves over HTTPS, with a certificate of this computer's own. Off unless turned on: phones warn
    /// about the certificate until each one is told to trust it.
    /// </summary>
    public bool DeckUseHttps
    {
        get => this.Bool(nameof(this.DeckUseHttps), false);
        set => this.Set(nameof(this.DeckUseHttps), value);
    }

    public const int DefaultDeckPort = 47800;

    /// <summary>The port Remote listens on. A fixed one keeps a phone's bookmark working.</summary>
    public double DeckPort
    {
        get => this.Double(nameof(this.DeckPort), DefaultDeckPort);
        set => this.Set(nameof(this.DeckPort), Math.Clamp(Math.Round(value), 1024, 65535));
    }

    /// <summary>The paired phones (names and when), as JSON; their token hashes are in <see cref="Secrets"/>.</summary>
    public string? DeckDevices
    {
        get => this.Text(nameof(this.DeckDevices));
        set => this.Set(nameof(this.DeckDevices), value, notify: false);
    }

    /// <summary>
    /// Paired phones may move this computer's pointer and type. Off unless turned on, and never restored from
    /// a backup: a backup opened on another computer shouldn't let phones drive it.
    /// </summary>
    public bool DeckInputEnabled
    {
        get => this.Bool(nameof(this.DeckInputEnabled), false);
        set => this.Set(nameof(this.DeckInputEnabled), value);
    }

    /// <summary>The paired phones given mouse and keyboard, by device id.</summary>
    public string[] DeckInputDevices
    {
        get => this.List(nameof(this.DeckInputDevices)) ?? [];
        set => this.Set(nameof(this.DeckInputDevices), value);
    }

    // ---------------------------------------------------------------------------------------------
    // Presentation mode
    // ---------------------------------------------------------------------------------------------

    /// <summary>Presentation mode hides the desktop's icons.</summary>
    public bool PresentHideIcons
    {
        get => this.Bool(nameof(this.PresentHideIcons), true);
        set => this.Set(nameof(this.PresentHideIcons), value);
    }

    /// <summary>Presentation mode hides the Dock (taskbar, panel).</summary>
    public bool PresentHideDock
    {
        get => this.Bool(nameof(this.PresentHideDock), true);
        set => this.Set(nameof(this.PresentHideDock), value);
    }

    /// <summary>Presentation mode keeps the computer awake with the screen on.</summary>
    public bool PresentKeepAwake
    {
        get => this.Bool(nameof(this.PresentKeepAwake), true);
        set => this.Set(nameof(this.PresentKeepAwake), value);
    }

    /// <summary>Presentation mode turns on the deck's Remote, for phones, when it's off.</summary>
    public bool PresentRemote
    {
        get => this.Bool(nameof(this.PresentRemote), true);
        set => this.Set(nameof(this.PresentRemote), value);
    }

    /// <summary>Presentation mode sets the monitors' resolutions in <see cref="PresentDisplayModes"/>.</summary>
    public bool PresentDisplays
    {
        get => this.Bool(nameof(this.PresentDisplays), false);
        set => this.Set(nameof(this.PresentDisplays), value);
    }

    /// <summary>The resolution presentation mode sets on each monitor that has one, by monitor id (see <see cref="SavedDisplayMode"/>).</summary>
    public IReadOnlyList<SavedDisplayMode> PresentDisplayModes
    {
        get => SavedDisplayMode.ParseAll(this.List(nameof(this.PresentDisplayModes)) ?? []);
        set => this.Set(nameof(this.PresentDisplayModes), value.Select(m => m.Serialize()).ToArray());
    }

    /// <summary>Presentation mode turns on light or dark mode, or leaves the appearance as it is.</summary>
    public PresentAppearance PresentAppearance
    {
        get => Enum.TryParse<PresentAppearance>(this.Text(nameof(this.PresentAppearance)), out var appearance) && Enum.IsDefined(appearance) ? appearance : PresentAppearance.Leave;
        set => this.Set(nameof(this.PresentAppearance), value.ToString());
    }

    /// <summary>Presentation mode makes sure the deck has its Presentation folder, and opens it in the notch.</summary>
    public bool PresentSlideKeys
    {
        get => this.Bool(nameof(this.PresentSlideKeys), true);
        set => this.Set(nameof(this.PresentSlideKeys), value);
    }

    /// <summary>
    /// Presentation mode lets paired phones use the mouse and keyboard (<see cref="DeckInputEnabled"/>) while it
    /// runs. Never restored from a backup, for the same reason as that switch.
    /// </summary>
    public bool PresentPhoneInput
    {
        get => this.Bool(nameof(this.PresentPhoneInput), false);
        set => this.Set(nameof(this.PresentPhoneInput), value);
    }

    /// <summary>Presentation mode turns on Focus (Do Not Disturb), where the system lets Notcho.</summary>
    public bool PresentFocus
    {
        get => this.Bool(nameof(this.PresentFocus), false);
        set => this.Set(nameof(this.PresentFocus), value);
    }

    /// <summary>Presentation mode turned on Focus and hasn't turned it off again yet.</summary>
    public bool PresentRestoreFocus
    {
        get => this.Bool(nameof(this.PresentRestoreFocus), false);
        set => this.Set(nameof(this.PresentRestoreFocus), value, notify: false);
    }

    /// <summary>Notcho hid the desktop's icons and hasn't shown them again yet: put right at the next start if it quit first.</summary>
    public bool PresentRestoreIcons
    {
        get => this.Bool(nameof(this.PresentRestoreIcons), false);
        set => this.Set(nameof(this.PresentRestoreIcons), value, notify: false);
    }

    /// <summary>Notcho hid the Dock and hasn't brought it back yet.</summary>
    public bool PresentRestoreDock
    {
        get => this.Bool(nameof(this.PresentRestoreDock), false);
        set => this.Set(nameof(this.PresentRestoreDock), value, notify: false);
    }

    /// <summary>The appearance presentation mode changed from and hasn't put back yet; empty when there's none.</summary>
    public string PresentRestoreAppearance
    {
        get => this.Text(nameof(this.PresentRestoreAppearance)) ?? "";
        set => this.Set(nameof(this.PresentRestoreAppearance), value, notify: false);
    }

    /// <summary>Presentation mode turned on phones' mouse and keyboard and hasn't turned it off again yet.</summary>
    public bool PresentRestoreInput
    {
        get => this.Bool(nameof(this.PresentRestoreInput), false);
        set => this.Set(nameof(this.PresentRestoreInput), value, notify: false);
    }

    /// <summary>
    /// The resolutions monitors go back to, where presentation mode changed them and a mode outlives the app
    /// (Windows, Linux). On a Mac, macOS puts them back itself.
    /// </summary>
    public string[] PresentRestoreDisplays
    {
        get => this.List(nameof(this.PresentRestoreDisplays)) ?? [];
        set => this.Set(nameof(this.PresentRestoreDisplays), value, notify: false);
    }

    /// <summary>Voice notes are turned into text once they're recorded, where the computer can do it.</summary>
    public bool VoiceNotesTranscribe
    {
        get => this.Bool(nameof(this.VoiceNotesTranscribe), true);
        set => this.Set(nameof(this.VoiceNotesTranscribe), value);
    }

    /// <summary>
    /// The Parakeet model in use, by <c>ParakeetModel</c> name; empty for the one recommended for the computer's
    /// language (English only for English, else the 25-language model).
    /// </summary>
    public string ParakeetModel
    {
        get => this.Text(nameof(this.ParakeetModel)) ?? "";
        set => this.Set(nameof(this.ParakeetModel), value);
    }

    /// <summary>
    /// What turns speech into text everywhere Notcho listens (voice notes, Translation's Speak, the Teleprompter):
    /// the computer's own recognizer, or Whisper on this computer. Linux has no recognizer of its own, so
    /// there it's always Whisper, whatever this says (see <see cref="SpeechToText.Engine"/>).
    /// </summary>
    public SpeechEngine SpeechEngine
    {
        get => Enum.TryParse<SpeechEngine>(this.Text(nameof(this.SpeechEngine)), out var engine) ? engine : SpeechEngine.Platform;
        set => this.Set(nameof(this.SpeechEngine), value.ToString());
    }

    /// <summary>The Whisper model to use, by its file name (ggml-base.en.bin); null for the recommended one.</summary>
    public string? WhisperModel
    {
        get => this.Text(nameof(this.WhisperModel)) is { Length: > 0 } name ? name : null;
        set => this.Set(nameof(this.WhisperModel), value ?? "");
    }

    /// <summary>Whisper models download only over Wi-Fi, waiting for it on any other connection. Off unless asked for.</summary>
    public bool WhisperWifiOnly
    {
        get => this.Bool(nameof(this.WhisperWifiOnly), false);
        set => this.Set(nameof(this.WhisperWifiOnly), value);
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

    // ---------------------------------------------------------------------------------------------
    // Backup and restore
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Left out of a backup: what you've made rather than chosen (tasks, the clipboard, the tape, the
    /// tray's files - which name files on this computer only), and the app's own bookkeeping.
    /// </summary>
    static readonly HashSet<string> NotBackedUp =
    [
        nameof(Tasks), nameof(ClipboardHistory), nameof(CalculatorTape), nameof(TrayFiles),
        nameof(LoginItemSetUp), nameof(SkippedUpdate), nameof(LastTab), nameof(WeatherSelected),
        nameof(SportsFilter), nameof(SportsPinnedGame), nameof(NewsFilter), nameof(RssFilter),
        nameof(MirrorCamera), nameof(VoiceNoteInput), nameof(SocialFilter), nameof(CodeFilter),
        // The post being written, and which network it shows for.
        nameof(PostDraft), nameof(PostPlatform),
        // A measurement of this computer's connection.
        nameof(SpeedTestLast),
        // Devices paired with this computer's AirPlay identity, which isn't backed up either.
        nameof(AirPlayPairedDevices),
        nameof(ClipboardFilter),
        // Ids only this computer's contacts know.
        nameof(ContactFavourites),
        // Places on this computer's displays.
        nameof(WidgetPositions), nameof(PlateFloatingPositions), nameof(PlateDisplay),
        // What was said, which stays on this computer.
        nameof(VoiceTypingRecent),
        // Phones paired with this computer; and scripts, which a backup must never turn on elsewhere.
        nameof(DeckDevices), nameof(DeckScriptsEnabled), nameof(DeckInputEnabled), nameof(DeckInputDevices),
        // What Notcho changed on this computer's desktop and still has to put back.
        nameof(PresentRestoreIcons), nameof(PresentRestoreDock), nameof(PresentRestoreAppearance), nameof(PresentRestoreInput), nameof(PresentRestoreDisplays), nameof(PresentRestoreFocus),
        // This computer's monitors, and phones driving it (as with DeckInputEnabled).
        nameof(PresentDisplayModes), nameof(PresentPhoneInput),
        // A folder on this computer, and the code that opens it.
        nameof(ShareFolder), nameof(ShareCode),
        // This computer's name and folder for Notcho Drop, and the machines it trusts.
        nameof(DropName), nameof(DropFolder), nameof(DropTrusted),
        // Files and a display on this computer.
        nameof(CaptureFolder), nameof(CaptureRecent), nameof(CaptureDisplay)
    ];

    /// <summary>What a key is stored as, learnt as each setting is read (see <see cref="StoredKinds"/>).</summary>
    enum Kind { Text, Number, Flag, List }

    /// <summary>Concurrent: settings are read off the main thread too (AirPlay, the deck's server), and each read notes its key.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, Kind> kinds = new();

    /// <summary>
    /// Every key a setting reads, with what it's stored as. The store can't list its keys, so each public
    /// setting is read once and the helpers below note the keys they're asked for - a setting added
    /// later is backed up without anyone remembering to list it.
    /// </summary>
    Dictionary<string, Kind> StoredKinds()
    {
        foreach (var property in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
            property.GetValue(this);
        return this.kinds.Where(k => !NotBackedUp.Contains(k.Key)).ToDictionary();
    }

    /// <summary>The backup format this version writes, and the newest it can read.</summary>
    const int BackupFormat = 1;

    /// <summary>Bigger than any real backup by far; anything this size isn't one.</summary>
    public const long MaxBackupBytes = 4 * 1024 * 1024;

    /// <summary>
    /// The settings you've changed, as JSON: each stored key and its value as stored, with a SHA-256 of
    /// them so a restore can tell the file hasn't been damaged or edited since.
    /// </summary>
    public string Export(DateTimeOffset now)
    {
        var values = new JsonObject();
        foreach (var (key, kind) in this.StoredKinds().Where(k => this.store.Contains(k.Key)).OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            values[key] = kind switch
            {
                Kind.Text => JsonValue.Create(this.Text(key)),
                Kind.Number => JsonValue.Create(this.store.Get(key, 0d)),
                Kind.Flag => JsonValue.Create(this.store.Get(key, false)),
                _ => new JsonArray((this.List(key) ?? []).Select(v => (JsonNode?)JsonValue.Create(v)).ToArray())
            };
        }
        var backup = new JsonObject
        {
            ["app"] = "Notcho",
            ["format"] = BackupFormat,
            ["created"] = now.ToString("O", CultureInfo.InvariantCulture),
            ["checksum"] = Checksum(values),
            ["settings"] = values
        };
        return backup.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Checks a backup through and through without changing anything: that it's a Notcho backup, in a
    /// format this version reads, that its checksum matches its settings, and that every setting this
    /// version knows holds a value of the kind it keeps there.
    /// </summary>
    /// <exception cref="FormatException">It isn't a backup this version can restore, and why.</exception>
    public BackupContents Verify(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException(this.l.NotABackup);
        }
        catch (JsonException ex)
        {
            throw new FormatException(this.l.NotJson, ex);
        }

        if (Text(root["app"]) != "Notcho" || root["settings"] is not JsonObject values)
            throw new FormatException(this.l.NotABackup);
        if (root["format"] is not JsonValue formatValue || !formatValue.TryGetValue<int>(out var format) || format < 1)
            throw new FormatException(this.l.NoFormat);
        if (format > BackupFormat)
            throw new FormatException(this.l.NewerVersion);
        if (Text(root["checksum"]) is not { } checksum || !checksum.Equals(Checksum(values), StringComparison.OrdinalIgnoreCase))
            throw new FormatException(this.l.BadChecksum);

        var known = this.StoredKinds();
        var restorable = new Dictionary<string, JsonNode>();
        var unknown = 0;
        foreach (var (key, node) in values)
        {
            if (!known.TryGetValue(key, out var kind))
            {
                // A setting from a newer version, or one this version has retired: passed over.
                unknown++;
            }
            else if (node == null || !IsKind(node, kind))
            {
                throw new FormatException(this.l.BadSettingFormat(key));
            }
            else
            {
                restorable[key] = node;
            }
        }

        var created = DateTimeOffset.TryParse(Text(root["created"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : (DateTimeOffset?)null;
        return new BackupContents(restorable, unknown, created);
    }

    /// <summary>
    /// Puts back a verified backup's settings, raising <see cref="Changed"/> for each, as changing it in
    /// Settings would. Only ever given what <see cref="Verify"/> passed, so it can't stop half way.
    /// </summary>
    /// <returns>How many settings were restored.</returns>
    public int Restore(BackupContents backup)
    {
        var known = this.StoredKinds();
        foreach (var (key, node) in backup.Settings)
        {
            switch (known[key])
            {
                case Kind.Text:
                    this.store.Set(key, node.GetValue<string>());
                    break;
                case Kind.Number:
                    this.store.Set(key, node.GetValue<double>());
                    break;
                case Kind.Flag:
                    this.store.Set(key, node.GetValue<bool>());
                    break;
                default:
                    this.store.Set(key, node.AsArray().Select(v => v!.GetValue<string>()).ToArray());
                    break;
            }
        }
        foreach (var key in backup.Settings.Keys)
            this.Changed?.Invoke(this, key);
        return backup.Settings.Count;
    }

    static bool IsKind(JsonNode node, Kind kind) => kind switch
    {
        Kind.Text => node.GetValueKind() == JsonValueKind.String,
        Kind.Number => node.GetValueKind() == JsonValueKind.Number,
        Kind.Flag => node.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
        _ => node is JsonArray array && array.All(v => v?.GetValueKind() == JsonValueKind.String)
    };

    /// <summary>A string value, or null when it's missing or not a string.</summary>
    static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>SHA-256 of the settings as compact JSON, in hex.</summary>
    static string Checksum(JsonObject values)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(values.ToJsonString())));

    string? Text(string key)
    {
        this.kinds[key] = Kind.Text;
        return this.store.Get<string?>(key, null);
    }

    double Double(string key, double fallback)
    {
        this.kinds[key] = Kind.Number;
        return this.store.Get(key, fallback);
    }

    bool Bool(string key, bool fallback)
    {
        this.kinds[key] = Kind.Flag;
        return this.store.Get(key, fallback);
    }

    /// <summary>A list, or null when unset - or unreadable, which is no worse than unset for a tray or a place list.</summary>
    string[]? List(string key)
    {
        this.kinds[key] = Kind.List;
        try
        {
            return this.store.Get<string[]?>(key, null);
        }
        catch
        {
            return null;
        }
    }

    /// <param name="notify">
    /// False for bookkeeping the app writes itself (the last tab, the tray list), which nothing needs to
    /// react to — raising Changed for those would rebuild the notch for no reason.
    /// </param>
    void Set<T>(string key, T value, bool notify = true)
    {
        this.store.Set(key, value);
        if (notify)
            this.Changed?.Invoke(this, key);
    }
}

/// <summary>A backup that passed <see cref="AppSettings.Verify"/>, ready to restore.</summary>
/// <param name="Settings">The settings this version knows, each holding the right kind of value.</param>
/// <param name="Unknown">Settings it holds that this version doesn't know, which are passed over.</param>
/// <param name="Created">When it was made, when it says.</param>
public sealed record BackupContents(IReadOnlyDictionary<string, JsonNode> Settings, int Unknown, DateTimeOffset? Created);

/// <summary>Who may send files with Notcho Drop (Settings ▸ Drop).</summary>
public enum DropReceiving
{
    /// <summary>Anyone nearby can offer; the notch asks, unless the sender is trusted.</summary>
    Everyone,
    /// <summary>Only trusted machines; anyone else is turned away without asking.</summary>
    TrustedOnly,
    Off
}
