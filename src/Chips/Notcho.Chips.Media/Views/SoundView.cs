using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The music drawn as it plays, under the track on the Now Playing tab: bars from the bass to the treble, or the sound
/// itself as a line, in the artwork's colour. It joins <see cref="ComputerSound"/> once it's on screen and something is
/// playing, draws 30 times a second while it is, and leaves as it's taken off screen (the panel folded, the tab built
/// again for a new song, which the capture's linger rides over).
/// </summary>
sealed class SoundView : GraphicsView
{
    public const double StripHeight = 30;
    static readonly TimeSpan FrameEvery = TimeSpan.FromMilliseconds(33);

    readonly ComputerSound sound;
    readonly SoundDrawable drawable;
    readonly bool playing;
    IDispatcherTimer? timer;
    IAsyncDisposable? listening;
    bool shown;
    long drawn = -1;

    public SoundView(ComputerSound sound, bool playing, SoundLook look, Color tint)
    {
        this.sound = sound;
        this.playing = playing;
        this.drawable = new SoundDrawable(look, tint);
        this.Drawable = this.drawable;
        this.BackgroundColor = Colors.Transparent;
        this.HeightRequest = StripHeight;
        this.HorizontalOptions = LayoutOptions.Fill;
        this.InputTransparent = true;
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (this.Handler != null && !this.shown)
        {
            this.shown = true;
            if (!this.playing)
                return;
            _ = this.JoinAsync();
            this.timer = this.Dispatcher.CreateTimer();
            this.timer.Interval = FrameEvery;
            this.timer.Tick += (_, _) => this.NextFrame();
            this.timer.Start();
        }
        else if (this.Handler == null && this.shown)
        {
            this.timer?.Stop();
            this.timer = null;
            _ = this.LeaveAsync();
        }
    }

    async Task JoinAsync()
    {
        try
        {
            var joined = await this.sound.ListenAsync();
            // Taken off screen while it was starting: leave at once.
            if (this.timer == null)
                await joined.DisposeAsync();
            else
                this.listening = joined;
        }
        catch (Exception)
        {
            // Can't hear (refused, the device went): the line stays flat, and the capture's problem is logged.
        }
    }

    async Task LeaveAsync()
    {
        var leaving = this.listening;
        this.listening = null;
        if (leaving != null)
            await leaving.DisposeAsync();
    }

    void NextFrame()
    {
        var frame = this.sound.Latest;
        // Nothing new (a frame comes about every 21 ms): no redraw.
        if (frame.Number == this.drawn && frame.Number != 0)
            return;
        this.drawn = frame.Number;
        this.drawable.Frame = frame;
        this.Invalidate();
    }
}

/// <summary>Draws one <see cref="SoundFrame"/>: bars or a line, flat dots while it's quiet.</summary>
sealed class SoundDrawable(SoundLook look, Color tint) : IDrawable
{
    const float BarGap = 2f;
    const float MinimumBar = 2f;

    public SoundFrame Frame { get; set; } = SoundFrame.Silence;

    public void Draw(ICanvas canvas, RectF rect)
    {
        canvas.Antialias = true;
        if (look == SoundLook.Wave)
            this.DrawWave(canvas, rect);
        else
            this.DrawBars(canvas, rect);
    }

    void DrawBars(ICanvas canvas, RectF rect)
    {
        var bands = this.Frame.Bands;
        var count = bands.Length > 0 ? bands.Length : 24;
        var width = (rect.Width - BarGap * (count - 1)) / count;
        if (width <= 0)
            return;
        for (var i = 0; i < count; i++)
        {
            var value = i < bands.Length ? bands[i] : 0;
            var height = Math.Max(MinimumBar, value * rect.Height);
            var x = rect.X + i * (width + BarGap);
            // Grown from the middle, so the row reads as one shape rather than a chart on a floor.
            var y = rect.Center.Y - height / 2;
            canvas.FillColor = tint.WithAlpha(0.35f + 0.65f * value);
            canvas.FillRoundedRectangle(x, y, width, height, Math.Min(width, height) / 2);
        }
    }

    void DrawWave(ICanvas canvas, RectF rect)
    {
        var wave = this.Frame.Wave;
        canvas.StrokeColor = tint;
        canvas.StrokeSize = 1.5f;
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeLineJoin = LineJoin.Round;
        if (wave.Length < 2)
        {
            canvas.StrokeColor = tint.WithAlpha(0.35f);
            canvas.DrawLine(rect.Left, rect.Center.Y, rect.Right, rect.Center.Y);
            return;
        }
        var path = new PathF();
        var half = rect.Height / 2 - 1;
        for (var i = 0; i < wave.Length; i++)
        {
            var x = rect.X + rect.Width * i / (wave.Length - 1);
            // Its ends taper to the middle, so a window's edges don't jump as it moves on.
            var taper = (float)Math.Sin(Math.PI * i / (wave.Length - 1));
            var y = rect.Center.Y - wave[i] * half * taper;
            if (i == 0)
                path.MoveTo(x, y);
            else
                path.LineTo(x, y);
        }
        canvas.DrawPath(path);
    }
}
