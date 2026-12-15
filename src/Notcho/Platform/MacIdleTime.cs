using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The time since the last input of any kind in this login session, from Quartz's event source (what the screen saver
/// goes by). Needs no permission: it says when, never what.
/// </summary>
[Singleton]
sealed class MacIdleTime : IIdleTime
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    /// <summary>kCGEventSourceStateCombinedSessionState: every source in the session, hardware and posted alike.</summary>
    const int CombinedSession = 0;

    /// <summary>kCGAnyInputEventType.</summary>
    const uint AnyInput = 0xFFFFFFFF;

    [DllImport(CoreGraphicsLib)]
    static extern double CGEventSourceSecondsSinceLastEventType(int stateId, uint eventType);

    public TimeSpan? SinceInput()
    {
        var seconds = CGEventSourceSecondsSinceLastEventType(CombinedSession, AnyInput);
        return Double.IsFinite(seconds) && seconds >= 0 ? TimeSpan.FromSeconds(seconds) : null;
    }
}
