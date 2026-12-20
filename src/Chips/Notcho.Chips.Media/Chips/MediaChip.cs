using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// What's playing: its tab, the artwork and bars on the closed notch (with its buttons, when the notch opens on a click),
/// its tile on the plate, its keys and dial, its page on the phone, and the panel opening on a new song.
/// </summary>
public sealed class MediaChip : NotchoChip
{
    public override string Id => "media";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<MediaTab>(t =>
        {
            t.Id = "Media";
            t.Symbol = "music.note";
            t.Name = sp => sp.GetRequiredService<MediaChipLocalized>().Media;
            t.Keywords = sp => sp.GetRequiredService<MediaChipLocalized>().MediaKeywords;
            t.Group = TabGroup.Now;
            t.GroupOrder = 0;
            t.StripByDefault = 0;
            t.HasOwnPlayButton = true;
            t.RebuildOn<INowPlayingService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The position is carried forward between readings; opening the player is the moment to take one.
            t.OnOpen = sp => sp.GetRequiredService<INowPlayingService>().Refresh();
        });
        chip.Services.AddSingleton<MusicButtonPresses>();
        chip.Notch<MediaNotch>();
        chip.Item<MusicItem>();
        chip.Item<MusicButtonsItem>();
        chip.DeckActions<MediaDeckActions>();
        // The phone's Music page: what's playing, its artwork, and play/pause, previous, next and seeking.
        chip.Services.AddSingleton<DeckMusic>();
        chip.DeckPage<MusicModule>();
        chip.Services.AddSingleton<MediaStart>();
        chip.Lifecycle<MediaStart>();
    }
}

/// <summary>Following the player from launch.</summary>
sealed class MediaStart(INowPlayingService media) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        media.Start();
        return Task.CompletedTask;
    }
}

/// <summary>When the closed notch's own music buttons were last clicked, so skipping from them doesn't pop the panel open.</summary>
sealed class MusicButtonPresses
{
    public DateTimeOffset At { get; set; } = DateTimeOffset.MinValue;
}

/// <summary>
/// A new song (not a play/pause, and not the first one seen at launch) opens Now Playing for a few seconds, if the panel
/// isn't already open. Hovering keeps it. The position counts by the second while it plays on its tab.
/// </summary>
sealed class MediaNotch(INowPlayingService media, INotchSettings settings, MusicButtonPresses presses, TimeProvider time) : NotchBehaviour
{
    /// <summary>How long a new song holds the panel open when nobody is hovering it.</summary>
    static readonly TimeSpan TrackChangeHold = TimeSpan.FromSeconds(4);
    /// <summary>A new song this soon after the notch's own next or previous was asked for, so it doesn't pop the panel open.</summary>
    static readonly TimeSpan ButtonTrackChangeGuard = TimeSpan.FromSeconds(3);

    /// <summary>The last song seen, so a new one can be told from a play/pause or a refresh.</summary>
    string? lastTrackKey;

    public override void Attach(INotch notch) => this.On(h => media.Changed += h, h => media.Changed -= h, () => this.PopOpenOnNewTrack(notch));

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Media") && media.Current?.IsPlaying == true;

    void PopOpenOnNewTrack(INotch notch)
    {
        var now = media.Current;
        var previous = this.lastTrackKey;
        this.lastTrackKey = now?.TrackKey ?? previous;
        if (now is not { IsPlaying: true } || previous == null || now.TrackKey == previous)
            return;
        if (!settings.ShowTrackChanges || notch.IsOpen)
            return;
        // Skipped from the closed notch's own buttons: the point of those is not opening it.
        if (time.GetUtcNow() - presses.At < ButtonTrackChangeGuard)
            return;
        notch.PopOpen("Media", TrackChangeHold);
    }
}

/// <summary>What's playing: its artwork and bars on the closed notch, in the artwork's colour; its tile on the plate.</summary>
sealed class MusicItem : NotchItem
{
    const double ArtworkSize = 22;
    const double BarsWidth = 16;
    readonly INowPlayingService media;
    readonly MediaChipLocalized l;
    readonly MediaPlateLocalized plate;

    public MusicItem(INowPlayingService media, MediaChipLocalized l, MediaPlateLocalized plate)
    {
        this.media = media;
        this.l = l;
        this.plate = plate;
        media.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Music";
    public override string Name => this.l.ItemMusic;
    public override string Symbol => "music.note";
    public override Color Color => Ui.Red;
    public override string Tab => "Media";
    public override int? PeekSettingsOrder => 0;
    public override int PeekOrder => 10;
    public override int? PlateSettingsOrder => 0;
    public override string Key => $"{this.media.Current?.TrackKey}|{this.media.Current?.IsPlaying}|{this.media.Artwork?.Length}";

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.media.Current is not { } now)
            return null;
        // The artwork and its bars are one part: they shouldn't be split across the camera.
        var music = new HorizontalStackLayout
        {
            Spacing = PeekKit.WingSpacing,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Artwork(this.media.Artwork, ArtworkSize, 6),
                MusicBars.Create(now.TrackKey, now.IsPlaying, this.media.ArtworkColor ?? Ui.Text, BarsWidth, 14)
            }
        };
        return new PeekPart(music, ArtworkSize + PeekKit.WingSpacing + BarsWidth);
    }

    /// <summary>The artwork and the song's name when medium; when large, who it's by and the player's buttons too.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        if (size == WidgetSize.Small || this.media.Current is not { } now)
            return base.Widget(kit, size);
        var title = PeekKit.Text(now.Title, PeekKit.RightTextSize, Ui.Text, Math.Min(PeekKit.TextWidth(now.Title), 140));
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.VerticalOptions = LayoutOptions.Center;
        var part = PeekKit.Beside(new PeekPart(Ui.Artwork(this.media.Artwork, ArtworkSize, 6), ArtworkSize), new PeekPart(title, title.WidthRequest));
        if (size == WidgetSize.Medium)
            return part;
        if (now.Artist is { Length: > 0 } artist)
            part = PeekKit.More(part, artist, out _, most: 110);
        part = PeekKit.Beside(part, Button("backward.fill", this.plate.Previous, this.media.Previous));
        part = PeekKit.Beside(part, Button(now.IsPlaying ? "pause.fill" : "play.fill", this.plate.PlayPause, this.media.PlayPause));
        return PeekKit.Beside(part, Button("forward.fill", this.plate.Next, this.media.Next));

        PeekPart Button(string symbol, string hint, Action act)
        {
            const double Glyph = 11;
            var padding = new Thickness(4, 4);
            return new PeekPart(Ui.SymbolButton(symbol, () =>
            {
                kit.Pressed();
                act();
            }, Glyph, Ui.Text, hint, padding: padding), Ui.SymbolBox(Glyph) + padding.HorizontalThickness);
        }
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.media.Current is not { } now)
            return null;
        var art = Ui.Artwork(this.media.Artwork, kit.M.Art, 6);
        var title = kit.Main(now.Title, width: -1);
        title.MaximumWidthRequest = kit.TitleWidth;
        var artist = kit.Sub(now.Artist);
        artist.MaximumWidthRequest = kit.TitleWidth;
        var body = kit.Row(art, kit.Lines(title, artist));

        var size = kit.M.Symbol * 0.7;
        var play = Ui.SymbolButton(now.IsPlaying ? "pause.fill" : "play.fill", this.media.PlayPause, size, Ui.Text, this.plate.PlayPause);
        var buttons = kit.M.TwoLines
            ? new View[] { Ui.SymbolButton("backward.fill", this.media.Previous, size, Ui.Text, this.plate.Previous), play, Ui.SymbolButton("forward.fill", this.media.Next, size, Ui.Text, this.plate.Next) }
            : [play];
        return kit.Tile(this, body, null, buttons);
    }
}

/// <summary>The music buttons asked for in Settings ▸ Notch, on the closed notch while there's a track: only when it opens on a click.</summary>
sealed class MusicButtonsItem : NotchItem
{
    const double ButtonSize = 11;
    static readonly Thickness ButtonPadding = new(5, 4);
    readonly INowPlayingService media;
    readonly INotchSettings settings;
    readonly MusicButtonPresses presses;
    readonly TimeProvider time;
    readonly MediaChipLocalized l;

    public MusicButtonsItem(INowPlayingService media, INotchSettings settings, MusicButtonPresses presses, TimeProvider time, MediaChipLocalized l)
    {
        this.media = media;
        this.settings = settings;
        this.presses = presses;
        this.time = time;
        this.l = l;
        media.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "MusicButtons";
    public override string Name => this.l.ItemMusic;
    public override string Symbol => "playpause.fill";
    public override Color Color => Ui.Red;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 20;

    IReadOnlyList<string> Buttons => this.settings.ClickToOpen ? this.settings.PeekMusicButtons : [];

    public override string Key => $"{String.Join(',', this.Buttons.Order())}|{this.media.Current?.IsPlaying}";

    public override PeekPart? Peek(PeekKit kit)
    {
        var buttons = this.Buttons;
        if (buttons.Count == 0 || this.media.Current is not { } track)
            return null;
        var row = new HorizontalStackLayout { VerticalOptions = LayoutOptions.Center };
        foreach (var id in new[] { "Previous", "PlayPause", "Next" }.Where(buttons.Contains))
            row.Add(this.Button(id, track.IsPlaying, kit));
        return new PeekPart(row, row.Count * (Ui.SymbolBox(ButtonSize) + ButtonPadding.HorizontalThickness));
    }

    /// <summary>One music button. Play/pause shows what a click would do; the peek is rebuilt when that changes.</summary>
    Border Button(string id, bool playing, PeekKit kit)
    {
        var (symbol, hint, act) = id switch
        {
            "Previous" => ("backward.fill", this.l.Previous, (Action)this.media.Previous),
            "Next" => ("forward.fill", this.l.Next, this.media.Next),
            _ => (playing ? "pause.fill" : "play.fill", this.l.PlayOrPause, this.media.PlayPause)
        };
        return Ui.SymbolButton(symbol, () =>
        {
            kit.Pressed();
            this.presses.At = this.time.GetUtcNow();
            act();
        }, ButtonSize, Ui.Text, hint, padding: ButtonPadding);
    }
}

/// <summary>The player's keys and dial. Ids are saved in deck layouts: never renamed.</summary>
sealed class MediaDeckActions : IDeckActionSource
{
    public int Order => 10;

    readonly INowPlayingService media;
    readonly MediaDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    readonly IReadOnlyList<DeckDialAction> dials;

    public MediaDeckActions(INowPlayingService media, MediaDeckActionsLocalized l)
    {
        this.media = media;
        this.l = l;
        this.actions = this.BuildActions().ToList();
        this.dials = this.BuildDials().ToList();
        media.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => this.dials;

    static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    IEnumerable<DeckAction> BuildActions()
    {
        yield return new DeckAction
        {
            Id = "media.playpause", Name = this.l.PlayPause, Group = this.l.GroupMedia,
            Look = Look("play", "pause", Green, stateful: true),
            Run = (_, _) => Done(() => this.media.PlayPause()),
            State = _ => new DeckActionState(this.media.Current?.IsPlaying == true),
            Describe = _ => this.l.Play
        };
        yield return new DeckAction
        {
            Id = "media.next", Name = this.l.NextTrack, Group = this.l.GroupMedia, Look = Look("skip-forward"),
            Run = (_, _) => Done(() => this.media.Next()), Describe = _ => this.l.Next
        };
        yield return new DeckAction
        {
            Id = "media.previous", Name = this.l.PreviousTrack, Group = this.l.GroupMedia, Look = Look("skip-back"),
            Run = (_, _) => Done(() => this.media.Previous()), Describe = _ => this.l.Previous
        };
    }

    IEnumerable<DeckDialAction> BuildDials()
    {
        var media = this.media;
        yield return new DeckDialAction
        {
            Id = "dial.seek", Name = this.l.TrackPosition, Look = Look("music", "music", Green, stateful: true),
            Available = () => media.Current is { Duration: > 0 },
            Minimum = () => 0, Maximum = () => Math.Max(1, media.Current?.Duration ?? 1), DefaultStep = 1,
            Value = () => media.Current is { Duration: > 0 } ? Math.Round(media.Position) : null,
            Format = v => media.Current is { Duration: > 0 } now ? $"{Clock(v)} / {Clock(now.Duration)}" : this.l.NothingPlaying,
            Set = v => Done(() => media.Seek(v)),
            IsActive = () => media.Current?.IsPlaying == true,
            DefaultPressActionId = "media.playpause"
        };
    }
}

/// <summary>The plate's strings for the player's buttons.</summary>
sealed class MediaPlate;
