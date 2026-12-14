using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The pointer's whereabouts where XWayland loses track of it: going from the notch straight onto a Wayland window, X can
/// go on saying it's over the notch, and no leave ever comes. GNOME says how long ago anything was last typed, clicked or
/// moved; when that's newer than anything the notch heard, and no other window of Notcho's has the keyboard, the person is
/// somewhere else. Asked only while the pointer is thought to be over the notch. On a desktop without GNOME's idle monitor
/// no lost leave is found out.
/// </summary>
/// <remarks>
/// GTK makes up a motion, and X an enter, when the notch's window is resized under where X last saw the pointer, as it
/// is by opening and closing. So those only count when the pointer has moved since: taken as they come, closing the panel
/// looked like the person coming back, and it opened and closed for as long as they were away.
/// </remarks>
[Singleton]
sealed class LinuxPointerPresence(ILogger<LinuxPointerPresence> logger) : IPointerPresence
{
    const string GtkLibrary = "libgtk-4.so.1";

    [DllImport(GtkLibrary)]
    static extern IntPtr gtk_event_controller_get_current_event(IntPtr controller);

    [DllImport(GtkLibrary)]
    static extern Gdk.EventType gdk_event_get_event_type(IntPtr e);

    public IDisposable Track(Window notch, Action<bool> changed)
        => X11.IsWaylandSession && WindowBackend.IsX11 && notch.Handler?.PlatformView is Gtk.Window native
            ? new Tracking(native, notch.Dispatcher, changed, logger)
            : new Nothing();

    sealed class Nothing : IDisposable
    {
        public void Dispose() { }
    }

    sealed class Tracking : IDisposable
    {
        const int PollMs = 400;

        /// <summary>Input this much newer than the notch's last event wasn't the notch's: more than an event's own delay.</summary>
        static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(700);

        /// <summary>
        /// A panel that shrinks and grows again under a pointer held still (going from tab to tab) is left and entered at
        /// the same place. This soon after, it's the same visit.
        /// </summary>
        static readonly TimeSpan SameVisit = TimeSpan.FromSeconds(1);

        readonly Gtk.Window native;
        readonly Action<bool> changed;
        readonly IDispatcher dispatcher;
        readonly ILogger logger;
        readonly Gtk.EventControllerLegacy events = Gtk.EventControllerLegacy.New();
        readonly Gtk.EventControllerMotion motion = Gtk.EventControllerMotion.New();
        /// <summary>Where X had the pointer when the person last moved it over the notch, or when this began.</summary>
        (int X, int Y)? lastAt;
        long leftAt;
        long heardAt;
        /// <summary>What was heard last when input was first seen going elsewhere.</summary>
        long? suspected;
        /// <summary>The poll going on, numbered so one called off never carries on beside the next; 0 for none.</summary>
        int poll;
        int polls;
        /// <summary>The desktop has no idle monitor to ask: not asked again.</summary>
        bool unavailable;
        bool away;
        bool disposed;

        public Tracking(Gtk.Window native, IDispatcher dispatcher, Action<bool> changed, ILogger logger)
        {
            this.native = native;
            this.dispatcher = dispatcher;
            this.changed = changed;
            this.logger = logger;
            this.lastAt = X11.Pointer(native);
            // Before the views inside see it, so a button or a slider that takes an event still counts.
            this.events.SetPropagationPhase(Gtk.PropagationPhase.Capture);
            this.events.OnEvent += this.OnEvent;
            this.motion.OnEnter += this.OnEnter;
            this.motion.OnLeave += this.OnLeave;
            native.AddController(this.events);
            native.AddController(this.motion);
        }

        bool OnEvent(Gtk.EventControllerLegacy sender, Gtk.EventControllerLegacy.EventSignalArgs args)
        {
            // Not args.Event: the bindings don't know GdkEvent's type and throw.
            var current = gtk_event_controller_get_current_event(sender.Handle.DangerousGetHandle());
            if (current == IntPtr.Zero)
                return false;

            var type = gdk_event_get_event_type(current);
            var pressed = type is Gdk.EventType.ButtonPress or Gdk.EventType.ButtonRelease or Gdk.EventType.Scroll
                or Gdk.EventType.KeyPress or Gdk.EventType.KeyRelease or Gdk.EventType.TouchBegin or Gdk.EventType.TouchUpdate;
            if (pressed || (type == Gdk.EventType.MotionNotify && this.HasMoved()))
                this.Heard();
            return false;
        }

        /// <summary>
        /// Entered by the pointer moving onto the notch, or by the notch growing over where the pointer was last seen,
        /// which says nothing of where it is now.
        /// </summary>
        void OnEnter(Gtk.EventControllerMotion sender, Gtk.EventControllerMotion.EnterSignalArgs args)
        {
            // Heard from just now counts too: the motion that brought it here can come before the enter.
            var last = Math.Max(this.leftAt, this.heardAt);
            var sameVisit = !this.away && last != 0 && Stopwatch.GetElapsedTime(last) < SameVisit;
            if (this.HasMoved() || sameVisit)
            {
                this.Heard();
            }
            else
            {
                this.away = true;
                this.changed(false);
            }
        }

        /// <summary>X has the pointer somewhere new, which only the person moving it does.</summary>
        bool HasMoved()
        {
            var at = X11.Pointer(this.native);
            var moved = at != this.lastAt;
            this.lastAt = at;
            return moved;
        }

        /// <summary>
        /// A leave that did come: the notch hears it too, so there's nothing to find out. One found to be away already
        /// still is: that was the panel closing.
        /// </summary>
        void OnLeave(Gtk.EventControllerMotion sender, EventArgs args)
        {
            this.poll = 0;
            this.leftAt = Stopwatch.GetTimestamp();
        }

        void Heard()
        {
            this.heardAt = Stopwatch.GetTimestamp();
            if (this.away)
            {
                this.away = false;
                this.changed(true);
            }
            if (this.poll == 0 && !this.unavailable)
            {
                this.poll = ++this.polls;
                _ = this.PollAsync(this.poll);
            }
        }

        async Task PollAsync(int mine)
        {
            try
            {
                var connection = DBusConnection.Session;
                while (this.poll == mine)
                {
                    await Task.Delay(PollMs);
                    var asked = Stopwatch.GetTimestamp();
                    var idle = await connection.CallMethodAsync(
                        DBus.Call(connection, "org.gnome.Mutter.IdleMonitor", "/org/gnome/Mutter/IdleMonitor/Core", "org.gnome.Mutter.IdleMonitor", "GetIdletime"),
                        static (Message reply, object? _) => reply.GetBodyReader().ReadUInt64());
                    await this.dispatcher.DispatchAsync(() => this.Check(mine, asked, TimeSpan.FromMilliseconds(idle)));
                }
            }
            catch (Exception ex)
            {
                this.unavailable = true;
                this.logger.LogDebug(ex, "Can't tell when the pointer has left the notch");
            }
        }

        /// <summary>
        /// Away once input has gone elsewhere and, a poll later, the notch has still heard nothing: the first time, the
        /// input may have been its own, on its way.
        /// </summary>
        void Check(int mine, long asked, TimeSpan idle)
        {
            if (this.poll != mine)
                return;

            if (this.suspected == this.heardAt)
            {
                this.poll = 0;
                this.away = true;
                this.changed(false);
                return;
            }
            var elsewhere = Stopwatch.GetElapsedTime(this.heardAt, asked) - idle > Margin && !OtherWindowActive(this.native);
            this.suspected = elsewhere ? this.heardAt : null;
        }

        /// <summary>The search and the other popups are typed in with the pointer still on the notch.</summary>
        static bool OtherWindowActive(Gtk.Window notch)
            => Application.Current?.Windows.Any(w => w.Handler?.PlatformView is Gtk.Window other && other != notch && other.GetIsActive()) == true;

        public void Dispose()
        {
            if (this.disposed)
                return;
            this.disposed = true;
            this.poll = 0;
            this.events.OnEvent -= this.OnEvent;
            this.motion.OnEnter -= this.OnEnter;
            this.motion.OnLeave -= this.OnLeave;
            this.native.RemoveController(this.events);
            this.native.RemoveController(this.motion);
        }
    }
}
