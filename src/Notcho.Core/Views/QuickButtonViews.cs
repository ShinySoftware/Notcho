using Notcho.Services;
using MotionIconView = Shiny.Maui.Controls.MotionIconView;

namespace Notcho.Views;

/// <summary>
/// A quick button's view (<see cref="QuickButton"/>), the same in the bar under every tab and on the closed notch: the
/// action's SF Symbol where it gives one, else its Deck icon; lit in its tint while the action is on, plain otherwise, and
/// restyled in place as that changes.
/// </summary>
static class QuickButtonViews
{
    /// <summary>A button that does <paramref name="pressed"/>, with its name as its hint and tooltip.</summary>
    public static Border Make(QuickButton look, double size, Thickness padding, Color? background, Action pressed)
    {
        Border button;
        if (look.Symbol != null)
        {
            button = Ui.SymbolButton(look.Symbol, pressed, size, Ui.Text, look.Name, background, padding, id: "quick." + look.ActionId);
        }
        else
        {
            var box = Ui.SymbolBox(size);
            button = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                BackgroundColor = background ?? Colors.Transparent,
                Padding = padding,
                VerticalOptions = LayoutOptions.Center,
                AutomationId = "quick." + look.ActionId,
                Content = new MotionIconView { Icon = look.Icon, Color = Ui.Text, WidthRequest = box, HeightRequest = box, InputTransparent = true }
            }.Pressable(pressed);
            SemanticProperties.SetDescription(button, look.Name);
        }
        ToolTipProperties.SetText(button, look.Name);
        Style(button, look, size, background);
        return button;
    }

    /// <summary>Lit in its tint while it's on, plain otherwise.</summary>
    public static void Style(Border button, QuickButton look, double size, Color? background)
    {
        var ink = look.IsOn ? look.Tint : Ui.Text;
        if (look.Symbol != null)
            button.SetSymbol(look.Symbol, size, ink);
        else if (button.Content is MotionIconView icon)
        {
            icon.Icon = look.Icon;
            icon.Color = ink;
        }
        button.BackgroundColor = look.IsOn ? look.Tint.WithAlpha(0.25f) : background ?? Colors.Transparent;
    }
}
