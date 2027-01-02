using Microsoft.Extensions.DependencyInjection.Extensions;
using Shiny;
#if DEBUG
using Microsoft.Extensions.Logging;
using Microsoft.Maui.DevFlow.Agent;
#endif
using Notcho.Chips;
using Notcho.Windows;

namespace Notcho;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseNotcho()
            .AddNotchoDefaultChips()
            .UseNotchMirror()
            .UseNotchAirPlay();
        // MAUI's essentials for WinUI aren't put in the container as the Mac's and Linux's heads put theirs: everything takes
        // them from there, never from the statics, so they're registered here (the one place their statics are read).
        builder.Services.TryAddSingleton(Microsoft.Maui.ApplicationModel.DataTransfer.Clipboard.Default);
        builder.Services.TryAddSingleton(Microsoft.Maui.ApplicationModel.Launcher.Default);
        builder.Services.TryAddSingleton(Microsoft.Maui.ApplicationModel.AppInfo.Current);
        // What's beside the open panel's neck is left out of the notch's window, so the desktop shows there.
        NotchWindowCutout.Register(builder);
        // The slide show's surfaces: SkiaSharp's views (its SKCanvasView handler for WinUI).
        Shiny.Maui.Controls.Office.MauiAppBuilderExtensions.UseShinyOffice(builder);

        builder.Services.AddCalendarStore();
        builder.Services.AddAudioServices();
        // Windows' speech to text, for voice notes, Translation's Speak and the teleprompter following your voice;
        // Whisper (from the Speech chip) is the other choice in Settings, and the one that can transcribe a recorded note.
        builder.Services.AddSpeechToText();
        // Whisper's model downloads: resumable, and carried on after a restart (the managed HttpClient loop).
        builder.Services.AddHttpTransfers<Services.SpeechModelDownloads>();
        // The Translation tab reads the text and its translation aloud, each in a voice for its language.
        builder.Services.AddTextToSpeech();
        // The Capture tab's recordings: Windows.Graphics.Capture, through Shiny.ScreenRecorder.
        builder.Services.AddScreenRecorder();
        // Everything marked [Singleton] in this head: the Platform implementations, the Capture tab's among them.
        builder.Services.AddPlatformServices();
        // This head's own strings (Windows/*.resx), for the classes above. Core's generator made a class of the same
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
