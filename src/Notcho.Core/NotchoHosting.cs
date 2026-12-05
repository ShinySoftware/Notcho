using Shiny;
using Shiny.Calendar;
using Shiny.Maui.Controls;
using Shiny.Maui.Controls.Camera;
using Shiny.Speech.Parakeet;
using Shiny.Speech.Whisper;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho;

public static class NotchoHosting
{
    /// <summary>How long the notch takes to reshape, in milliseconds.</summary>
    public const double MorphDuration = 260;

    /// <summary>The tallest the notch's window gets, neck and panel together, in points.</summary>
    public const double MaxNotchHeight = 760;

    /// <summary>
    /// The notch, its window and everything shared behind it. The head registers the Platform
    /// implementations, an <see cref="ICalendarStore"/> (Shiny.Calendar has none for plain net11.0),
    /// Shiny.Audio's services and Shiny.Net.Http's transfers with <see cref="SpeechModelDownloads"/> (for Whisper's
    /// models), and may register an <see cref="IScreenCapture"/> (the Capture tab) and call <see cref="UseNotchMirror"/>.
    /// </summary>
    public static MauiAppBuilder UseNotcho(this MauiAppBuilder builder)
    {
        SettingsJson.Register();
        builder
            .UseShinyControls()
            .UseShinyDesktop(cfg => cfg
                .UseFileDrop(o => o.AllowDirectories = true)
                // Tasks are typed into the quick entry popup, as a window of its own over other apps.
                .UseQuickEntryWindow()
                .ConfigureNotch(o =>
                {
                    // Room for the widest and tallest teleprompter Settings allows; every other tab is 640 wide.
                    o.MaxWidth = AppSettings.MaxTeleprompterWidth + 40;
                    o.MaxHeight = MaxNotchHeight;
                    o.MorphDuration = MorphDuration;
                    // Without a hardware notch, hang from the top of the usable area (under the menu bar or a
                    // top taskbar) instead of floating an island below it, out of the way of what's on screen.
                    // A notched screen already gets this shape.
                    o.TopMargin = 0;
                    // On a Mac display without a notch, measure that from the screen's top edge so the notch
                    // sits over the menu bar, flush with the top, the way the hardware one does.
                    o.CoverMenuBar = true;
                    o.Configure = v => v.Shape = NotchShape.Notch;
                }));

        // Launch at login, from Shiny.Core: a login item / startup entry for the running app.
        builder.Services.AddAppStartupInstaller(o =>
        {
            o.Identifier = "net.shiny.notcho";
            o.DisplayName = "Notcho";
        });

        // Shiny's host: IPlatform, the key/value stores and the startup tasks (the GPS listener's restart among
        // them), which Shiny.Gps needs.
        builder.UseShiny();
        // The weather's "where I am": a fix from Shiny.Gps (where it has GPS for the platform), named by its geocoder.
        builder.Services.AddGps();
        builder.Services.AddGeocoding();
        // Whisper, for speech to text on every head without the OS recognizer (and the only one on Linux). Models
        // are never downloaded by themselves: SpeechModels downloads one when it's picked in Settings, through the
        // head's Shiny.Net.Http transfers. Live recognition reads the microphone through Shiny.Audio's IAudioSource.
        builder.Services.AddWhisperTranscriber(new WhisperConfig { AutoDownloadModel = false });
        builder.Services.AddSingleton<WhisperSpeechToTextProvider>();
        // Parakeet (NVIDIA's, through sherpa-onnx): much faster than Whisper, for Dictation's push to talk and as a
        // third engine for everything else. Its models download from Settings too, never by themselves.
        builder.Services.AddParakeetTranscriber(new ParakeetConfig { AutoDownloadModel = false });
        builder.Services.AddSingleton<ParakeetSpeechToTextProvider>();
        builder.Services.AddSingleton(TimeProvider.System);
        // mDNS, on every head: Notcho Drop finds the other Notchos nearby with it (and AirPlay advertises with it).
        // Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux.
        builder.Services.AddMdns();
        builder.Services.AddSingleton(sp => sp.GetRequiredService<IDispatcherProvider>().GetForCurrentThread()!);
        // Everything marked [Singleton] / [Transient] in Core.
        builder.Services.AddNotchoServices();
        // Chips: their documents (DocumentDb SQLite, read from today's settings the first time) and the stores made from them.
        builder.Services.AddSingleton<Chips.LegacySettings>();
        builder.Services.AddSingleton(sp => new Chips.ChipStorage(sp.GetRequiredService<Chips.LegacySettings>()));
        builder.Services.AddSingleton<Notcho.Chips.IChipSettingsHost>(sp => sp.GetRequiredService<Chips.ChipStorage>());
        builder.Services.AddSingleton<Notcho.Chips.INotchSettings>(sp => sp.GetRequiredService<Services.AppSettings>());
        builder.Services.AddSingleton<Notcho.Chips.INotches>(sp => sp.GetRequiredService<Notches>());
        builder.Services.AddSingleton<Notcho.Chips.IChipHost>(sp => sp.GetRequiredService<Chips.ChipRegistry>());
        // English, French and Spanish: each Foo.resx becomes a FooLocalized, registered here.
        builder.Services.AddLocalization();
        builder.Services.AddStronglyTypedLocalizations();
        // After UseShiny's, so the settings store is ready when the language is read from it.
        builder.Services.AddSingleton<IMauiInitializeService, AppLanguageInitializer>();

        // The chips every head has, in strip order. (SPIKE: here in Core; for real, AddNotchoDefaultChips in a project
        // of its own that references every chip, so Core never does.)
        builder.AddNotchoChip<Chips.CoreChip>();
        builder.AddNotchoChip<Tray.TrayLibrary>();
        builder.AddNotchoChip<Chips.WeatherChip>();
        builder.AddNotchoChip<Chips.TimerChip>();
        return builder;
    }

    /// <summary>
    /// AirPlay: phones, tablets and Macs mirror their screen to Notcho. Advertised with the mDNS that
    /// <see cref="UseNotcho"/> registers (the platform's own Bonjour on macOS). Without this call there's no receiver and no setting for it.
    /// </summary>
    public static MauiAppBuilder UseNotchAirPlay(this MauiAppBuilder builder)
    {
        builder.Services.AddSingleton<AirPlaySupport>();
        return builder;
    }

    /// <summary>
    /// The Mirror tab, on a head with a camera handler (Shiny's CameraView has none on GTK). Without this
    /// call there's no tab and no setting for it.
    /// </summary>
    public static MauiAppBuilder UseNotchMirror(this MauiAppBuilder builder)
    {
        builder.UseShinyCamera();
        builder.Services.AddSingleton<MirrorSupport>();
        return builder;
    }
}

/// <summary>Registered by <see cref="NotchoHosting.UseNotchAirPlay"/>: this head can receive mirrored screens.</summary>
public sealed class AirPlaySupport;

/// <summary>Registered by <see cref="NotchoHosting.UseNotchMirror"/>: this head can show the camera.</summary>
public sealed class MirrorSupport;
