using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Draw's overlay as where an audience's reactions float up (<see cref="IReactionPlayer"/>), so the audience view hands
/// them over without knowing Draw. Over everything, the slide show included, and in shares; nothing takes the mouse or stays.
/// </summary>
public sealed class DrawReactions(DrawService draw) : IReactionPlayer
{
    public bool CanPlay => draw.IsSupported;

    public void Play(AudienceReaction reaction, string? displayId) => draw.React(reaction.Glyph(), displayId);
}
