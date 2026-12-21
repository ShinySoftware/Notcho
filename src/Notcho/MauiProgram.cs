using Foundation;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.Maui.Platforms.MacOS.Essentials;
using Microsoft.Maui.Platforms.MacOS.Hosting;
using Shiny;
using Notcho.Chips;
using Notcho.MacOS;
#if DEBUG
using Microsoft.Maui.DevFlow.Agent;
#endif

namespace Notcho;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        MigrateListSettings();

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiAppMacOS<App>()
            .AddMacOSEssentials()
            .UseNotcho()
            .AddNotchoDefaultChips()
            .UseNotchMirror()
            .UseNotchAirPlay();
        // The slide show's surfaces: SkiaSharp's views, and Shiny's AppKit SKCanvasView handler (SkiaSharp has none for
        // net11.0-macos).
        Shiny.Maui.Controls.Office.MauiAppBuilderExtensions.UseShinyOffice(builder);
        // Gradient and frosted glass backgrounds for the notch's surfaces.
        NotchSurfaceHandler.Register(builder);
        // Scroll views that hide their bars keep them hidden: the platform's orientation mapping puts them back.
        MacScrollBars.Register(builder);
        // Quitting ends the process without disposing the services: chip settings still waiting to be written go now.
        // The menu bar shown again first if the plate had taken its place: Notcho isn't there to be it.
        builder.ConfigureLifecycleEvents(events => events.AddMacOS(mac => mac.WillTerminate(_ =>
        {
            IPlatformApplication.Current?.Services.GetService<Notcho.Services.PlateMenuBar>()?.PutBack();
            IPlatformApplication.Current?.Services.GetService<ChipStorage>()?.Flush();
        })));

        builder.Services.AddCalendarStore();
        // The Contacts tab: Shiny.Contacts reads the Contacts framework. Windows and Linux register no store,
        // and have no Contacts tab.
        builder.Services.AddContactStore();
        builder.Services.AddAudioServices();
        // Apple's speech to text, for voice notes, Translation's Speak and the teleprompter following your voice;
        // Whisper (from the Speech chip) is the other choice in Settings, and works with Dictation off.
        builder.Services.AddSpeechToText();
        // Whisper's model downloads: resumable, and carried on after a restart. Shiny.Net.Http has no macOS build of
        // its own, so this is its managed HttpClient loop.
        builder.Services.AddHttpClientTransfers<Services.SpeechModelDownloads>();
        // The Translation tab reads the text and its translation aloud, each in a voice for its language.
        builder.Services.AddTextToSpeech();
        // Everything marked [Singleton] in this head: the Platform implementations, the Capture tab's
        // ScreenCaptureKit capture among them.
        builder.Services.AddPlatformServices();
        // This head's own strings (MacOS/*.resx), for the classes above. Core's generator made a class of the same
        // name in the same namespace, which InternalsVisibleTo shows here, so the extension method call would be
        // ambiguous: this head's class is named instead, and wins over Core's (that's what CS0436 reports).
#pragma warning disable CS0436
        ServiceCollectionExtensions_Generated.AddStronglyTypedLocalizations(builder.Services);
#pragma warning restore CS0436

#if DEBUG
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
        builder.AddMauiDevFlowAgent();
#endif
        return builder.Build();
    }

    /// <summary>
    /// Before settings moved to Shiny's store, the tray and the weather places were saved as NSArrays.
    /// The store keeps lists as JSON strings, so an NSArray still there is rewritten once in that form;
    /// everything else (strings, numbers, switches) was already stored the way the store reads it.
    /// </summary>
    static void MigrateListSettings()
    {
        // This runs before anything else of Core's has been touched, so its JSON types aren't in yet.
        Services.SettingsJson.Register();
        var defaults = NSUserDefaults.StandardUserDefaults;
        foreach (var key in new[] { "TrayFiles", "WeatherPlaces" })
        {
            if (defaults[key] is NSArray array)
                Stores.Default.Set(key, Enumerable.Range(0, (int)array.Count).Select(i => array.GetItem<NSObject>((nuint)i)?.ToString() ?? "").ToArray());
        }
    }
}
