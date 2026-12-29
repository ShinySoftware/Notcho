using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Keep Awake's button for the bar under every tab and the closed notch: on until it's stopped, or off, as the deck key
/// does; lit while the computer is kept awake (by a presentation too, which a press then lets go of).
/// </summary>
sealed class AwakeQuickTools : IQuickToolSource
{
    /// <summary>The switch's id, saved in the person's settings, as its deck key's: never renamed.</summary>
    public const string ToolId = "awake.toggle";

    readonly KeepAwakeService awake;
    readonly AwakeChipLocalized l;

    public AwakeQuickTools(KeepAwakeService awake, AwakeChipLocalized l)
    {
        this.awake = awake;
        this.l = l;
        awake.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "awake";

    public string Name => this.l.Awake;

    public int Order => 55;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => [new QuickTool(ToolId, this.l.AwakeToggle, "cup.and.saucer.fill", Ui.Yellow, _ => this.awake.Toggle()) { IsOn = this.awake.IsActive }];
}
