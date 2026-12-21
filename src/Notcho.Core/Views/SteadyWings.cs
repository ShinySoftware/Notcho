namespace Notcho.Views;

/// <summary>
/// Keeps the closed notch one width as what it shows comes and goes (a reminder's bell, a countdown, a meeting): a wing
/// that has to widen does so by a whole step, with room for the next small thing, and stays that wide. It narrows only once
/// the width hasn't been needed for <see cref="LetGoAfter"/>, so a long name shown once doesn't cover menus all day.
/// </summary>
sealed class SteadyWings
{
    public const double Step = 40;
    public static readonly TimeSpan LetGoAfter = TimeSpan.FromMinutes(10);

    Held left;
    Held right;

    /// <summary>A wing's width, and when something last needed it.</summary>
    readonly record struct Held(double Width, DateTimeOffset NeededAt)
    {
        public Held With(double needs, DateTimeOffset now)
        {
            var width = Math.Ceiling(needs / Step) * Step;
            return width >= this.Width || now - this.NeededAt >= LetGoAfter ? new Held(width, now) : this;
        }
    }

    public double Left => this.left.Width;

    public double Right => this.right.Width;

    /// <summary>The widths for wings whose parts need this much now.</summary>
    public (double Left, double Right) Hold(double leftNeeds, double rightNeeds, DateTimeOffset now)
    {
        this.left = this.left.With(leftNeeds, now);
        this.right = this.right.With(rightNeeds, now);
        return (this.Left, this.Right);
    }

    /// <summary>What it shows was changed in Settings: it fits that at once.</summary>
    public void Reset()
    {
        this.left = default;
        this.right = default;
    }
}
