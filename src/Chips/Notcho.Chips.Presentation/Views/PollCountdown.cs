using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The time left of the room's poll, ticking: there only while an open poll has a time limit, red for its last ten
/// seconds. It ticks itself while it's on screen, so the card or window it's on isn't built again every second, and stops
/// when it's taken off.
/// </summary>
sealed class PollCountdown : Label
{
    readonly AudienceRoom room;
    IDispatcherTimer? timer;

    public PollCountdown(AudienceRoom room, double size = 12)
    {
        this.room = room;
        this.FontSize = size;
        this.FontAttributes = FontAttributes.Bold;
        this.VerticalTextAlignment = TextAlignment.Center;
        this.Tick();
        this.Loaded += (_, _) =>
        {
            this.timer ??= this.Dispatcher.CreateTimer();
            this.timer.Interval = TimeSpan.FromMilliseconds(250);
            this.timer.Tick += this.OnTick;
            this.timer.Start();
        };
        this.Unloaded += (_, _) =>
        {
            if (this.timer == null)
                return;
            this.timer.Tick -= this.OnTick;
            this.timer.Stop();
            this.timer = null;
        };
    }

    void OnTick(object? sender, EventArgs e) => this.Tick();

    void Tick()
    {
        var left = this.room.Poll is { State: PollState.Open } poll ? poll.Left(this.room.Now) : null;
        this.IsVisible = left != null;
        if (left is not { } time)
            return;
        this.Text = PollClock.Format(time);
        this.TextColor = time.TotalSeconds <= 10 ? Ui.Red : Ui.Orange;
    }
}
