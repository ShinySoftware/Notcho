using AppKit;
using Foundation;
using Microsoft.Maui.Platforms.MacOS.Platform;

namespace Notcho;

[Register("Program")]
public class Program : MacOSMauiApplication
{
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

    // The app lives in the notch: closing Settings must not quit it.
    public override bool ApplicationShouldTerminateAfterLastWindowClosed(NSApplication sender) => false;

    // There's no Dock or menu-bar icon, so launching the app again while it's running (Finder,
    // Spotlight, Launchpad) is the way back to Settings if the notch can't be reached.
    public override bool ApplicationShouldHandleReopen(NSApplication sender, bool hasVisibleWindows)
    {
        (Microsoft.Maui.Controls.Application.Current as App)?.ShowSettings();
        return false;
    }

    public static void Main(string[] args)
    {
        KeepBaseDirectoryInTheBundle();

        // Updated from a copy still named Shiny Notch: renamed to Notcho.app and opened again from there.
        if (LegacyBundleName.RenameAndRelaunch())
            return;

        NSApplication.Init();
        NSApplication.SharedApplication.Delegate = new Program();
        NSApplication.Main(args);
    }

    /// <summary>
    /// Points <see cref="AppContext.BaseDirectory"/> at Contents/MonoBundle, where the build puts every file that goes
    /// beside the code: AirPlay's FairPlay helper, the slide show's fonts, and Whisper's libraries (which it looks for
    /// under the base directory). Under the JIT that's where it is already; under NativeAOT it would be the executable's
    /// own folder (Contents/MacOS), and all three would go missing. Set first thing, before anything asks for it.
    /// </summary>
    static void KeepBaseDirectoryInTheBundle()
    {
        var executable = Environment.ProcessPath;
        var contents = executable == null ? null : Path.GetDirectoryName(Path.GetDirectoryName(executable));
        var monoBundle = contents == null ? null : Path.Combine(contents, "MonoBundle");
        if (monoBundle != null && Directory.Exists(monoBundle))
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", monoBundle + Path.DirectorySeparatorChar);
    }
}
