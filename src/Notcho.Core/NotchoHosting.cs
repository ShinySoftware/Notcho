using Shiny;
using Shiny.Maui.Controls;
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
    /// The notch, its window and everything shared behind it, with Core's own chip. The head registers the Platform
    /// implementations and the chips (<c>AddNotchoDefaultChips</c>, then Mirror and AirPlay where it can show them), and
    /// what they ask of it: an ICalendarStore (Shiny.Calendar has none for plain net11.0), Shiny.Audio's services and
    /// Shiny.Net.Http's transfers with SpeechModelDownloads (for Whisper's models), and maybe an
    /// <see cref="IScreenCapture"/> (the Capture tab).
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
                    // Room for the widest and tallest teleprompter Settings allows; every other tab is 640 wide, with the list of tabs beside it.
                    o.MaxWidth = AppSettings.MaxTeleprompterWidth + 40 + Views.PanelArea.SideWidth + Views.PanelArea.Gap;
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
        // them, for the Weather chip's Shiny.Gps).
        builder.UseShiny();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(sp => sp.GetRequiredService<IDispatcherProvider>().GetForCurrentThread()!);
        // Everything marked [Singleton] / [Transient] in Core.
        builder.Services.AddNotchoServices();
        // And in the SDK, shared by Core and the chips: Secrets, RemoteImages, SystemControlsService.
        builder.Services.AddNotchoSdk();
        // Chips: their documents (DocumentDb SQLite, read from today's settings the first time) and the stores made from them.
        builder.Services.AddSingleton<Chips.LegacySettings>();
        builder.Services.AddSingleton(sp => new Chips.ChipStorage(sp.GetRequiredService<Chips.LegacySettings>(), sp.GetService<Microsoft.Extensions.Logging.ILogger<Chips.ChipStorage>>()));
        builder.Services.AddSingleton<Notcho.Chips.IChipSettingsHost>(sp => sp.GetRequiredService<Chips.ChipStorage>());
        builder.Services.AddSingleton<Notcho.Services.ISecretsBackend>(sp => sp.GetRequiredService<Chips.ChipStorage>());
        builder.Services.AddSingleton<Notcho.Chips.INotchSettings>(sp => sp.GetRequiredService<Services.AppSettings>());
        builder.Services.AddSingleton<Notcho.Chips.INotches>(sp => sp.GetRequiredService<Notches>());
        builder.Services.AddSingleton<Notcho.Chips.IChipHost>(sp => sp.GetRequiredService<Chips.ChipRegistry>());
        // English, French and Spanish: each Foo.resx becomes a FooLocalized, registered here.
        builder.Services.AddLocalization();
        builder.Services.AddStronglyTypedLocalizations();
        // After UseShiny's, so the settings store is ready when the language is read from it.
        builder.Services.AddSingleton<IMauiInitializeService, AppLanguageInitializer>();

        // Core's own chip, first: the settings shared by everything, and the items that belong to no feature.
        builder.AddNotchoChip<Chips.CoreChip>();
        return builder;
    }
}
