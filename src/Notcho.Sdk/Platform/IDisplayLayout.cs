namespace Notcho.Platform;

/// <summary>
/// Where this computer's displays are, for a head that can say so without moving windows (Linux, whose
/// <see cref="IWindowSnapper"/> isn't built): the Keyboard and Mouse feature reads its edges from here when there's no
/// snapper. A head with a snapper needs none, as <see cref="IWindowSnapper.Displays"/> says the same.
/// </summary>
public interface IDisplayLayout
{
    /// <summary>Every display, the primary one first, in the head's units (as <see cref="SnapDisplay"/> has them). On the main thread.</summary>
    IReadOnlyList<SnapDisplay> Displays();
}
