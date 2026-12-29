namespace Notcho.Services;

/// <summary>
/// Somewhere a port on this computer can be watched, so a feature that lists ports (Ports) can offer to keep an eye on one
/// without knowing who does it: Uptime registers it, as a port watch on <c>localhost</c>. A head or a build without Uptime
/// has none, and the feature offers nothing. There's no event: it's asked again whenever the list is drawn, which is often
/// enough for something that changes only when the person watches a port.
/// </summary>
public interface IPortWatches
{
    /// <summary>Whether this computer's port is watched already.</summary>
    bool IsWatched(int port);

    /// <summary>
    /// Watches this computer's port from now on, called <paramref name="name"/> (the project or the process listening);
    /// false when it couldn't be (a port out of range), and nothing new when it's watched already.
    /// </summary>
    bool Watch(int port, string name);
}
