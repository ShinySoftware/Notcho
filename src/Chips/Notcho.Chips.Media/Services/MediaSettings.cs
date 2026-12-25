namespace Notcho.Services;

/// <summary>How the Now Playing tab draws the music as it plays (see <see cref="MediaSettings.MediaVisualizerStyle"/>).</summary>
public enum SoundLook
{
    /// <summary>Bars from the bass to the treble.</summary>
    Bars,
    /// <summary>The sound itself, as a moving line.</summary>
    Wave
}

/// <summary>Now Playing's settings: whether its tab draws the music as it plays, and how.</summary>
public sealed class MediaSettings : ChipSettings
{
    public MediaSettings() => this.Changed += (_, key) =>
    {
        if (key.StartsWith("MediaVisualizer", StringComparison.Ordinal))
            this.VisualizerChanged?.Invoke(this, EventArgs.Empty);
    };

    /// <summary>The visualizer was turned on or off, or its look changed: the tab is built again.</summary>
    public event EventHandler? VisualizerChanged;

    /// <summary>
    /// The tab draws what the computer is playing as it plays, under the track. On to start with; it listens only while the
    /// tab shows and something plays, and only once hearing the computer is allowed.
    /// </summary>
    public bool MediaVisualizer
    {
        get => this.Bool(nameof(this.MediaVisualizer), true);
        set => this.Set(nameof(this.MediaVisualizer), value);
    }

    /// <summary>Bars or a wave, stored by name.</summary>
    public SoundLook MediaVisualizerStyle
    {
        get => Enum.TryParse<SoundLook>(this.Text(nameof(this.MediaVisualizerStyle)), out var look) && Enum.IsDefined(look) ? look : SoundLook.Bars;
        set => this.Set(nameof(this.MediaVisualizerStyle), value.ToString());
    }
}
