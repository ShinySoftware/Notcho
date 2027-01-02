using Notcho.Chips;

namespace Notcho;

public static class DefaultChips
{
    /// <summary>
    /// Every chip Notcho has, after Notcho.Core's own: the libraries others build on first, then the features, in the order
    /// their tabs come in. A head adds Mirror and AirPlay itself, where it can show them.
    /// </summary>
    public static MauiAppBuilder AddNotchoDefaultChips(this MauiAppBuilder builder)
    {
        builder.AddNotchoChip<TrayLibrary>();
        builder.AddNotchoChip<ClipboardLibrary>();
        builder.AddNotchoChip<SpeechChip>();
        builder.AddNotchoChip<ConvertLibrary>();
        builder.AddNotchoChip<CaptureLibrary>();
        builder.AddNotchoChip<DavLibrary>();
        builder.AddNotchoChip<ComputersLibrary>();
        builder.AddNotchoChip<FeedbackLibrary>();
        builder.AddNotchoChip<PresentationChip>();
        builder.AddNotchoChip<DrawChip>();
        builder.AddNotchoChip<SnapChip>();
        builder.AddNotchoChip<MediaChip>();
        builder.AddNotchoChip<SoundChip>();
        builder.AddNotchoChip<DeckChip>();
        builder.AddNotchoChip<LightsChip>();
        builder.AddNotchoChip<ScanChip>();
        builder.AddNotchoChip<WeatherChip>();
        builder.AddNotchoChip<CalendarChip>();
        builder.AddNotchoChip<SportsChip>();
        builder.AddNotchoChip<TimerChip>();
        builder.AddNotchoChip<WorldClockChip>();
        builder.AddNotchoChip<AwakeChip>();
        builder.AddNotchoChip<OnAirChip>();
        builder.AddNotchoChip<StocksChip>();
        builder.AddNotchoChip<UptimeChip>();
        builder.AddNotchoChip<NewsChip>();
        builder.AddNotchoChip<SocialChip>();
        builder.AddNotchoChip<CodeChip>();
        builder.AddNotchoChip<ContactsChip>();
        builder.AddNotchoChip<CalculatorChip>();
        builder.AddNotchoChip<UnitsChip>();
        builder.AddNotchoChip<CurrencyChip>();
        builder.AddNotchoChip<TodayChip>();
        builder.AddNotchoChip<ConverterChip>();
        builder.AddNotchoChip<PasswordsChip>();
        builder.AddNotchoChip<PrompterChip>();
        builder.AddNotchoChip<TranslationChip>();
        builder.AddNotchoChip<EpisodeChip>();
        builder.AddNotchoChip<MinutesChip>();
        builder.AddNotchoChip<PostChip>();
        builder.AddNotchoChip<TrayChip>();
        builder.AddNotchoChip<ShareChip>();
        builder.AddNotchoChip<ClipboardChip>();
        builder.AddNotchoChip<KvmChip>();
        builder.AddNotchoChip<NotesChip>();
        builder.AddNotchoChip<TasksChip>();
        builder.AddNotchoChip<StatsChip>();
        builder.AddNotchoChip<ProcessesChip>();
        builder.AddNotchoChip<MenuBarChip>();
        builder.AddNotchoChip<CaptureChip>();
        builder.AddNotchoChip<SidesChip>();
        builder.AddNotchoChip<WindowSetsChip>();
        builder.AddNotchoChip<HoverChip>();
        builder.AddNotchoChip<QuickEditsChip>();
        builder.AddNotchoChip<DisplayChip>();
        builder.AddNotchoChip<CleanChip>();
        builder.AddNotchoChip<TidyChip>();
        builder.AddNotchoChip<DiskMapChip>();
        builder.AddNotchoChip<DuplicatesChip>();
        builder.AddNotchoChip<UninstallChip>();
        builder.AddNotchoChip<InUseChip>();
        builder.AddNotchoChip<HostsChip>();
        builder.AddNotchoChip<PortsChip>();
        builder.AddNotchoChip<PixelsChip>();
        builder.AddNotchoChip<DecorChip>();
        builder.AddNotchoChip<AssistantChip>();
        builder.AddNotchoChip<DictationChip>();
        return builder;
    }
}
