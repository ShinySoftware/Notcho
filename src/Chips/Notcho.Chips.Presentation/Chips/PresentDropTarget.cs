using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Present: a .pptx or .ppsx dropped on the notch opens on the Presentation tab, ready to start. Dropping a file never
/// puts it on the projector: Start is its own press. Offered for one deck at a time, and only where a show can run;
/// a macro-enabled deck is offered too, so the tab can say why it won't open.
/// </summary>
sealed class PresentDropTarget(PresenterShowService shows, PresentDropTargetLocalized l) : IFileDropTarget
{
    public string Id => "present";
    public int Order => 30;
    public string Symbol => "play.rectangle.fill";
    public Color Tint => Ui.Orange;
    public string Title => l.Present;
    public string Detail => l.PresentDetail;

    public bool Offers(IReadOnlyList<string> paths)
        => shows.CanPresent && paths.Count == 1 && (DeckChecks.IsDeckName(paths[0]) || DeckChecks.IsMacroName(paths[0]));

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        notch.Open("Presentation");
        _ = shows.OpenAsync(paths[0]);
    }
}
