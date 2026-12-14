using System.Diagnostics;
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
/// nothing is ever reported, and hovering works as X says.
/// </summary>
[Singleton]
sealed class LinuxPointerPresence(ILogger<LinuxPointerPresence> logger) : IPointerPresence
{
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

        readonly Gtk.Window native;
        readonly Action<bool> changed;
        readonly IDispatcher dispatcher;
        readonly ILogger logger;
        readonly Gtk.EventControllerLegacy events = Gtk.EventControllerLegacy.New();
        readonly Gtk.EventControllerMotion motion = Gtk.EventControllerMotion.New();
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
            this.Heard();
            return false;
        }

        void OnEnter(Gtk.EventControllerMotion sender, Gtk.EventControllerMotion.EnterSignalArgs args) => this.Heard();

        /// <summary>A leave that did come: the notch hears it too, so there's nothing to find out.</summary>
        void OnLeave(Gtk.EventControllerMotion sender, EventArgs args)
        {
            this.poll = 0;
            this.away = false;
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
