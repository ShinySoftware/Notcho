using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Presentation's settings (once Desktop's, under the names they always had), live captions' among them.</summary>
public sealed partial class DesktopSettings : ChipSettings
{
    /// <summary>
    /// Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping. And what
    /// lets a phone in (its notes, its uploads): only ever turned on here, on this computer, never by a restore.
    /// </summary>
    static readonly HashSet<string> NotBackedUp = [nameof(PresentRestoreIcons), nameof(PresentRestoreDock), nameof(PresentRestoreAppearance), nameof(PresentRestoreFocus), nameof(SlideShowRecents), nameof(SlideShowDisplay), nameof(PresenterNotesOnPhones), nameof(PresenterPhoneUploads)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>
    /// Backed up but never synced: the mode this computer's Presentation tab starts, a desk's choice, the displays the
    /// slide show goes on, which are this computer's, and what fits this computer's displays and microphone for live
    /// captions (which display, where on it and how far in, and whether this computer listens or a phone does), not the
    /// person's taste in how they look.
    /// </summary>
    static readonly HashSet<string> NotSynced =
    [
        nameof(PresentProfile), nameof(SlideShowDisplays), nameof(SlideShowPresenterDisplay), nameof(PresentationInviteDisplays),
        nameof(CaptionsDisplay), nameof(CaptionsPosition), nameof(CaptionsMargin), nameof(CaptionsSource)
    ];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    // ---------------------------------------------------------------------------------------------
    // Presentation modes
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The presentation modes besides the first, in order, each "id|name" (see <see cref="PresentModes"/>); the first,
    /// "default", is listed only once it's been renamed. Empty for anyone who never added one: the first alone.
    /// </summary>
    public string[] PresentProfiles
    {
        get => this.List(nameof(this.PresentProfiles)) ?? [];
        set => this.Set(nameof(this.PresentProfiles), value);
    }

    /// <summary>The mode the Presentation tab shows and its switch starts, by id; empty for the first.</summary>
    public string PresentProfile
    {
        get => this.Text(nameof(this.PresentProfile)) ?? "";
        set => this.Set(nameof(this.PresentProfile), value);
    }

    /// <summary>
    /// The desktop's, the edge light's and the slide show's options for every mode but the first, "mode|setting|value"
    /// (see <see cref="PresentationOptionStore"/>). The first mode's are the settings below, under the names they always had.
    /// </summary>
    public string[] PresentProfileOptions
    {
        get => this.List(nameof(this.PresentProfileOptions)) ?? [];
        set => this.Set(nameof(this.PresentProfileOptions), value);
    }

    /// <summary>Where the presentation options of every mode but the first are kept.</summary>
    public PresentationOptionStore PresentOptions => this.presentOptions ??= new(() => this.PresentProfileOptions, v => this.PresentProfileOptions = v);

    PresentationOptionStore? presentOptions;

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

    /// <summary>Presentation mode turns on light or dark mode, or leaves the appearance as it is.</summary>
    public PresentAppearance PresentAppearance
    {
        get => Enum.TryParse<PresentAppearance>(this.Text(nameof(this.PresentAppearance)), out var appearance) && Enum.IsDefined(appearance) ? appearance : PresentAppearance.Leave;
        set => this.Set(nameof(this.PresentAppearance), value.ToString());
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

    // ---------------------------------------------------------------------------------------------
    // Edge light
    // ---------------------------------------------------------------------------------------------

    /// <summary>Presentation mode turns on the edge light.</summary>
    public bool PresentEdgeLight
    {
        get => this.Bool(nameof(this.PresentEdgeLight), false);
        set => this.Set(nameof(this.PresentEdgeLight), value);
    }

    /// <summary>How strong the edge light is: 0.1 to 1.</summary>
    public double EdgeLightBrightness
    {
        get => Math.Clamp(this.Double(nameof(this.EdgeLightBrightness), Platform.EdgeLightLook.Default.Brightness), Platform.EdgeLightLook.MinBrightness, 1);
        set => this.Set(nameof(this.EdgeLightBrightness), Math.Clamp(value, Platform.EdgeLightLook.MinBrightness, 1));
    }

    /// <summary>The edge light's colour: 0 a cool daylight white, 1 a warm candle white.</summary>
    public double EdgeLightWarmth
    {
        get => Math.Clamp(this.Double(nameof(this.EdgeLightWarmth), Platform.EdgeLightLook.Default.Warmth), 0, 1);
        set => this.Set(nameof(this.EdgeLightWarmth), Math.Clamp(value, 0, 1));
    }

    /// <summary>How far the edge light reaches in from the edges, in points.</summary>
    public double EdgeLightWidth
    {
        get => Math.Clamp(this.Double(nameof(this.EdgeLightWidth), Platform.EdgeLightLook.Default.Width), Platform.EdgeLightLook.MinWidth, Platform.EdgeLightLook.MaxWidth);
        set => this.Set(nameof(this.EdgeLightWidth), Math.Clamp(value, Platform.EdgeLightLook.MinWidth, Platform.EdgeLightLook.MaxWidth));
    }

    /// <summary>The edge light goes round every display, not only the main one.</summary>
    public bool EdgeLightAllDisplays
    {
        get => this.Bool(nameof(this.EdgeLightAllDisplays), false);
        set => this.Set(nameof(this.EdgeLightAllDisplays), value);
    }

    // ---------------------------------------------------------------------------------------------
    // Slide show
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The decks opened lately, newest first, at most <see cref="RecentDecks.Max"/>: paths on this computer, so never
    /// backed up. Only paths are kept: never notes, pictures or copies of a deck.
    /// </summary>
    public string[] SlideShowRecents
    {
        get => this.List(nameof(this.SlideShowRecents)) ?? [];
        set => this.Set(nameof(this.SlideShowRecents), value);
    }

    /// <summary>
    /// The one display the slides went on, by id, from before they could go on several: read as the first of
    /// <see cref="SlideShowDisplays"/> while that's empty, and kept as its first so the two never disagree. Empty picks one.
    /// </summary>
    public string SlideShowDisplay
    {
        get => this.Text(nameof(this.SlideShowDisplay)) ?? "";
        set => this.Set(nameof(this.SlideShowDisplay), value);
    }

    /// <summary>The displays the slides play on, by id, the main one first; empty for automatic (see <see cref="SlideShowScreens"/>).</summary>
    public string[] SlideShowDisplays
    {
        get => this.List(nameof(this.SlideShowDisplays)) ?? [];
        set => this.Set(nameof(this.SlideShowDisplays), value);
    }

    /// <summary>The presenter window's display, by id; empty for automatic, <see cref="ShowScreens.NoPresenter"/> for none.</summary>
    public string SlideShowPresenterDisplay
    {
        get => this.Text(nameof(this.SlideShowPresenterDisplay)) ?? "";
        set => this.Set(nameof(this.SlideShowPresenterDisplay), value);
    }

    /// <summary>
    /// Where the show goes, as one choice over the three settings: <see cref="SlideShowDisplays"/> (or the older
    /// <see cref="SlideShowDisplay"/> alone) and <see cref="SlideShowPresenterDisplay"/>. Set, the older setting keeps the
    /// first slides display, so a Notcho from before reads the same main display.
    /// </summary>
    public ShowScreens SlideShowScreens
    {
        get => ShowScreens.From(this.SlideShowDisplays, this.SlideShowDisplay, this.SlideShowPresenterDisplay);
        set
        {
            this.SlideShowDisplays = [.. value.Slides];
            this.SlideShowDisplay = value.Slides.FirstOrDefault() ?? "";
            this.SlideShowPresenterDisplay = value.Presenter;
        }
    }

    /// <summary>
    /// Start presents full screen on the chosen display (the room's case); off, in an ordinary window to share in a call.
    /// The deck card's switch and the phone's are this one.
    /// </summary>
    public bool SlideShowFullScreen
    {
        get => this.Bool(nameof(this.SlideShowFullScreen), true);
        set => this.Set(nameof(this.SlideShowFullScreen), value);
    }

    /// <summary>Paired phones get the show's notes and pictures of its slides (the Prompter page's Slides mode). On until turned off.</summary>
    public bool PresenterNotesOnPhones
    {
        get => this.Bool(nameof(this.PresenterNotesOnPhones), true);
        set => this.Set(nameof(this.PresenterNotesOnPhones), value);
    }

    /// <summary>
    /// Paired phones may upload a deck to present. Off until turned on: it's the only phone feature that writes files and
    /// hands an outside file to a parser.
    /// </summary>
    public bool PresenterPhoneUploads
    {
        get => this.Bool(nameof(this.PresenterPhoneUploads), false);
        set => this.Set(nameof(this.PresenterPhoneUploads), value);
    }

    /// <summary>Presentation mode starts the slide show of the open (or most recent) deck, and ending it ends the show. Off until turned on.</summary>
    public bool PresentStartSlideShow
    {
        get => this.Bool(nameof(this.PresentStartSlideShow), false);
        set => this.Set(nameof(this.PresentStartSlideShow), value);
    }

    // ---------------------------------------------------------------------------------------------
    // Audience view
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The audience view takes questions from the audience page. On until turned off; the audience view itself is never
    /// on at launch, so this is only a choice, not a door left open.
    /// </summary>
    public bool PresentationAudienceQuestions
    {
        get => this.Bool(nameof(this.PresentationAudienceQuestions), true);
        set => this.Set(nameof(this.PresentationAudienceQuestions), value);
    }

    /// <summary>
    /// The audience page lists the questions the room asked (never a dismissed one, a name only where it was given) for
    /// each phone to upvote once, and the presenter's list goes by their votes. On until turned off.
    /// </summary>
    public bool PresentationAudienceQuestionList
    {
        get => this.Bool(nameof(this.PresentationAudienceQuestionList), true);
        set => this.Set(nameof(this.PresentationAudienceQuestionList), value);
    }

    /// <summary>
    /// While live captions are up, the audience page shows them too, each phone in the language it picks (translated when
    /// Translation runs). On until turned off; only ever while captions and the audience view are both on.
    /// </summary>
    public bool PresentationAudienceCaptions
    {
        get => this.Bool(nameof(this.PresentationAudienceCaptions), true);
        set => this.Set(nameof(this.PresentationAudienceCaptions), value);
    }

    /// <summary>
    /// The audience view takes reactions from the audience page, floating them up the slide show's display. On until
    /// turned off; only a fixed set of emoji, never anything typed.
    /// </summary>
    public bool PresentationAudienceReactions
    {
        get => this.Bool(nameof(this.PresentationAudienceReactions), true);
        set => this.Set(nameof(this.PresentationAudienceReactions), value);
    }

    /// <summary>
    /// The displays the invite screen covers, by id, in the order chosen; empty for automatic (see <see cref="InvitePlan"/>).
    /// This computer's displays: backed up, never synced. Whether it's up isn't kept: it goes with the audience view.
    /// </summary>
    public string[] PresentationInviteDisplays
    {
        get => this.List(nameof(this.PresentationInviteDisplays)) ?? [];
        set => this.Set(nameof(this.PresentationInviteDisplays), value);
    }

    /// <summary>
    /// The polls made ahead of a talk, in the order they're asked, one JSON object per entry (see <see cref="SavedPolls"/>):
    /// what the person wrote, so backed up and synced like any of their settings. Never their results, which stay in the
    /// room for as long as it's open.
    /// </summary>
    public string[] PresentationPolls
    {
        get => this.List(nameof(this.PresentationPolls)) ?? [];
        set => this.Set(nameof(this.PresentationPolls), value);
    }
}
