namespace Notcho.Services;

/// <summary>The meeting controls' settings: the key that mutes the microphone, and whether a sound says so.</summary>
public sealed class MeetingSettings : ChipSettings
{
    /// <summary>The key tapped in any app to mute or unmute the microphone, by <c>KeyBinding</c> name; empty for none (the default).</summary>
    public string MeetingMuteKey
    {
        get => this.Text(nameof(this.MeetingMuteKey)) ?? "";
        set => this.Set(nameof(this.MeetingMuteKey), value);
    }

    /// <summary>A short sound when the microphone is muted or unmuted from Notcho, so it's heard without looking. On unless turned off.</summary>
    public bool MeetingMuteSound
    {
        get => this.Bool(nameof(this.MeetingMuteSound), true);
        set => this.Set(nameof(this.MeetingMuteSound), value);
    }
}
