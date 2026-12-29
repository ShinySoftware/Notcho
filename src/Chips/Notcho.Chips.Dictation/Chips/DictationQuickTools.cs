using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Dictation's button for the bar under every tab and the closed notch: a button can't be held, so a press starts
/// hands-free listening (folding the panel away, so the words go to the app in front) and the next types what was said,
/// as the deck key does. Starting takes Dictation's turn at push to talk as its key would. Lit while it listens; only
/// where the head can dictate.
/// </summary>
sealed class DictationQuickTools : IQuickToolSource
{
    /// <summary>The button's id, saved in the person's settings, as its deck key's: never renamed.</summary>
    public const string ToolId = "dictation.toggle";

    readonly VoiceTypingService dictation;
    readonly DictationDeckActionsLocalized l;

    public DictationQuickTools(VoiceTypingService dictation, IDispatcher dispatcher, DictationDeckActionsLocalized l)
    {
        this.dictation = dictation;
        this.l = l;
        // Dictation's changes can come off the main thread; the bar and the notch are told on it.
        dictation.Changed += (_, _) => dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    public string Id => "dictation";

    public string Name => this.l.GroupDictation;

    public int Order => 60;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.dictation.IsSupported
        ? [new QuickTool(ToolId, this.l.DictationToggle, "mic.fill", Ui.Red, this.Press) { IsOn = this.dictation.State == VoiceTypingState.Listening }]
        : [];

    void Press(Action fold)
    {
        if (this.dictation.State != VoiceTypingState.Listening)
            fold();
        _ = this.dictation.ToggleHandsFreeAsync();
    }
}
