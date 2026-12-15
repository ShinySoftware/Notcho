using Foundation;
using Notcho.Platform;
using Shiny;

namespace Notcho.MacOS;

/// <summary>
/// An <c>NSProcessInfo</c> activity, user initiated: App Nap leaves Notcho at full speed while it's held, and the Mac
/// doesn't fall idle asleep in the middle of it. The display may still sleep.
/// </summary>
[Singleton]
sealed class MacBusyWork : IBusyWork
{
    public IDisposable Begin(string reason)
    {
        var activity = NSProcessInfo.ProcessInfo.BeginActivity(NSActivityOptions.UserInitiated, reason);
        return new Ended(() => NSProcessInfo.ProcessInfo.EndActivity(activity));
    }

    sealed class Ended(Action end) : IDisposable
    {
        int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.done, 1) == 0)
                end();
        }
    }
}
