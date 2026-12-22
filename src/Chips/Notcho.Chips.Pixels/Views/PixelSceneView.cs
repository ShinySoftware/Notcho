using Notcho.Pixels;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A scene on screen: drawn ten times a second, each of its pixels a square of <see cref="PixelScale"/> points, with a
/// click on a character making it hop. It runs only while it's shown: its timer stops once its view is taken off
/// screen (the notch folded, a widget closed) or it's disposed.
/// </summary>
sealed class PixelSceneView : GraphicsView, IDisposable
{
    static readonly TimeSpan FrameEvery = TimeSpan.FromMilliseconds(100);

    readonly PixelScene scene;
    readonly PixelDrawable drawable;
    readonly IDispatcherTimer? timer;
    DateTime last = DateTime.Now;
    bool hadHandler;

    public PixelSceneView(PixelScene scene, int scale, int widthPoints)
    {
        this.scene = scene;
        this.PixelScale = scale;
        scene.Resize(widthPoints / scale);
        this.drawable = new PixelDrawable(scene, scale);
        this.Drawable = this.drawable;
        this.BackgroundColor = Colors.Transparent;
        this.WidthRequest = scene.Width * scale;
        this.HeightRequest = PixelScene.Height * scale;
        this.HorizontalOptions = LayoutOptions.Start;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, e) =>
        {
            Breadcrumbs.Tapped("pixels.poke");
            if (e.GetPosition(this) is { } at)
                this.Poke(at);
        };
        this.GestureRecognizers.Add(tap);

        this.HandlerChanged += (_, _) => this.hadHandler |= this.Handler != null;
        this.timer = Application.Current?.Dispatcher.CreateTimer();
        if (this.timer != null)
        {
            this.timer.Interval = FrameEvery;
            this.timer.Tick += (_, _) => this.NextFrame();
            this.timer.Start();
        }
        this.scene.Update(0, DateTime.Now);
    }

    /// <summary>Points to one of the scene's pixels.</summary>
    public int PixelScale { get; }

    void Poke(Point at)
    {
        this.scene.Poke(at.X / this.PixelScale, at.Y / this.PixelScale);
        this.Invalidate();
    }

    void NextFrame()
    {
        // Taken off screen: nothing more to draw, ever, for this view.
        if (this.hadHandler && this.Handler == null)
        {
            this.Dispose();
            return;
        }
        var now = DateTime.Now;
        // A long gap (the computer asleep) isn't played out: the scene just carries on from where it was.
        var seconds = Math.Clamp((now - this.last).TotalSeconds, 0, 0.5);
        this.last = now;
        this.scene.Update(seconds, now);
        this.Invalidate();
    }

    public void Dispose() => this.timer?.Stop();
}

/// <summary>
/// Draws a scene's frame square by square: each row in runs of one colour, so a wall or the sky is a few rectangles
/// rather than a hundred, and never smoothed, so the pixels stay sharp.
/// </summary>
sealed class PixelDrawable(PixelScene scene, int scale) : IDrawable
{
    readonly PixelCanvas canvas = new();
    readonly Dictionary<uint, Color> colours = new();

    public void Draw(ICanvas target, RectF rect)
    {
        scene.Render(this.canvas);
        target.Antialias = false;
        var width = this.canvas.Width;
        var pixels = this.canvas.Pixels;
        for (var y = 0; y < this.canvas.Height; y++)
        {
            var x = 0;
            while (x < width)
            {
                var colour = pixels[y * width + x];
                var run = 1;
                while (x + run < width && pixels[y * width + x + run] == colour)
                    run++;
                if (colour != Ink.Clear)
                {
                    target.FillColor = this.ColourOf(colour);
                    target.FillRectangle(x * scale, y * scale, run * scale, scale);
                }
                x += run;
            }
        }
    }

    Color ColourOf(uint argb)
    {
        if (!this.colours.TryGetValue(argb, out var colour))
        {
            // The night's shade changes with the minute, and every colour with it: the old ones aren't drawn again.
            if (this.colours.Count > 4096)
                this.colours.Clear();
            colour = Color.FromUint(argb);
            this.colours[argb] = colour;
        }
        return colour;
    }
}
