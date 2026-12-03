using Shiny;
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
            .UseNotchMirror();

        builder.Services.AddCalendarStore();
        builder.Services.AddAudioServices();
        // The teleprompter follows your voice, when that's turned on in Settings.
        builder.Services.AddSpeechToText();
        // The Translation tab reads the text and its translation aloud, each in a voice for its language.
        builder.Services.AddTextToSpeech();
        // The Capture tab's recordings: Windows.Graphics.Capture, through Shiny.ScreenRecorder.
        builder.Services.AddScreenRecorder();
        // Everything marked [Singleton] in this head: the Platform implementations, the Capture tab's among them.
        builder.Services.AddPlatformServices();

        return builder.Build();
    }
}
