using AppKit;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The app in front before this one, kept from the workspace's activation news (Notcho never counted, as the notch
/// comes and goes over every app), and brought forward again through <c>NSRunningApplication</c>, never a posted ⌘Tab.
/// </summary>
[Singleton]
sealed class MacAppSwitcher : IAppSwitcher, IDisposable
{
    readonly NSObject observer;
    int current, previous;

    public MacAppSwitcher()
    {
        var own = Environment.ProcessId;
        this.current = NSWorkspace.SharedWorkspace.FrontmostApplication?.ProcessIdentifier ?? 0;
        this.observer = NSWorkspace.SharedWorkspace.NotificationCenter.AddObserver(NSWorkspace.DidActivateApplicationNotification, note =>
        {
            var app = note.UserInfo?["NSWorkspaceApplicationKey"] as NSRunningApplication;
            var pid = app?.ProcessIdentifier ?? 0;
            if (pid == 0 || pid == own || pid == this.current)
                return;
            this.previous = this.current;
            this.current = pid;
        });
    }

    public bool IsSupported => true;

    public bool SwitchBack()
    {
        var app = this.previous == 0 ? null : NSRunningApplication.GetRunningApplication(this.previous);
        if (app == null || app.Terminated)
            return false;
        return app.Activate(NSApplicationActivationOptions.ActivateAllWindows);
    }

    public void Dispose() => NSWorkspace.SharedWorkspace.NotificationCenter.RemoveObserver(this.observer);
}
