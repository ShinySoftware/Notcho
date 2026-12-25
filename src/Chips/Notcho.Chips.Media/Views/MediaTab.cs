using Notcho.Platform;
using Notcho.Services;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Views;

/// <summary>
/// Now Playing: the artwork, the track and a scrubber on a card washed in the artwork's colour, the
/// transport under it, and the music drawn as it plays across the bottom (<see cref="SoundView"/>, unless it's turned
/// off; in the panel only). Volume and brightness are in the <see cref="ControlsBar"/> under every tab.
/// </summary>
sealed class MediaTab : VerticalStackLayout, ILiveView
{
    const double ArtSize = 96;
    const double PlaySize = 22;

    readonly INowPlayingService media;
    readonly MediaTabLocalized l;
    readonly Label? elapsed;
    readonly Label? remaining;
    readonly Slider? progress;
    readonly Border? play;
    bool syncing;
    /// <summary>A drag is under way: the clock leaves the thumb alone and the labels follow the finger.</summary>
    bool scrubbing;
    /// <summary>When the thumb last moved by hand (Environment.TickCount64).</summary>
    long scrubbedAt;
    /// <summary>
    /// A drag let go where it started raises no DragCompleted (a click on the track does, as soon as it moves the
    /// thumb), which left the scrubber frozen: so a scrub the thumb hasn't moved in for this long is over.
    /// </summary>
    const long ScrubLetGoMs = 4000;

    public MediaTab(INowPlayingService media, ComputerSound sound, MediaSettings settings, ChipTabHost host, MediaTabLocalized l)
    {
        this.media = media;
        this.l = l;
        this.Spacing = 10;

        if (media.Current is { } now)
        {
            var tint = media.ArtworkColor ?? Ui.Text;

            this.elapsed = Ui.Label("", 10, bold: true, color: Ui.Tertiary, width: 34);
            this.remaining = Ui.Label("", 10, bold: true, color: Ui.Tertiary, width: 40);
            this.remaining.HorizontalTextAlignment = TextAlignment.End;
            // A fraction of the track, so the range needn't follow the duration.
            this.progress = Ui.Slider(0, 1, 0, 0.001, tint, tint);
            this.progress.TrackHeight = 4;
            this.progress.ThumbSize = 10;
            this.progress.HorizontalOptions = LayoutOptions.Fill;
            this.progress.IsEnabled = now.Duration > 0;
            this.progress.ValueChangedEvent += (_, _) =>
            {
                if (this.syncing)
                    return;
                this.scrubbing = true;
                this.scrubbedAt = Environment.TickCount64;
                this.Tick();
            };
            this.progress.DragCompleted += (_, _) =>
            {
                this.scrubbing = false;
                if (this.media.Current is { Duration: > 0 } playing)
                    this.media.Seek(this.progress.Value * playing.Duration);
            };

            var scrubber = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { this.elapsed.At(column: 0), this.progress.At(column: 1), this.remaining.At(column: 2) }
            };

            this.play = Ui.SymbolButton(now.IsPlaying ? "pause.fill" : "play.fill", media.PlayPause, PlaySize, hint: l.PlayOrPause, padding: new Thickness(10, 2));
            var transport = new HorizontalStackLayout
            {
                Spacing = 14,
                HorizontalOptions = LayoutOptions.Center,
                Children =
                {
                    Ui.SymbolButton("backward.fill", media.Previous, 16, Ui.Secondary, l.Previous),
                    this.play,
                    Ui.SymbolButton("forward.fill", media.Next, 16, Ui.Secondary, l.Next)
                }
            };

            var title = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children =
                {
                    Ui.Label(now.Title, 15, bold: true).At(column: 0),
                    MusicBars.Create(now.TrackKey, now.IsPlaying, tint).At(column: 1)
                }
            };

            var info = new VerticalStackLayout
            {
                Spacing = 3,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    title,
                    Ui.Label(String.IsNullOrWhiteSpace(now.Album) ? now.Artist : $"{now.Artist} — {now.Album}", 12, color: Ui.Secondary),
                    new BoxView { HeightRequest = 4, Color = Colors.Transparent },
                    scrubber,
                    transport
                }
            };

            var body = new Grid
            {
                ColumnSpacing = 16,
                ColumnDefinitions = [new ColumnDefinition(ArtSize), new ColumnDefinition(GridLength.Star)],
                Children = { Ui.Artwork(media.Artwork, ArtSize, 12).At(column: 0), info.At(column: 1) }
            };

            var content = new VerticalStackLayout { Spacing = 10, Children = { body } };
            // Only in the panel: a widget on the desktop would keep the computer heard all the while music plays.
            if (host.InPanel && Visualizer(sound, settings, l, now, tint) is { } visualizer)
                content.Children.Add(visualizer);

            // The artwork's colour bleeds into the card from the corner, as in the Music app's player.
            this.Children.Add(Ui.Card(content, new Thickness(12), wash: tint.WithAlpha(0.3f)));
        }
        else
        {
            this.Children.Add(Ui.Card(new HorizontalStackLayout
            {
                Spacing = 14,
                Children =
                {
                    Ui.Artwork(null, 56, 10),
                    new VerticalStackLayout
                    {
                        Spacing = 2,
                        VerticalOptions = LayoutOptions.Center,
                        Children =
                        {
                            Ui.Label(l.NothingPlaying, 15, bold: true),
                            Ui.Label(l.PlaySomething, 12, color: Ui.Secondary)
                        }
                    }
                }
            }, new Thickness(12)));
        }

        this.Tick();
    }

    /// <summary>
    /// The music drawn as it plays, when it's on and this computer can hear what it plays; where hearing it isn't allowed
    /// yet, a quiet link that asks. Nothing at all where the computer can't hear itself, or with it turned off.
    /// </summary>
    static View? Visualizer(ComputerSound sound, MediaSettings settings, MediaTabLocalized l, NowPlaying now, Color tint)
    {
        if (!settings.MediaVisualizer || !sound.IsSupported)
            return null;
        if (sound.CanHear)
            return new SoundView(sound, now.IsPlaying, settings.MediaVisualizerStyle, tint);
        var ask = Ui.Label(sound.Denied ? l.AllowSoundInSettings : l.AllowSound, 11, color: Ui.Secondary);
        ask.HorizontalTextAlignment = TextAlignment.Center;
        ask.HorizontalOptions = LayoutOptions.Center;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            Breadcrumbs.Tapped("media.allow-sound");
            _ = sound.RequestAsync();
        };
        ask.GestureRecognizers.Add(tap);
        return ask;
    }

    public void Tick()
    {
        if (this.media.Current is not { } now)
            return;

        if (this.scrubbing && Environment.TickCount64 - this.scrubbedAt > ScrubLetGoMs)
            this.scrubbing = false;
        var position = this.scrubbing && this.progress != null ? this.progress.Value * now.Duration : this.media.Position;
        if (this.elapsed != null)
            this.elapsed.Text = Time(position);
        if (this.remaining != null)
            this.remaining.Text = now.Duration > 0 ? $"-{Time(now.Duration - position)}" : this.l.Live;
        if (this.progress != null && !this.scrubbing)
        {
            this.syncing = true;
            this.progress.Value = now.Duration > 0 ? Math.Clamp(position / now.Duration, 0, 1) : 0;
            this.syncing = false;
        }
        this.play?.SetSymbol(now.IsPlaying ? "pause.fill" : "play.fill", PlaySize);
    }

    static string Time(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}
