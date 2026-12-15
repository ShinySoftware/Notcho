using Notcho.Services;

namespace Notcho.Chips;

/// <summary>An automatic update waits while presentation mode is on: a restart mid-talk would put back the desktop and close the show.</summary>
sealed class PresentationUpdateBlocker(PresentationService presentation, PresentationUpdateBlockerLocalized l) : IUpdateBlocker
{
    public string? Blocking => presentation.IsOn ? l.Presenting : null;
}
