using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Dictation's settings, under the names they always had.</summary>
public sealed class DictationSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(VoiceTypingRecent)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    // ---------------------------------------------------------------------------------------------
    // Dictation
    // ---------------------------------------------------------------------------------------------

    /// <summary>Dictation: hold a key in any app, speak, let go, and the words are typed there. Off unless turned on.</summary>
    public bool VoiceTypingOn
    {
        get => this.Bool(nameof(this.VoiceTypingOn), false);
        set => this.Set(nameof(this.VoiceTypingOn), value);
    }

    /// <summary>The key Dictation is held on, by <c>KeyBinding</c> name; empty for the platform's default.</summary>
    public string VoiceTypingKey
    {
        get => this.Text(nameof(this.VoiceTypingKey)) ?? "";
        set => this.Set(nameof(this.VoiceTypingKey), value);
    }

    /// <summary>A double tap of the key starts hands-free listening, until the key is pressed again. On unless turned off.</summary>
    public bool VoiceTypingDoubleTap
    {
        get => this.Bool(nameof(this.VoiceTypingDoubleTap), true);
        set => this.Set(nameof(this.VoiceTypingDoubleTap), value);
    }

    /// <summary>How the text goes in: an <c>InsertMethod</c> name. Pasted unless changed.</summary>
    public string VoiceTypingInsert
    {
        get => this.Text(nameof(this.VoiceTypingInsert)) ?? "Paste";
        set => this.Set(nameof(this.VoiceTypingInsert), value);
    }

    /// <summary>After pasting, what was on the clipboard is put back. On unless turned off.</summary>
    public bool VoiceTypingRestoreClipboard
    {
        get => this.Bool(nameof(this.VoiceTypingRestoreClipboard), true);
        set => this.Set(nameof(this.VoiceTypingRestoreClipboard), value);
    }

    /// <summary>"Um", "uh" and the like are taken out. On unless turned off.</summary>
    public bool VoiceTypingFillers
    {
        get => this.Bool(nameof(this.VoiceTypingFillers), true);
        set => this.Set(nameof(this.VoiceTypingFillers), value);
    }

    /// <summary>A space goes after the text, so the next dictation doesn't run on. On unless turned off.</summary>
    public bool VoiceTypingSpaceAfter
    {
        get => this.Bool(nameof(this.VoiceTypingSpaceAfter), true);
        set => this.Set(nameof(this.VoiceTypingSpaceAfter), value);
    }

    /// <summary>A soft sound when listening starts and when the text has gone in. On unless turned off.</summary>
    public bool VoiceTypingSounds
    {
        get => this.Bool(nameof(this.VoiceTypingSounds), true);
        set => this.Set(nameof(this.VoiceTypingSounds), value);
    }

    /// <summary>A pill over everything while dictating, with the words written out as you say them. On unless turned off.</summary>
    public bool VoiceTypingOverlay
    {
        get => this.Bool(nameof(this.VoiceTypingOverlay), true);
        set => this.Set(nameof(this.VoiceTypingOverlay), value);
    }

    /// <summary>Words and phrases replaced in dictated text, "from|to" each (see <c>VoiceTypingText</c>).</summary>
    public IReadOnlyList<string> VoiceTypingReplacements
    {
        get => this.List(nameof(this.VoiceTypingReplacements)) ?? [];
        set => this.Set(nameof(this.VoiceTypingReplacements), value.ToArray());
    }

    /// <summary>The last dictations, newest first: kept on this computer only, and never backed up.</summary>
    public IReadOnlyList<string> VoiceTypingRecent
    {
        get => this.List(nameof(this.VoiceTypingRecent)) ?? [];
        set => this.Set(nameof(this.VoiceTypingRecent), value.ToArray(), notify: false);
    }
}
