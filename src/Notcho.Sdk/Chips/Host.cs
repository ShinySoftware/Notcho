using Notcho.Views;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Chips;

/// <summary>A tab as the strip, All tabs, Settings and the deck show it.</summary>
/// <param name="Id">
/// Kept in settings (the strip, the last tab, deck keys) and found by UI automation: never renamed. The built-in tabs keep
/// the names they always had ("Media", "Rss").
/// </param>
/// <param name="AboveFavourites">Its own row at the top of the panel's list, above the favourites and never one of them (see <see cref="TabOptions.AboveFavourites"/>).</param>
/// <param name="PartOf">The tab it shows as a part of, under that tab's switch (see <see cref="TabOptions.PartOf"/>), when that one is here; else null.</param>
/// <param name="PartName">Its name on its family's switch, when that isn't <paramref name="Name"/> (see <see cref="TabOptions.PartName"/>).</param>
public sealed record NotchTabInfo(string Id, string Symbol, string Name, TabGroup Group, int GroupOrder = 0, bool AboveFavourites = false, string? PartOf = null, string? PartName = null)
{
    /// <summary>The tab with the row in the list: its host for a part, itself otherwise.</summary>
    public string Lead => this.PartOf ?? this.Id;

    /// <summary>The tabs given, each in place of a part its host (once): favourites saved before a tab became a part.</summary>
    public static IReadOnlyList<string> Leads(IEnumerable<string> ids, IReadOnlyList<NotchTabInfo> tabs)
        => ids.Select(id => tabs.FirstOrDefault(t => t.Id == id)?.Lead ?? id).Distinct().ToList();

    /// <summary>A tab's family, host first and its parts in their order; just the tab when it's neither.</summary>
    public static IReadOnlyList<NotchTabInfo> Family(string id, IReadOnlyList<NotchTabInfo> tabs)
    {
        var lead = tabs.FirstOrDefault(t => t.Id == id)?.Lead ?? id;
        return tabs.Where(t => t.Id == lead).Concat(tabs.Where(t => t.PartOf == lead).OrderBy(t => t.GroupOrder)).ToList();
    }

    /// <summary>All tabs' launcher at the end of the strip: Notcho's own, not a chip's.</summary>
    public const string AllTabsId = "AllTabs";
}

/// <summary>The notches on every display, as the app and its chips ask things of them.</summary>
public interface INotches
{
    /// <summary>The tabs this platform has, in strip order.</summary>
    IReadOnlyList<NotchTabInfo> AvailableTabs { get; }

    /// <summary>Opens the primary display's panel on a tab, pinned.</summary>
    void OpenPinned(string tab);

    /// <summary>Folds every open panel back to its peek, pinned or not.</summary>
    void FoldAway();

    /// <summary>Opens Settings, on a page when one is given.</summary>
    void OpenSettings(string? page = null);

    /// <summary>
    /// Everywhere files dragged over the notch can go (the tray, the Converter, sharing them), in their order, for a feature
    /// that hands files on without a drag (quick edits); a target whose tab isn't here is left out.
    /// </summary>
    IReadOnlyList<IFileDropTarget> DropTargets => [];

    /// <summary>Hands files to one of <see cref="DropTargets"/> as a drop on it would, the primary display's notch showing them.</summary>
    void Drop(IFileDropTarget target, IReadOnlyList<string> paths) { }
}

/// <summary>How the notch itself behaves, from Settings ▸ Notch, for the chips whose parts follow it (Media's buttons).</summary>
public interface INotchSettings
{
    /// <summary>The notch opens on a click rather than a hover: only then does it carry buttons.</summary>
    bool ClickToOpen { get; }

    /// <summary>The music buttons the closed notch carries, by id ("Previous", "PlayPause", "Next").</summary>
    IReadOnlyList<string> PeekMusicButtons { get; }

    /// <summary>A new song opens the panel for a moment.</summary>
    bool ShowTrackChanges { get; }

    /// <summary>The closed notch's items turned on, by id.</summary>
    IReadOnlyList<string> PeekItems { get; }

    /// <summary>One of these changed. The argument is the setting's name.</summary>
    event EventHandler<string>? Changed;
}

/// <summary>The chips running in this run, as a chip that gathers from the others (the deck) sees them.</summary>
public interface IChipHost
{
    /// <summary>Every running chip's deck actions.</summary>
    IEnumerable<IDeckActionSource> DeckSources { get; }

    /// <summary>A deck source's keys changed: the deck redraws.</summary>
    event EventHandler? DeckChanged;

    /// <summary>Every running chip's presentation steps, in order (see <see cref="IPresentationStep.Order"/>).</summary>
    IReadOnlyList<IPresentationStep> PresentationSteps { get; }

    /// <summary>Every running chip's phone page modules (<see cref="ChipBuilder.DeckPage{T}"/>), in chip order: for the Deck's server.</summary>
    IReadOnlyList<Notcho.Deck.Modules.IDeckPageModule> DeckPages { get; }

    /// <summary>
    /// Every chip has started, or failed to: the running set is final, so what's read from it now (<see cref="DeckPages"/>)
    /// stays. Raised once, at launch.
    /// </summary>
    event EventHandler? Started;

    /// <summary>Whether <see cref="Started"/> has been raised already, for a service made after it.</summary>
    bool IsStarted => false;
}

/// <summary>
/// Something a chip needs the system to allow (the calendar, contacts): a row under Permissions in Settings, saying
/// whether it's allowed, with a button to ask (<see cref="SettingsKit.PermissionsSection"/>). On General, unless it asks
/// for its chip's own page (<see cref="OnChipPage"/>). Registered with <see cref="ChipBuilder.Permission{T}"/>.
/// </summary>
public interface IChipPermission
{
    /// <summary>Its place among the rows.</summary>
    int Order { get; }

    string Name { get; }

    string Symbol { get; }

    Color Tint { get; }

    /// <summary>The platform has it at all: a row only then.</summary>
    bool IsSupported { get; }

    bool IsAuthorized { get; }

    bool IsDenied { get; }

    /// <summary>The button's text: "Allow Calendar Access".</summary>
    string AskTitle { get; }

    Task RequestAsync();

    /// <summary>
    /// Shown at the top of its chip's own page in Settings rather than on General, beside what it's needed for (the
    /// calendar's on Settings ▸ Calendar, with CalendarDAV). On General all the same while that page isn't showing.
    /// </summary>
    bool OnChipPage => false;
}

// ---------------------------------------------------------------------------------------------
// Presentation mode
// ---------------------------------------------------------------------------------------------

/// <summary>Presentation mode as chips see it: whether it's on, and the switch.</summary>
public interface IPresentationMode
{
    bool IsOn { get; }

    /// <summary>What starting it does, in a line: "Hides the Dock and icons, keeps the Mac awake".</summary>
    string Summary { get; }

    /// <summary>The name of the mode that's running, or of the one the switch starts while none is.</summary>
    string ModeName { get; }

    /// <summary>What this run did, while it's on.</summary>
    IReadOnlyList<string> Done { get; }

    /// <summary>What this run couldn't do, while it's on.</summary>
    IReadOnlyList<string> Problems { get; }

    /// <summary>Stops the mode that's running, or starts the one picked on the Presentation tab.</summary>
    void Toggle();

    event EventHandler? Changed;
}

/// <summary>Something a chip changes while presenting, and puts back afterwards. Registered with <see cref="ChipBuilder.PresentationStep{T}"/>.</summary>
public interface IPresentationStep
{
    /// <summary>Stored with the step's options: never renamed. "display.resolutions".</summary>
    string Id { get; }

    /// <summary>Where its phrase sits in the summary line, and when it runs: Remote 10, Display 20 ... phone input 80.</summary>
    int Order { get; }

    /// <summary>Where its rows sit on the Presentation tab, when that isn't <see cref="Order"/> (Focus, last, below its long note).</summary>
    int SettingsOrder => this.Order;

    /// <summary>This computer can do it at all (a monitor that changes resolution, a Dock to hide).</summary>
    bool CanDo { get; }

    /// <summary>
    /// The options it keeps for each presentation mode (see <see cref="IPresentationOption"/>), so a mode can be added from
    /// a starter (by option name), duplicated and deleted without the step being asked. None for a step with no choices.
    /// </summary>
    IEnumerable<IPresentationOption> Options => [];

    /// <summary>The mode asks for it. Read from the chip's own settings, the mode's own (see <see cref="IPresentationOption"/>).</summary>
    bool IsIncluded(string profileId);

    /// <summary>Its phrase in the summary line ("hides the Dock"), or null when not included.</summary>
    string? Describe(string profileId);

    /// <summary>Its rows on the Presentation tab, or a section of its own, for the mode being edited (<see cref="PresentationSettings.ProfileId"/>).</summary>
    void BuildSettings(PresentationSettings settings);

    /// <summary>
    /// Changes only what isn't already the way a presentation wants it, saving a put-back record before each change.
    /// Reports as it goes: some steps finish after Start has returned.
    /// </summary>
    Task StartAsync(string profileId, PresentationReport report, CancellationToken ct);

    /// <summary>Puts back only what this run changed, then clears its record.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary>At quit, with no later to wait for: whatever is still changed goes back now.</summary>
    void PutBackNow();

    /// <summary>At launch: what a Notcho that quit too soon left changed. Called before anything else touches the desktop.</summary>
    Task PutBackLeftoversAsync(CancellationToken ct);
}

/// <summary>Where a step says how it went: the Presentation tab's "Done" and "Couldn't" lines.</summary>
public sealed class PresentationReport
{
    readonly List<string> done = [];
    readonly List<string> problems = [];
    readonly Action changed;

    public PresentationReport(Action changed) => this.changed = changed;

    public IReadOnlyList<string> Done => this.done;

    public IReadOnlyList<string> Problems => this.problems;

    /// <summary>Set false once the run stops: a step that finishes late has nothing more to say.</summary>
    public bool IsCurrent { get; set; } = true;

    public void Did(string text)
    {
        if (!this.IsCurrent)
            return;
        this.done.Add(text);
        this.changed();
    }

    public void Problem(string text)
    {
        if (!this.IsCurrent)
            return;
        this.problems.Add(text);
        this.changed();
    }
}

/// <summary>The Presentation tab's options as a step sees it.</summary>
public sealed class PresentationSettings
{
    readonly IList<TableSection> sections;
    readonly Action rebuild;

    public PresentationSettings(string profileId, bool isOn, TableSection whenItStarts, IList<TableSection> sections, Action rebuild, IDispatcher dispatcher)
    {
        this.ProfileId = profileId;
        this.IsOn = isOn;
        this.WhenItStarts = whenItStarts;
        this.sections = sections;
        this.rebuild = rebuild;
        this.Dispatcher = dispatcher;
    }

    /// <summary>The presentation mode whose options are shown and changed: <see cref="PresentationProfiles.Default"/> or another's id.</summary>
    public string ProfileId { get; }

    /// <summary>Presenting now: a change applies next time.</summary>
    public bool IsOn { get; }

    /// <summary>The shared section: most steps add a row here.</summary>
    public TableSection WhenItStarts { get; }

    /// <summary>The tab's dispatcher, for a rebuild after something settles.</summary>
    public IDispatcher Dispatcher { get; }

    /// <summary>Builds the options again, after a change that shows or hides rows.</summary>
    public void Rebuild() => this.rebuild();

    /// <summary>A section of its own, after the shared one.</summary>
    public TableSection AddSection(string title, string? footer)
    {
        var section = SettingsKit.Section(title, footer);
        this.sections.Add(section);
        return section;
    }
}
