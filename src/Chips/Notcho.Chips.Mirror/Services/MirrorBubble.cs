using Microsoft.Maui.Controls.Shapes;
using Shiny.Controls.Analysis;
using Shiny.Controls.Camera;
using Shiny.Maui.Controls.Camera;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The camera in a round bubble floating over every app (a desktop widget window, floated), for a recording, a demo or
/// a stream: shown in screen shares, as it's for the people watching, and left up in presentation mode, which is what
/// it's for. Dragged anywhere by the bubble itself; where it was left and how big it is stay with this computer. Shown
/// and put away from the Mirror tab, a Deck key or a quick tool, never by itself. Mirrored as the tab is, with the
/// tab's camera and look. Without desktop widget windows (Wayland) there's none.
/// </summary>
public sealed class MirrorBubble : IChipLifecycle, ICameraBubble
{
    /// <summary>How far in from the work area's bottom right a bubble opens the first time.</summary>
    const double Inset = 32;

    readonly MirrorSettings settings;
    readonly IDesktopWidgetWindows? platform;
    readonly IDispatcher dispatcher;
    Window? window;
    CameraView? camera;
    IDispatcherTimer? keeper;

    public MirrorBubble(MirrorSettings settings, IEnumerable<IDesktopWidgetWindows> platforms, IDispatcher dispatcher)
    {
        this.settings = settings;
        this.platform = platforms.FirstOrDefault();
        this.dispatcher = dispatcher;
    }

    /// <summary>This computer can float a bubble over its apps.</summary>
    public bool IsSupported => this.platform != null;

    /// <summary>The bubble is up.</summary>
    public bool IsOpen => this.window != null;

    /// <summary>How big it is: kept in this computer's settings, and a new size is a new window where the old one was.</summary>
    public string Size
    {
        get => this.settings.MirrorBubbleSize;
        set => this.settings.MirrorBubbleSize = value;
    }

    /// <summary>The bubble came or went, or was made another size. On the main thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        this.settings.Changed += (_, key) =>
        {
            // A new size is a new window, where the old one was.
            if (key == nameof(MirrorSettings.MirrorBubbleSize) && this.IsOpen)
                this.dispatcher.Dispatch(() =>
                {
                    this.Close();
                    this.Open();
                });
        };
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.dispatcher.Dispatch(this.Close);
        return Task.CompletedTask;
    }

    /// <summary>Shows the bubble, or puts it away.</summary>
    public void Toggle()
    {
        if (this.IsOpen)
            this.Close();
        else
            this.Open();
    }

    /// <summary>Shows the bubble where it was last left (the work area's bottom right the first time).</summary>
    public void Open()
    {
        if (this.window != null || this.platform is not { } platform)
            return;
        var side = MirrorSettings.BubbleSide(this.settings.MirrorBubbleSize);
        this.camera = new CameraView
        {
            CameraId = this.settings.MirrorCamera,
            Facing = CameraFacing.Front,
            Filter = Enum.TryParse<CameraFilter>(this.settings.MirrorFilter, out var f) ? f : CameraFilter.None,
            ScaleMode = PreviewScaleMode.AspectFill,
            IsPinchToZoomEnabled = false,
            WidthRequest = side,
            HeightRequest = side,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill
        };
        var camera = this.camera;
        camera.HandlerChanged += async (_, _) =>
        {
            if (camera.Handler == null || camera != this.camera)
                return;
            try
            {
                if (!await camera.RequestPermissionAsync() || camera != this.camera)
                    return;
                await camera.StartAsync();
                Ui.Platform.MirrorCamera(camera);
            }
            catch (Exception)
            {
                // A camera in use or unplugged leaves the ring empty; the tab says why when it's opened.
            }
        };
        // Over the camera, so a drag anywhere on the bubble moves it rather than reaching the camera's view.
        var handle = new BoxView { Color = Colors.Transparent, WidthRequest = side, HeightRequest = side };
        Breadcrumbs.Named(handle, "mirror.bubble");
        var bubble = new Border
        {
            StrokeThickness = 3,
            Stroke = Colors.White,
            StrokeShape = new Ellipse(),
            BackgroundColor = Colors.Black,
            WidthRequest = side,
            HeightRequest = side,
            Content = new Grid { Children = { camera, handle } }
        };
        var page = new ContentPage
        {
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            SafeAreaEdges = SafeAreaEdges.None,
            Content = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { bubble } }
        };
        var opened = new Window(page) { Title = "Notcho Camera", Width = side, Height = side };
        opened.HandlerChanged += (_, _) =>
        {
            if (opened.Handler?.PlatformView == null || opened != this.window)
                return;
            platform.Configure(opened, handle);
            var full = new Size(side, side + platform.TopInset(opened));
            platform.SetSize(opened, full);
            platform.SetPosition(opened, this.PlaceFor(full, platform.WorkArea));
            platform.Float(opened);
        };
        this.window = opened;
        Application.Current?.OpenWindow(opened);
        this.keeper ??= this.dispatcher.CreateTimer();
        this.keeper.Interval = TimeSpan.FromSeconds(2);
        this.keeper.Tick -= this.KeepPlace;
        this.keeper.Tick += this.KeepPlace;
        this.keeper.Start();
        Usage.Action("mirror.bubble.on");
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts the bubble away, its camera off, keeping where it was for next time.</summary>
    public void Close()
    {
        if (this.window is not { } open)
            return;
        this.KeepPlace(null, EventArgs.Empty);
        this.keeper?.Stop();
        try
        {
            _ = this.camera?.StopAsync();
        }
        catch (Exception)
        {
            // Already stopped.
        }
        this.camera = null;
        this.window = null;
        Application.Current?.CloseWindow(open);
        Usage.Action("mirror.bubble.off");
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Where it was last left, if that's still on a display; else the work area's bottom right.</summary>
    Point PlaceFor(Size size, Rect area)
    {
        if (MirrorSettings.ReadPoint(this.settings.MirrorBubblePlace) is { } kept && MirrorSettings.Fits(kept, size, area))
            return kept;
        return new Point(area.Right - size.Width - Inset, area.Bottom - size.Height - Inset);
    }

    /// <summary>Notes where the bubble is, as it's dragged, for next time.</summary>
    void KeepPlace(object? sender, EventArgs e)
    {
        if (this.window is { } open && this.platform?.GetPosition(open) is { } at)
            this.settings.MirrorBubblePlace = MirrorSettings.WritePoint(at);
    }
}
