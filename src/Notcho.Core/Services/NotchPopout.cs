using Notcho.Platform;
using Notcho.Views;
using Shiny.Maui.Controls;
using Shiny.Maui.Controls.Desktop.Notch;

namespace Notcho.Services;

/// <summary>
/// The window a notch's popouts are in: one per display, made the first time something drops down and kept for the next.
/// It's a window of its own so the notch never has to move or change to make room for what dropped down beside it, and so
/// nothing see-through is left over the apps between the two.
/// </summary>
sealed class NotchPopout(INotchWindowFactory factory, string? displayId, IPointerPresence? presence) : IDisposable
{
    INotchWindowService? shown;
    IDisposable? tracking;
    /// <summary>The pointer was found to be elsewhere, though the window still says it's over it (see <see cref="IPointerPresence"/>).</summary>
    bool pointerAway;

    /// <summary>The popout's window once there is one, to tell files dragged over it from those over other windows.</summary>
    public Window? Window => this.shown?.Window;

    public bool IsPointerOver => this.shown is { IsPointerOver: true } && !this.pointerAway;

    /// <summary>The pointer came onto the popout, or left it.</summary>
    public event Action<bool>? PointerChanged;

    /// <summary>Shows a view at a point on the display, in points from its top left corner.</summary>
    public async Task ShowAsync(View view, Point at)
    {
        if (this.shown == null)
        {
            this.shown = factory.Create(displayId);
            this.shown.PointerEntered += (_, _) => this.PointerChanged?.Invoke(true);
            this.shown.PointerExited += (_, _) => this.PointerChanged?.Invoke(false);
        }
        // Before the content: anchored, the window takes no shape from the camera.
        this.shown.Anchor = at;
        await this.shown.ShowAsync(view, Configure);
        if (this.tracking == null && presence != null && this.shown.Window is { } window)
        {
            this.tracking = presence.Track(window, here =>
            {
                this.pointerAway = !here;
                this.PointerChanged?.Invoke(here);
            });
        }
    }

    /// <summary>Moves it, for something else dropping down in its place.</summary>
    public void MoveTo(Point at)
    {
        if (this.shown != null)
            this.shown.Anchor = at;
    }

    /// <summary>
    /// Rolls it back up into the notch (or takes it off at once, when the notch is about to open in its place), and lets go
    /// of what it showed: a page left behind would keep a camera or a video going. False when something dropped down again
    /// on the way, and it stayed.
    /// </summary>
    public async Task<bool> HideAsync(bool roll)
    {
        if (this.shown is not { IsVisible: true } window)
            return true;
        if (roll)
            await window.HideAsync();
        else
            window.Hide();
        if (window.IsVisible)
            return false;
        await window.SetContentAsync(null, Configure);
        return !window.IsVisible;
    }

    /// <summary>The popout draws itself (see <see cref="PopoutView"/>); its corners are for a head that cuts the window to them.</summary>
    static void Configure(NotchView view)
    {
        view.Shape = NotchShape.Notch;
        view.ContentPadding = new Thickness(0);
        view.SurfaceColor = Colors.Transparent;
        view.CornerRadius = PopoutView.CornerRadius;
    }

    public void Dispose()
    {
        this.tracking?.Dispose();
        this.shown?.Dispose();
    }
}
