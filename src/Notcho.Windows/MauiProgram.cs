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
        // Windows' speech to text, for voice notes, Translation's Speak and the teleprompter following your voice;
        // Whisper (from UseNotcho) is the other choice in Settings, and the one that can transcribe a recorded note.
        builder.Services.AddSpeechToText();
        // Whisper's model downloads: resumable, and carried on after a restart (the managed HttpClient loop).
        builder.Services.AddHttpTransfers<Services.SpeechModelDownloads>();
        // The Translation tab reads the text and its translation aloud, each in a voice for its language.
        builder.Services.AddTextToSpeech();
        // The Capture tab's recordings: Windows.Graphics.Capture, through Shiny.ScreenRecorder.
        builder.Services.AddScreenRecorder();
        // Everything marked [Singleton] in this head: the Platform implementations, the Capture tab's among them.
        builder.Services.AddPlatformServices();

        return builder.Build();
    }
}
