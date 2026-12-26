using Notcho.Services;
namespace Notcho.Views;

/// <summary>
/// A feature's everyday settings on its own tab, under what it does, so the gear is only for the rest: a card of plain rows,
/// each a symbol, a name and its switch, stepper or choice. Named with the Settings page's own words, and saved as they're changed,
/// as there. Only in the notch's panel (<c>ChipTabHost.InPanel</c>): a widget on the desktop hasn't the room.
/// </summary>
public static class TabSettings
{
    const double RowHeight = 36;

    /// <summary>The rows in their card, a line between each.</summary>
    public static View Card(IReadOnlyList<View> rows)
    {
        var stack = new VerticalStackLayout();
        foreach (var (row, i) in rows.Select((r, i) => (r, i)))
        {
            if (i > 0)
                stack.Children.Add(new BoxView { Color = Ui.Separator, HeightRequest = 1 });
            stack.Children.Add(row);
        }
        return Ui.Card(stack, new Thickness(12, 2));
    }

    /// <summary>On or off.</summary>
    public static View Switch(string title, string symbol, Color tint, bool value, Action<bool> changed)
    {
        var on = new Switch { IsToggled = value, OnColor = Ui.Blue, VerticalOptions = LayoutOptions.Center, AutomationId = $"tab-setting-{title}" };
        SemanticProperties.SetDescription(on, title);
        on.Toggled += (_, e) =>
        {
            Breadcrumbs.Toggled(on, e.Value, symbol);
            changed(e.Value);
        };
        return Row(title, symbol, tint, on);
    }

    /// <summary>A whole number, up or down by one.</summary>
    /// <param name="unit">What's counted, said after the number.</param>
    public static View Stepper(string title, string symbol, Color tint, double value, double min, double max, string unit, Action<double> changed)
    {
        var shown = Ui.Label($"{value:0} {unit}", 12, color: Ui.Secondary);
        shown.VerticalOptions = LayoutOptions.Center;
        var stepper = new Stepper { Minimum = min, Maximum = max, Increment = 1, Value = value, VerticalOptions = LayoutOptions.Center, AutomationId = $"tab-setting-{title}" };
        SemanticProperties.SetDescription(stepper, title);
        stepper.ValueChanged += (_, e) =>
        {
            shown.Text = $"{e.NewValue:0} {unit}";
            Breadcrumbs.Set(stepper, e.NewValue, symbol);
            changed(e.NewValue);
        };
        return Row(title, symbol, tint, new HorizontalStackLayout { Spacing = 10, Children = { shown, stepper } });
    }

    /// <summary>One of a few, each a chip that's picked at once: the tab is built again on the setting to light the new one.</summary>
    /// <param name="options">Each choice's stored value and the words on its chip.</param>
    public static View Choice(string title, string symbol, Color tint, IReadOnlyList<(string Value, string Text)> options, string value, Action<string> changed)
    {
        var chips = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        foreach (var (option, text) in options)
            chips.Children.Add(Ui.Chip(text, () => changed(option), selected: option == value, id: $"tab-setting-{title}-{option}"));
        return Row(title, symbol, tint, chips);
    }

    static Grid Row(string title, string symbol, Color tint, View control)
    {
        var name = Ui.Label(title, 13);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            HeightRequest = RowHeight,
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Symbol(symbol, 14, tint).At(column: 0), name.At(column: 1), control.At(column: 2) }
        };
    }
}
