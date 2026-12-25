using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The lights' button for the bar under every tab and the closed notch: the lights following the music, on Settings'
/// lights, lit while they are; a press then stops it and puts them back. Only once there are lights and the computer can
/// hear what it plays.
/// </summary>
sealed class LightsQuickTools : IQuickToolSource
{
    readonly LightsMusicSync music;
    readonly LightsDeckActionsLocalized l;

    public LightsQuickTools(LightsMusicSync music, LightsService lights, LightsDeckActionsLocalized l)
    {
        this.music = music;
        this.l = l;
        music.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        lights.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "lights";

    public string Name => this.l.GroupLights;

    public int Order => 40;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.music.CanSync
        ? [new QuickTool("lights.music", this.l.LightsMusic, "music.note", Ui.Pink, fold => { _ = this.music.ToggleAsync(); }) { IsOn = this.music.IsOn }]
        : [];
}
