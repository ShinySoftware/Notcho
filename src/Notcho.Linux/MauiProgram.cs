using Microsoft.Extensions.Logging;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Shiny;
using Notcho.Linux;
using Notcho.Chips;
using Notcho.Platform;
#if DEBUG
using Microsoft.Maui.DevFlow.Agent.Gtk;
#endif

namespace Notcho;

public static class MauiProgram
{
    /// <summary>
    /// Builds the app. The dependency keeps GObject.Object's public properties readable by reflection under NativeAOT:
    /// Shiny's desktop controls find a GTK window's Handle that way (file drop, in-app keyboard shortcuts, the quick
    /// entry popup), and without it the property is compiled in but can't be found, so dropping files on the notch and
    /// the Teleprompter's keys quietly do nothing.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.DynamicDependency(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties, typeof(GObject.Object))]
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiAppLinuxGtk4<App>()
            .AddLinuxGtk4Essentials()
            .UseNotcho()
            .AddNotchoDefaultChips()
            .UseNotchAirPlay();
        // Gradient backgrounds and the neck's curves for the notch's surfaces, and round corners while it opens.
        NotchSurfaceHandler.Register(builder);
        NotchWindowCorners.Register(builder);
        // On X11 the notch never takes the keyboard but while its panel is typed in, and gives it back after.
        PanelKeyboard.Register(builder);
        // Hidden scroll bars that still scroll (Settings' sidebar, the tabs' lists).
        ScrollBars.Register(builder);

        // GeoClue for the weather's "where I am": after the Weather chip's AddGps, which has no GPS for plain net11.0.
        // The desktop id is what the location agent shows and remembers its answer by: the app's .desktop name.
        // This head's own, not AddLinuxGps: see LinuxGps.
        builder.Services.AddSingleton<Shiny.Locations.IGpsManager>(s => new LinuxGps("net.shiny.notcho", s.GetRequiredService<ILogger<LinuxGps>>()));

        // Before anything else from Shiny.Audio: PulseAudio/PipeWire capture and playback for voice notes.
        builder.Services.AddLinuxAudio();
        // Voice notes' recorder, over the capture above: AddLinuxAudio registers none, and without it the Speech
        // library's services can't be made, so the notch never started.
        builder.Services.AddAudioRecorder();
        // Speech to text is Whisper only (from the Speech chip): Linux has no OS recognizer. It listens through the
        // IAudioSource registered above. Its model downloads: resumable, and carried on after a restart.
        builder.Services.AddHttpClientTransfers<Services.SpeechModelDownloads>();

        // The Capture tab's recordings, through the desktop portal (see LinuxScreenCapture).
        builder.Services.AddLinuxScreenRecorder();

        // Everything marked [Singleton] in this head: the Platform implementations, and a calendar store
        // that says there's no calendar (Shiny.Calendar has none for plain net11.0).
        builder.Services.AddPlatformServices();
        // The edge light only with GTK on X11 (XWayland included): Wayland lets no app keep a click-through window over
        // the others, and with none registered the Presentation chip hides the light.
        if (WindowBackend.IsX11)
        {
            builder.Services.AddSingleton<IEdgeLight, LinuxEdgeLight>();
            // The screen's decorations too, for the same reason; the notch still dresses up under Wayland.
            builder.Services.AddSingleton<IScreenDecor, LinuxScreenDecor>();
            // The side notches' lips and shelf, which have to be placed and kept above the other windows.
            builder.Services.AddSingleton<ISideWindows, LinuxSideWindows>();
            // The plate's window too: placed, kept above or just above the desktop, and a band kept clear with struts.
            builder.Services.AddSingleton<IPlateWindows, LinuxPlateWindows>();
            // Other apps' windows for window sets, through EWMH (there's no Snap on Linux).
            builder.Services.AddSingleton<IAppWindows, LinuxAppWindows>();
            // The Assistant's border and pill while its Screen works, kept above the other windows as the edge light is.
            builder.Services.AddSingleton<IAgentHighlight, LinuxAgentHighlight>();
        }
        // Keys watched anywhere (Dictation's push to talk, Capture's key, the Assistant's voice) and text typed into the app
        // in front: XRecord and XTest on X11, the desktop portal's GlobalShortcuts and RemoteDesktop under Wayland. Only
        // where the session has them: with none registered, Dictation and the rest hide, as on a wlroots desktop.
        var keys = LinuxGlobalKey.Detect();
        if (keys != LinuxInputBackend.None)
            builder.Services.AddSingleton<IGlobalKey>(s => new LinuxGlobalKey(keys, s.GetRequiredService<IDispatcher>(), s.GetRequiredService<ILogger<LinuxGlobalKey>>()));
        var (typing, remoteDesktopVersion) = LinuxTextInserter.Detect();
        if (typing != LinuxInputBackend.None)
            builder.Services.AddSingleton<ITextInserter>(s => new LinuxTextInserter(typing, remoteDesktopVersion, s.GetRequiredService<IClipboardWatcher>(), s.GetRequiredService<ILogger<LinuxTextInserter>>()));
        // The pointer and keyboard driven (a phone's touchpad, another computer's keyboard and mouse) the same ways; one
        // that can't says so, and phones are told this computer can't be driven.
        builder.Services.AddSingleton<IRemoteInput>(s => new LinuxRemoteInput(typing, remoteDesktopVersion, s.GetRequiredService<ILogger<LinuxRemoteInput>>()));
        // The keyboard and mouse taken for driving another computer: the InputCapture portal and libei under Wayland, and
        // XInput2's raw events with a grab in an X11 session, which also tell the person's own hands from XTest's (Drive).
        if (typing == LinuxInputBackend.Portal && PortalInputCapture.Detect())
            builder.Services.AddSingleton<IInputCapture, PortalInputCapture>();
        else if (typing == LinuxInputBackend.X11 && XInput2.IsThere())
            builder.Services.AddSingleton<IInputCapture, X11InputCapture>();
        // This head's own strings (Linux/*.resx), for the classes above. Core's generator made a class of the same
        // name in the same namespace, which InternalsVisibleTo shows here, so the extension method call would be
        // ambiguous: this head's class is named instead, and wins over Core's (that's what CS0436 reports).
#pragma warning disable CS0436
        ServiceCollectionExtensions_Generated.AddStronglyTypedLocalizations(builder.Services);
#pragma warning restore CS0436

#if DEBUG
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
        builder.AddMauiDevFlowAgent();
        builder.Services.AddSingleton<Notcho.Chips.ITodaySource, Notcho.TodaySampleSource>();
#endif
        return builder.Build();
    }
}
