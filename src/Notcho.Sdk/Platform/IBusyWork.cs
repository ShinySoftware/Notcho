namespace Notcho.Platform;

/// <summary>
/// Tells the system that work someone asked for is under way, so it runs at full speed until it ends even with no
/// window showing: on a Mac, App Nap would otherwise slow an app whose panel is closed. Heads where nothing slows a
/// background app (Windows, Linux) have none, and a feature then simply works without it.
/// </summary>
public interface IBusyWork
{
    /// <summary>Starts the work; disposing what's returned ends it. <paramref name="reason"/> is for the system's own lists.</summary>
    IDisposable Begin(string reason);
}
