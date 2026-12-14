using Notcho.Deck;

namespace Notcho.Views;

/// <summary>
/// Notches from a movement that comes in pieces (a drag, a trackpad's scroll): what's left over between notches is kept,
/// so a slow drag still turns, and each notch is counted once whichever way it went.
/// </summary>
public sealed class NotchCounter(double notchSize)
{
    double carried;

    /// <summary>How far one notch is, in whatever the movement is measured in.</summary>
    public double NotchSize { get; } = notchSize > 0 ? notchSize : 1;

    /// <summary>Adds a movement, and says how many whole notches it completed, positive forward.</summary>
    public int Add(double movement)
    {
        if (!Double.IsFinite(movement))
            return 0;
        this.carried += movement;
        var notches = (int)Math.Truncate(this.carried / this.NotchSize);
        this.carried -= notches * this.NotchSize;
        return notches;
    }

    /// <summary>Forgets what's left over: a new drag starts from a notch.</summary>
    public void Reset() => this.carried = 0;
}

/// <summary>
/// A relative dial's wheel in the notch: a ribbed thumb wheel seen from its edge, the ribs bunching towards the ends as a
/// cylinder's do and brightest in the middle, turning with <see cref="Angle"/>, and a mark in the dial's colour at the
/// top where a notch lines up.
/// </summary>
sealed class DeckWheelDrawable : IDrawable
{
    /// <summary>A rib every this many radians: 36 to a turn, a notch at each.</summary>
    public const double RibAngle = Math.PI / 18;

    /// <summary>How far the wheel has turned, in radians, forward positive.</summary>
    public double Angle { get; set; }

    public Color Mark { get; set; } = Color.FromArgb(DeckStyle.DefaultTrackColor);

    public bool Enabled { get; set; } = true;

    public void Draw(ICanvas canvas, RectF rect)
    {
        var body = new RectF(rect.X + 1, rect.Y + 2, rect.Width - 2, rect.Height - 4);
        var radius = body.Width / 2;
        var centre = body.Center.X;

        // The cylinder: dark at the ends, lighter across the middle.
        canvas.SaveState();
        var shade = new LinearGradientPaint
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            [
                new PaintGradientStop(0, Color.FromArgb("#0A0705")),
                new PaintGradientStop(0.5f, Color.FromArgb("#3A2C22")),
                new PaintGradientStop(1, Color.FromArgb("#0A0705"))
            ]
        };
        canvas.SetFillPaint(shade, body);
        canvas.FillRoundedRectangle(body, body.Height / 2.6);

        // The ribs facing us, each where its angle puts it across the cylinder.
        var start = this.Angle % RibAngle;
        for (var a = start - Math.PI / 2; a <= Math.PI / 2; a += RibAngle)
        {
            var facing = Math.Cos(a);
            if (facing > 0.08)
            {
                var x = (float)(centre + radius * 0.94 * Math.Sin(a));
                canvas.StrokeColor = Color.FromRgba(1, 0.96, 0.88, 0.10 + 0.55 * facing);
                canvas.StrokeSize = (float)(1 + 1.6 * facing);
                canvas.DrawLine(x, body.Top + 4, x, body.Bottom - 4);
            }
        }

        // The mark where a notch lines up, and a gloss along the top.
        canvas.FillColor = this.Enabled ? this.Mark : this.Mark.WithAlpha(0.4f);
        canvas.FillRoundedRectangle(centre - 2, body.Top - 2, 4, 7, 2);
        canvas.FillRoundedRectangle(centre - 2, body.Bottom - 5, 4, 7, 2);
        canvas.StrokeColor = Color.FromRgba(1, 1, 1, 0.10);
        canvas.StrokeSize = 1;
        canvas.DrawRoundedRectangle(body, body.Height / 2.6);
        canvas.RestoreState();
    }
}
