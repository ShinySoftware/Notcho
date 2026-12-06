namespace Notcho.Platform;

/// <summary>The battery's charge, and whether it's charging or on the charger.</summary>
/// <param name="Percent">0..100.</param>
/// <param name="Charging">Taking charge now.</param>
/// <param name="OnPower">Plugged in, charging or not (a full battery on the charger isn't charging).</param>
public readonly record struct BatteryReading(double Percent, bool Charging, bool OnPower);

/// <summary>The computer's battery, for the closed notch. Optional: a head registers one where it can read it.</summary>
public interface IBatteryReader
{
    /// <summary>Now, or null with no battery (a desktop) or none that can be read.</summary>
    BatteryReading? Read();

    /// <summary>
    /// The charge or the power source changed, said by the system (on the main thread), so nothing has to ask every
    /// second. A head that can't hear it leaves this as it is, and the battery is read when the notch or plate is built.
    /// </summary>
    event EventHandler? Changed
    {
        add { }
        remove { }
    }
}
