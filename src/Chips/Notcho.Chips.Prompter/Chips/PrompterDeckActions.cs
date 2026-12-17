using Notcho.Deck;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>The teleprompter's keys and dials. Ids are saved in deck layouts: never renamed.</summary>
sealed class PrompterDeckActions : IDeckActionSource
{
    public int Order => 40;

    readonly TeleprompterService prompter;
    readonly PrompterScreens screens;
    readonly PrompterSettings settings;
    readonly PrompterDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;
    readonly IReadOnlyList<DeckDialAction> dials;

    public PrompterDeckActions(TeleprompterService prompter, PrompterScreens screens, PrompterSettings settings, PrompterDeckActionsLocalized l)
    {
        this.prompter = prompter;
        this.screens = screens;
        this.settings = settings;
        this.l = l;
        this.actions = this.BuildActions().ToList();
        this.dials = this.BuildDials().ToList();
        prompter.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        screens.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        settings.Changed += (_, key) =>
        {
            if (key is nameof(PrompterSettings.TeleprompterSpeed) or nameof(PrompterSettings.TeleprompterFontSize))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => this.dials;

    IEnumerable<DeckAction> BuildActions()
    {
        yield return new DeckAction
        {
            Id = "prompter.toggle", Name = this.l.PrompterToggle, Group = this.l.GroupPrompter, Look = Look("file-text", "pause", Orange, stateful: true),
            Run = (_, _) => Done(this.prompter.Toggle), State = _ => new DeckActionState(this.prompter.IsRunning), Describe = _ => this.l.Prompter
        };
        yield return new DeckAction
        {
            Id = "prompter.restart", Name = this.l.PrompterRestart, Group = this.l.GroupPrompter, Look = Look("refresh"),
            Run = (_, _) => Done(this.prompter.Restart), Describe = _ => this.l.FromTop
        };
        yield return new DeckAction
        {
            Id = "prompter.faster", Name = this.l.PrompterFaster, Group = this.l.GroupPrompter, Look = Look("chevron-up"),
            Run = (_, _) => Done(() => this.prompter.ChangeSpeed(5)), Describe = _ => this.l.Faster
        };
        yield return new DeckAction
        {
            Id = "prompter.slower", Name = this.l.PrompterSlower, Group = this.l.GroupPrompter, Look = Look("chevron-down"),
            Run = (_, _) => Done(() => this.prompter.ChangeSpeed(-5)), Describe = _ => this.l.Slower
        };
        yield return new DeckAction
        {
            Id = "prompter.listen", Name = this.l.PrompterListen, Group = this.l.GroupPrompter, Look = Look("microphone", "microphone", Green, stateful: true),
            Available = () => this.prompter.CanFollowVoice,
            Run = (_, _) => this.prompter.ToggleListening(), State = _ => new DeckActionState(this.prompter.IsListening), Describe = _ => this.l.FollowMe
        };
        yield return new DeckAction
        {
            Id = "prompter.screen", Name = this.l.PrompterScreen, Group = this.l.GroupPrompter, Look = Look("expand", "collapse", Orange, stateful: true),
            Available = () => this.screens.IsAvailable,
            Run = (_, _) => Done(this.screens.Toggle), State = _ => new DeckActionState(this.screens.IsOn), Describe = _ => this.l.Screen
        };
    }

    IEnumerable<DeckDialAction> BuildDials()
    {
        yield return new DeckDialAction
        {
            Id = "dial.prompterspeed", Name = this.l.PrompterSpeed, Look = Look("file-text", "pause", Orange, stateful: true),
            Minimum = () => 5, Maximum = () => 200, DefaultStep = 5,
            Value = () => this.prompter.Speed,
            Format = v => $"{v:0} pt/s",
            Set = v => Done(() => this.settings.TeleprompterSpeed = v),
            IsActive = () => this.prompter.IsRunning,
            DefaultPressActionId = "prompter.toggle"
        };
        yield return new DeckDialAction
        {
            Id = "dial.prompterfont", Name = this.l.PrompterTextSize, Look = Look("file-text"),
            Minimum = () => 12, Maximum = () => 48, DefaultStep = 2,
            Value = () => this.prompter.FontSize,
            Format = v => $"{v:0} pt",
            Set = v => Done(() => this.settings.TeleprompterFontSize = v),
            DefaultPressActionId = DeckActionIds.None
        };
    }
}
