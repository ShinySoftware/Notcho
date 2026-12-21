using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;

namespace Notcho.Views;

/// <summary>
/// The short message a Settings page shows at the foot of its rows (see <see cref="SettingsPageHost.Toast"/>), in the
/// Settings window and in the notch's panel: drawn only while there's one to show, and never in the mouse's way.
/// </summary>
sealed class SettingsToast : Border
{
    /// <summary>How long a toast stays up.</summary>
    static readonly TimeSpan ShowsFor = TimeSpan.FromSeconds(4);

    /// <summary>
    /// The toast showing, and until when: kept here rather than on a page, because the page is made afresh to show a change
    /// and a toast is often raised just as that happens. Each new page shows what's left of it.
    /// </summary>
    static (string Text, SettingsToastKind Kind, DateTimeOffset Until, int Id)? showing;
    static int ids;

    public SettingsToast()
    {
        this.IsVisible = false;
        this.Opacity = 0;
        this.InputTransparent = true;
        this.HorizontalOptions = LayoutOptions.Center;
        this.VerticalOptions = LayoutOptions.End;
        this.Margin = new Thickness(24, 0, 24, 22);
        this.Padding = new Thickness(14, 10);
        this.StrokeThickness = 1;
        this.Stroke = Ui.Separator;
        this.StrokeShape = new RoundRectangle { CornerRadius = 12 };
        this.BackgroundColor = Ui.Raised;
        this.Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.35f, Radius = 14, Offset = new Point(0, 4) };
    }

    /// <summary>Shows a message here, in place of any other.</summary>
    public void Raise(string text, SettingsToastKind kind)
    {
        showing = (text, kind, DateTimeOffset.UtcNow + ShowsFor, ++ids);
        this.Draw(fadeIn: true);
    }

    /// <summary>The toast showing now, if any, for what's left of its time; then gone, unless a newer one has taken its place.</summary>
    public void Draw(bool fadeIn)
    {
        if (showing is not { } shown || shown.Until <= DateTimeOffset.UtcNow)
            return;
        var (symbol, tint) = shown.Kind switch
        {
            SettingsToastKind.Success => ("checkmark.circle.fill", Ui.Green),
            SettingsToastKind.Error => ("xmark.circle.fill", Ui.Red),
            _ => ("info.circle.fill", Ui.Blue)
        };
        var label = Ui.Label(shown.Text, 13, color: Ui.Text);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 3;
        label.VerticalOptions = LayoutOptions.Center;
        this.Content = new HorizontalStackLayout
        {
            Spacing = 10,
            Children = { Ui.Symbol(symbol, 16, tint).CenteredVertically(), label }
        };
        this.IsVisible = true;
        if (fadeIn)
            _ = this.FadeToAsync(1, 160);
        else
            this.Opacity = 1;
        var left = shown.Until - DateTimeOffset.UtcNow;
        this.Dispatcher.DispatchDelayed(left, async () =>
        {
            if (showing?.Id != shown.Id)
                return;
            showing = null;
            await this.FadeToAsync(0, 200);
            this.IsVisible = false;
        });
    }
}
