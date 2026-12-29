using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The timer's button for the bar under every tab and the closed notch: a press starts a countdown as long as the last
/// one (five minutes before there's been one), pauses the one running, or resumes the one paused. It's lit while it runs.
/// </summary>
sealed class TimerQuickTools : IQuickToolSource
{
    /// <summary>The countdown's id, saved in the person's settings: never renamed.</summary>
    public const string ToolId = "timer.toggle";

    /// <summary>How long a countdown started from the button runs when none has been started since launch, as the deck key's.</summary>
    public static readonly TimeSpan FirstLength = TimeSpan.FromMinutes(5);

    readonly CountdownService countdown;
    readonly TimerDeckActionsLocalized l;

    public TimerQuickTools(CountdownService countdown, TimerDeckActionsLocalized l)
    {
        this.countdown = countdown;
        this.l = l;
        countdown.StateChanged += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "timer";

    public string Name => this.l.GroupTimer;

    public int Order => 50;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => [new QuickTool(ToolId, this.l.StartOrPauseTimer, "timer", Ui.Orange, _ => this.Press()) { IsOn = this.countdown.IsRunning }];

    /// <summary>What a press does, as the timer is now: pause or resume one under way, else start one as long as the last.</summary>
    void Press()
    {
        if (this.countdown.IsActive)
            this.countdown.TogglePause();
        else
            this.countdown.Start(this.countdown.Duration > TimeSpan.Zero ? this.countdown.Duration : FirstLength);
    }
}
