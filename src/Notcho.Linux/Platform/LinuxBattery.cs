using System.Globalization;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>The first battery under <c>/sys/class/power_supply</c>, as the kernel reports it.</summary>
[Singleton]
sealed class LinuxBattery : IBatteryReader
{
    const string PowerSupply = "/sys/class/power_supply";

    public BatteryReading? Read()
    {
        try
        {
            if (!Directory.Exists(PowerSupply))
                return null;

            var battery = Directory.EnumerateDirectories(PowerSupply)
                .Where(d => Read(d, "type") == "Battery" && Read(d, "scope") != "Device")
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();
            if (battery == null || !Double.TryParse(Read(battery, "capacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                return null;

            // Charging, Discharging, Full, Not charging (held below full on the charger) or Unknown.
            var status = Read(battery, "status");
            return new BatteryReading(percent, status == "Charging", status is "Charging" or "Full" or "Not charging");
        }
        catch
        {
            return null;
        }
    }

    static string? Read(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }
}
