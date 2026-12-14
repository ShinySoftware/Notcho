using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Core.Tests;

/// <summary>The battery on the closed notch says its charge and whether it's charging, on the charger or on battery.</summary>
public sealed class BatteryLookTests
{
    [Theory]
    [InlineData(100, "battery.100percent")]
    [InlineData(88, "battery.100percent")]
    [InlineData(87, "battery.75percent")]
    [InlineData(63, "battery.75percent")]
    [InlineData(50, "battery.50percent")]
    [InlineData(25, "battery.25percent")]
    [InlineData(13, "battery.25percent")]
    [InlineData(12, "battery.0percent")]
    [InlineData(0, "battery.0percent")]
    public void The_fill_is_the_nearest_quarter(double percent, string symbol)
        => Assert.Equal(symbol, BatteryLook.Of(new BatteryReading(percent, false, false)).Symbol);

    [Theory]
    [InlineData(100, true)]
    [InlineData(50, true)]
    [InlineData(49, false)]
    [InlineData(5, false)]
    public void The_plug_inside_is_black_over_the_fill_and_white_over_the_empty_part(double percent, bool black)
        => Assert.Equal(black ? Colors.Black : Ui.Text, BatteryLook.PlugInk(new BatteryReading(percent, false, true)));

    [Fact]
    public void Charging_is_the_green_bolt_with_the_number_in_white()
    {
        var look = BatteryLook.Of(new BatteryReading(5, true, true));
        Assert.Equal("battery.100percent.bolt", look.Symbol);
        Assert.Equal(Ui.Green, look.Tint);
        Assert.Equal(Ui.Text, look.Ink);
        Assert.False(look.Plugged);
    }

    [Theory]
    [InlineData(100, "battery.100percent")]
    [InlineData(80, "battery.75percent")]
    [InlineData(5, "battery.0percent")]
    public void On_the_charger_but_not_charging_has_a_plug_and_never_looks_low(double percent, string symbol)
    {
        var look = BatteryLook.Of(new BatteryReading(percent, false, true));
        Assert.Equal(symbol, look.Symbol);
        Assert.True(look.Plugged);
        Assert.Equal(Ui.Text, look.Tint);
        Assert.Equal(Ui.Text, look.Ink);
    }

    [Theory]
    [InlineData(21, false, false)]
    [InlineData(20, true, false)]
    [InlineData(11, true, false)]
    [InlineData(10, false, true)]
    [InlineData(0, false, true)]
    public void On_battery_it_turns_orange_then_red(double percent, bool orange, bool red)
    {
        var look = BatteryLook.Of(new BatteryReading(percent, false, false));
        var expected = red ? Ui.Red : orange ? Ui.Orange : Ui.Text;
        Assert.Equal(expected, look.Tint);
        Assert.Equal(expected, look.Ink);
        Assert.False(look.Plugged);
    }

    [Theory]
    [InlineData(84.6, "85%")]
    [InlineData(100.4, "100%")]
    [InlineData(-1, "0%")]
    public void The_charge_is_a_whole_percent(double percent, string text)
        => Assert.Equal(text, BatteryLook.Percent(new BatteryReading(percent, false, false)));
}
