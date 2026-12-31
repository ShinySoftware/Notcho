using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.Win32;
using Shiny;
using Notcho.Platform;
using Launcher = Windows.System.Launcher;
using MauiWindow = Microsoft.Maui.Controls.Window;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>AppWindow for showing and hiding, SystemEvents for displays, ms-settings: for the rest.</summary>
[Singleton]
sealed partial class WindowsPlatformShell : IPlatformShell
{
    const uint MB_ICONASTERISK = 0x40;

    readonly WindowsPlatformShellLocalized l;
    readonly IDispatcher dispatcher;
    EventHandler? screensChanged;
    bool observingScreens;

    public WindowsPlatformShell(IDispatcher dispatcher, Notcho.Windows.WindowsPlatformShellLocalized l)
    {
        this.dispatcher = dispatcher;
        this.l = l;
    }

    /// <summary>
    /// The windows asked to stay hidden until they're presented. MAUI activates the first window after its handler is set,
    /// which shows it again, so the app's first window (with nothing in it where Settings are in the panel) stood empty on
    /// the desktop; one of these that's shown other than by <see cref="Present"/> is hidden again.
    /// </summary>
    readonly HashSet<AppWindow> keptHidden = [];

    public void Hide(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;
        var app = native.AppWindow;
        if (this.keptHidden.Add(app))
            app.Changed += this.OnWindowChanged;
        app.Hide();
    }

    void OnWindowChanged(AppWindow app, AppWindowChangedEventArgs args)
    {
        if (args.DidVisibilityChange && app.IsVisible && this.keptHidden.Contains(app))
            app.Hide();
    }

    public void Present(MauiWindow window)
    {
        if (window.Handler?.PlatformView is not WinUIWindow native)
            return;

        var app = native.AppWindow;
        if (this.keptHidden.Remove(app))
            app.Changed -= this.OnWindowChanged;
        app.Show();

        // Centred on the display it's on, in that display's work area (clear of the taskbar).
        var area = DisplayArea.GetFromWindowId(app.Id, DisplayAreaFallback.Nearest).WorkArea;
        app.Move(new global::Windows.Graphics.PointInt32(
            area.X + (area.Width - app.Size.Width) / 2,
            area.Y + (area.Height - app.Size.Height) / 2
        ));

        native.Activate();
        // Activate alone doesn't take the foreground from another app; a hidden app has to ask.
        SetForegroundWindow(Win32Interop.GetWindowFromWindowId(app.Id));
    }

    public void Quit() => Microsoft.Maui.Controls.Application.Current?.Quit();

    public event EventHandler? ScreensChanged
    {
        add
        {
            this.screensChanged += value;
            if (this.observingScreens)
                return;
            this.observingScreens = true;
            // Raised on SystemEvents' own thread: hop back before anyone touches the notch.
            SystemEvents.DisplaySettingsChanged += (_, _) =>
                this.dispatcher.Dispatch(() => this.screensChanged?.Invoke(this, EventArgs.Empty));
        }
        remove => this.screensChanged -= value;
    }

    public void PlayAlert() => MessageBeep(MB_ICONASTERISK);

    /// <summary>
    /// The interface sounds, copied once into memory that never moves: PlaySound reads an asynchronous sound from the
    /// buffer it's given while it plays.
    /// </summary>
    readonly Dictionary<string, IntPtr> interfaceSounds = [];

    const uint SndAsync = 0x0001;
    const uint SndNoDefault = 0x0002;
    const uint SndMemory = 0x0004;

    public void PlayInterfaceSound(string name, byte[] wav)
    {
        if (!this.interfaceSounds.TryGetValue(name, out var buffer))
        {
            buffer = Marshal.AllocHGlobal(wav.Length);
            Marshal.Copy(wav, 0, buffer, wav.Length);
            this.interfaceSounds[name] = buffer;
        }
        PlaySound(buffer, IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    public bool OpenCalendarPrivacySettings()
    {
        _ = Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-calendar"));
        return true;
    }

    public string LoginItemsLocation => this.l.LoginItemsLocation;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hwnd);
}
