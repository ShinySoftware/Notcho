using Shiny.Controls.Office.Presentation;
using Shiny.Controls.Office.Skia;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A live slide show, drawn from the one <see cref="SlideShowController"/> by Shiny's public painter in an
/// <see cref="SKCanvasView"/>: what Shiny's own show page does, without its modal sheet (on the AppKit head a sheet on
/// the owner window, which can't go on another display and has no keys). The audience window and the presenter window
/// each have one over the same controller, so transitions, clicks and black screens stay in step.
/// </summary>
sealed class ShowSurface : ContentView
{
    /// <summary>One frame a display refresh, while something moves.</summary>
    static readonly TimeSpan FrameEvery = TimeSpan.FromMilliseconds(16);

    readonly SlideShowController show;
    readonly SKCanvasView canvas = new() { IgnorePixelScaling = false };
    readonly SlideShowPainter painter = new(new SlidePainter(new SkiaTextMeasurer()));
    IDispatcherTimer? timer;

    /// <param name="onClick">A click on the slide (the audience's next click), or null where clicks do nothing.</param>
    public ShowSurface(SlideShowController show, Action? onClick = null)
    {
        this.show = show;
        this.BackgroundColor = Colors.Black;
        this.Content = this.canvas;
        this.canvas.PaintSurface += this.OnPaint;
        if (onClick != null)
            this.canvas.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
            {
                Breadcrumbs.Tapped("presentation.show");
                onClick();
            }) });
        this.show.Changed += this.OnChanged;
        this.Loaded += (_, _) => this.Kick();
        this.Unloaded += (_, _) =>
        {
            this.show.Changed -= this.OnChanged;
            this.timer?.Stop();
            this.timer = null;
        };
    }

    void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Black);
        var width = this.canvas.Width;
        var height = this.canvas.Height;
        if (width <= 0 || height <= 0)
            return;
        // The painter works in points and scales to the surface's pixels (two a point on a Retina display).
        var scale = (float)(e.Info.Width / width);
        this.painter.Paint(canvas, this.show.Frame(), this.show.Deck, width, height, scale);
    }

    void OnChanged(object? sender, EventArgs e) => this.Kick();

    /// <summary>Draws now, and keeps drawing (and ticking timed advances) while the show says something moves.</summary>
    void Kick()
    {
        this.canvas.InvalidateSurface();
        if (this.timer != null || this.Dispatcher == null)
            return;
        var timer = this.Dispatcher.CreateTimer();
        timer.Interval = FrameEvery;
        timer.Tick += (_, _) =>
        {
            this.show.Tick();
            this.canvas.InvalidateSurface();
            if (this.show.IsAnimating)
                return;
            timer.Stop();
            this.timer = null;
        };
        this.timer = timer;
        timer.Start();
    }
}
