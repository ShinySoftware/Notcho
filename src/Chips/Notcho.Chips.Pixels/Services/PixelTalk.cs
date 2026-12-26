using Notcho.Chips;
using Notcho.Pixels;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// What Pixel Pals' characters say, and what they hear about: a timer running out, a new song, the battery, something wrong
/// that the notch is showing. It only ever says that something happened, never a song's name or a site's: the bubbles are on
/// a desktop anyone can see.
/// </summary>
[Singleton(AsSelf = true)]
sealed class PixelTalk(
    PixelsSettings settings,
    PixelWorlds worlds,
    Notcho.Services.PixelTalkLocalized l,
    IDispatcher dispatcher,
    Celebrations celebrations,
    IEnumerable<INowPlayingService> players,
    IEnumerable<IBatteryReader> batteries,
    IEnumerable<INotchAttention> attentions,
    IEnumerable<IPresentationMode> presentation
) : IPixelTalk, IChipLifecycle
{
    /// <summary>Between the lines of a group in the strings.</summary>
    const char Between = '|';
    /// <summary>The battery's low from here down, off the charger.</summary>
    const double LowBattery = 20;
    /// <summary>Songs change every few minutes: they aren't all worth a word.</summary>
    static readonly TimeSpan BetweenSongs = TimeSpan.FromMinutes(8);

    readonly INowPlayingService? player = players.FirstOrDefault();
    readonly IBatteryReader? battery = batteries.FirstOrDefault();
    readonly IReadOnlyList<INotchAttention> attentions = attentions.ToList();
    readonly IPresentationMode? presentation = presentation.FirstOrDefault();
    string? track;
    DateTime songAt = DateTime.MinValue;
    BatteryReading? charge;
    bool trouble;

    public Task StartAsync(CancellationToken ct)
    {
        worlds.Talk = this;
        this.track = this.player?.Current?.TrackKey;
        this.charge = this.battery?.Read();
        this.trouble = this.attentions.Any(a => a.Attention != null);
        celebrations.Celebrated += this.OnCelebrated;
        this.player?.Changed += this.OnPlayer;
        this.battery?.Changed += this.OnBattery;
        foreach (var attention in this.attentions)
            attention.Changed += this.OnAttention;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        celebrations.Celebrated -= this.OnCelebrated;
        this.player?.Changed -= this.OnPlayer;
        this.battery?.Changed -= this.OnBattery;
        foreach (var attention in this.attentions)
            attention.Changed -= this.OnAttention;
        return Task.CompletedTask;
    }

    void OnCelebrated(object? sender, string what)
    {
        PixelNews? news = what switch
        {
            "timer" => PixelNews.Timer,
            "new year" => PixelNews.NewYear,
            _ => null
        };
        if (news is { } happened)
            dispatcher.Dispatch(() => worlds.Tell(happened));
    }

    void OnPlayer(object? sender, EventArgs e) => dispatcher.Dispatch(() =>
    {
        if (this.player?.Current is not { IsPlaying: true } playing || playing.TrackKey == this.track)
            return;
        this.track = playing.TrackKey;
        if (DateTime.Now - this.songAt < BetweenSongs)
            return;
        this.songAt = DateTime.Now;
        worlds.Tell(PixelNews.Song);
    });

    void OnBattery(object? sender, EventArgs e) => dispatcher.Dispatch(() =>
    {
        var before = this.charge;
        this.charge = this.battery?.Read();
        if (Heard(before, this.charge) is { } news)
            worlds.Tell(news);
    });

    /// <summary>What's worth saying about the battery going from one reading to the next, if anything.</summary>
    internal static PixelNews? Heard(BatteryReading? before, BatteryReading? now)
    {
        if (before is not { } was || now is not { } reads)
            return null;
        if (reads.OnPower)
            return was.OnPower ? null : PixelNews.PluggedIn;
        return reads.Percent <= LowBattery && (was.Percent > LowBattery || was.OnPower) ? PixelNews.BatteryLow : null;
    }

    void OnAttention(object? sender, EventArgs e) => dispatcher.Dispatch(() =>
    {
        // Presentation mode only hides what's wrong: it isn't put right by it.
        if (this.presentation?.IsOn == true)
            return;
        var wrong = this.attentions.Any(a => a.Attention != null);
        if (wrong == this.trouble)
            return;
        this.trouble = wrong;
        worlds.Tell(wrong ? PixelNews.Trouble : PixelNews.TroubleOver);
    });

    public IReadOnlyList<string> Chatter(string actor, double hour, PixelTheme theme)
    {
        if (!settings.PixelsChatter)
            return [];
        // An animal only has its own.
        if (this.Animal(actor) is { } sounds)
            return Lines(sounds);
        List<string> lines = [.. Lines(l.Anyone), .. Lines(this.Own(actor))];
        if (hour is >= 5 and < 11)
            lines.AddRange(Lines(l.Morning));
        if (hour is >= 22 or < 5)
            lines.AddRange(Lines(l.Night));
        if (theme == PixelTheme.Christmas)
            lines.AddRange(Lines(l.Christmas));
        return lines;
    }

    public IReadOnlyList<string> Hello(string actor) => settings.PixelsChatter ? Lines(this.Animal(actor) ?? l.Hello) : [];

    public IReadOnlyList<string> About(PixelNews news) => !settings.PixelsMentions ? [] : Lines(news switch
    {
        PixelNews.Timer => l.NewsTimer,
        PixelNews.NewYear => l.NewsNewYear,
        PixelNews.Song => l.NewsSong,
        PixelNews.BatteryLow => l.NewsBatteryLow,
        PixelNews.PluggedIn => l.NewsPluggedIn,
        PixelNews.Trouble => l.NewsTrouble,
        _ => l.NewsTroubleOver
    });

    string? Animal(string actor) => actor switch
    {
        "cat" => l.Cat,
        "dog" => l.Dog,
        "pigeon" => l.Pigeon,
        "frog" => l.Frog,
        "robot" => l.Robot,
        _ => null
    };

    string Own(string actor) => actor switch
    {
        "camper" => l.Camper,
        "skeleton" => l.Skeleton,
        "chip" => l.Nacho,
        "person" => l.Homebody,
        "captain" or "helm" or "science" => l.Crew,
        "hero" or "rival" or "sage" or "pilot" => l.Spacers,
        _ => l.Townsfolk
    };

    static string[] Lines(string group) => group.Split(Between, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
