using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Live captions' button for the bar under every tab and the closed notch: shown or taken away, as the deck key and the
/// shortcut do, the person turning them on. Lit while they're up; only where the head can show them.
/// </summary>
sealed class CaptionsQuickTools : IQuickToolSource
{
    /// <summary>The button's id, saved in the person's settings, as its deck key's: never renamed.</summary>
    public const string ToolId = "presentation.captions";

    readonly CaptionsService captions;
    readonly PresentationDeckActionsLocalized l;

    public CaptionsQuickTools(CaptionsService captions, PresentationDeckActionsLocalized l)
    {
        this.captions = captions;
        this.l = l;
        // Only on and off light the button: what they hear never changes it.
        captions.StatusChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "presentation";

    public string Name => this.l.GroupPresent;

    public int Order => 37;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.captions.IsSupported
        ? [new QuickTool(ToolId, this.l.LiveCaptions, "captions.bubble", Ui.Yellow, fold => { _ = this.captions.ToggleAsync(); }) { IsOn = this.captions.IsOn }]
        : [];
}
