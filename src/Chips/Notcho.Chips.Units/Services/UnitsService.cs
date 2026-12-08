using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using Shiny;
using Notcho.Platform;
using UnitsNet;
using UnitsNet.Units;

namespace Notcho.Services;

/// <summary>A kind of measurement the Units tab converts, with the units worth offering for it.</summary>
/// <param name="Name">Its identifier, kept in settings and automation ids.</param>
/// <param name="Title">What the tab calls it, in the chosen language.</param>
public sealed record UnitQuantity(string Name, string Title, string Symbol, IReadOnlyList<Enum> Units);

/// <summary>A unit as the tab shows it.</summary>
public sealed record UnitChoice(Enum Unit, string Name, string Abbreviation)
{
    public string Id => this.Unit.ToString();
}

/// <summary>
/// The Units tab, with UnitsNet doing the arithmetic: a number typed in one unit, shown in every other
/// unit of its quantity. UnitsNet knows over a hundred quantities and thousands of units; the tab offers
/// the everyday ones, so its lists are short enough to read at a glance.
/// </summary>
/// <remarks>
/// Typing changes the numbers only, so the tab redraws them in place; <see cref="Changed"/> is for a new
/// quantity or unit, when the lists themselves change and the tab is built again.
/// </remarks>
[Singleton]
public sealed partial class UnitsService : IChipLifecycle
{
    const int MaxDigits = 15;
    static readonly UnitsServiceLocalized L = new(Strings.For<UnitsService>());
    /// <summary>The same table, looked up by each unit's own key ("UnitLengthMeter").</summary>
    static readonly IStringLocalizer UnitNames = Strings.For<UnitsService>();

    public static readonly IReadOnlyList<UnitQuantity> Quantities =
    [
        new("Length", L.QuantityLength, "ruler", [LengthUnit.Millimeter, LengthUnit.Centimeter, LengthUnit.Meter, LengthUnit.Kilometer, LengthUnit.Inch, LengthUnit.Foot, LengthUnit.Yard, LengthUnit.Mile, LengthUnit.NauticalMile]),
        new("Mass", L.QuantityMass, "scalemass.fill", [MassUnit.Milligram, MassUnit.Gram, MassUnit.Kilogram, MassUnit.Tonne, MassUnit.Ounce, MassUnit.Pound, MassUnit.Stone, MassUnit.ShortTon]),
        new("Temperature", L.QuantityTemperature, "thermometer.medium", [TemperatureUnit.DegreeCelsius, TemperatureUnit.DegreeFahrenheit, TemperatureUnit.Kelvin]),
        new("Volume", L.QuantityVolume, "drop.fill", [VolumeUnit.Milliliter, VolumeUnit.Liter, VolumeUnit.CubicMeter, VolumeUnit.UsTeaspoon, VolumeUnit.UsTablespoon, VolumeUnit.UsCustomaryCup, VolumeUnit.UsOunce, VolumeUnit.UsGallon, VolumeUnit.ImperialGallon]),
        new("Area", L.QuantityArea, "square.dashed", [AreaUnit.SquareCentimeter, AreaUnit.SquareMeter, AreaUnit.Hectare, AreaUnit.SquareKilometer, AreaUnit.SquareInch, AreaUnit.SquareFoot, AreaUnit.Acre, AreaUnit.SquareMile]),
        new("Speed", L.QuantitySpeed, "speedometer", [SpeedUnit.MeterPerSecond, SpeedUnit.KilometerPerHour, SpeedUnit.MilePerHour, SpeedUnit.FootPerSecond, SpeedUnit.Knot]),
        new("Time", L.QuantityTime, "clock.fill", [DurationUnit.Millisecond, DurationUnit.Second, DurationUnit.Minute, DurationUnit.Hour, DurationUnit.Day, DurationUnit.Week, DurationUnit.Month30, DurationUnit.Year365]),
        new("Data", L.QuantityData, "externaldrive.fill", [InformationUnit.Bit, InformationUnit.Byte, InformationUnit.Kilobyte, InformationUnit.Megabyte, InformationUnit.Gigabyte, InformationUnit.Terabyte, InformationUnit.Kibibyte, InformationUnit.Mebibyte, InformationUnit.Gibibyte, InformationUnit.Tebibyte]),
        new("Energy", L.QuantityEnergy, "bolt.fill", [EnergyUnit.Joule, EnergyUnit.Kilojoule, EnergyUnit.Calorie, EnergyUnit.Kilocalorie, EnergyUnit.WattHour, EnergyUnit.KilowattHour, EnergyUnit.BritishThermalUnit]),
        new("Power", L.QuantityPower, "powerplug.fill", [PowerUnit.Watt, PowerUnit.Kilowatt, PowerUnit.Megawatt, PowerUnit.MechanicalHorsepower, PowerUnit.MetricHorsepower, PowerUnit.BritishThermalUnitPerHour]),
        new("Pressure", L.QuantityPressure, "gauge.with.dots.needle.50percent", [PressureUnit.Pascal, PressureUnit.Kilopascal, PressureUnit.Bar, PressureUnit.Millibar, PressureUnit.Atmosphere, PressureUnit.PoundForcePerSquareInch, PressureUnit.MillimeterOfMercury, PressureUnit.InchOfMercury]),
        new("Angle", L.QuantityAngle, "angle", [AngleUnit.Degree, AngleUnit.Radian, AngleUnit.Gradian, AngleUnit.Arcminute, AngleUnit.Arcsecond, AngleUnit.Revolution]),
        new("Fuel", L.QuantityFuel, "fuelpump.fill", [FuelEfficiencyUnit.LiterPer100Kilometers, FuelEfficiencyUnit.KilometerPerLiter, FuelEfficiencyUnit.MilePerUsGallon, FuelEfficiencyUnit.MilePerUkGallon]),
        new("Frequency", L.QuantityFrequency, "waveform.path", [FrequencyUnit.Hertz, FrequencyUnit.Kilohertz, FrequencyUnit.Megahertz, FrequencyUnit.Gigahertz, FrequencyUnit.BeatPerMinute])
    ];

    readonly UnitsSettings settings;
    readonly IClipboardWatcher clipboard;
    string input;
    // The number on show came from somewhere else (a unit picked, a result taken): the next digit starts afresh.
    bool fresh = true;

    public UnitsService(UnitsSettings settings, IClipboardWatcher clipboard)
    {
        this.settings = settings;
        this.clipboard = clipboard;
        this.Load();
    }

    /// <summary>The conversion as last left, from settings.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Quantity), nameof(Units), nameof(From), nameof(input))]
    void Load()
    {
        this.Quantity = Quantities.FirstOrDefault(q => q.Name == this.settings.UnitsQuantity) ?? Quantities[0];
        this.Units = Choices(this.Quantity);
        this.From = this.Units.FirstOrDefault(u => u.Id == this.settings.UnitsFrom) ?? this.Units[DefaultFrom(this.Quantity)];
        this.input = Double.TryParse(this.settings.UnitsValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ? this.settings.UnitsValue : "1";
        this.fresh = true;
    }

    Task IChipLifecycle.StartAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Restored from a backup: read again, or the next key pressed would save the old conversion over it.</summary>
    Task IChipLifecycle.OnSettingsChangedAsync(SettingsChange change)
    {
        this.Load();
        this.Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    /// <summary>A new quantity or unit: the tab's lists change.</summary>
    public event EventHandler? Changed;

    public UnitQuantity Quantity { get; private set; }

    public IReadOnlyList<UnitChoice> Units { get; private set; }

    /// <summary>The unit the number is typed in.</summary>
    public UnitChoice From { get; private set; }

    /// <summary>The number as typed, for the display ("1,250.5").</summary>
    public string Input => Group(this.input);

    double Value => Double.TryParse(this.input, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>The number in <paramref name="unit"/>, for showing.</summary>
    public string Show(UnitChoice unit) => Format(this.Convert(unit));

    double Convert(UnitChoice unit)
    {
        if (unit.Unit.Equals(this.From.Unit))
            return this.Value;
        try
        {
            return UnitConverter.Convert(this.Value, this.From.Unit, unit.Unit);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or DivideByZeroException)
        {
            // Fuel economy has no answer for zero (l/100km of nothing is endless).
            return Double.NaN;
        }
    }

    public void Choose(UnitQuantity quantity)
    {
        if (quantity == this.Quantity)
            return;
        this.Quantity = quantity;
        this.Units = Choices(quantity);
        this.From = this.Units[DefaultFrom(quantity)];
        this.input = "1";
        this.fresh = true;
        this.Save();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Picks the unit to type in. The number carries over, now in that unit, so a result can be taken further.</summary>
    public void Choose(UnitChoice unit)
    {
        if (unit.Unit.Equals(this.From.Unit))
            return;
        var value = this.Convert(unit);
        this.From = unit;
        this.input = Double.IsFinite(value) ? Raw(value) : "0";
        this.fresh = true;
        this.Save();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A key on the keypad: a digit, ".", "±", "⌫" or "AC".</summary>
    public void Press(string key)
    {
        switch (key)
        {
            case "AC":
                this.input = "0";
                this.fresh = true;
                break;

            case "⌫":
                this.input = this.fresh ? "0" : this.input.Length <= 1 || this.input is ['-', _] ? "0" : this.input[..^1];
                this.fresh = false;
                break;

            case "±":
                this.input = this.input.StartsWith('-') ? this.input[1..] : this.input == "0" ? "0" : "-" + this.input;
                this.fresh = false;
                break;

            case ".":
                if (this.fresh)
                    this.input = "0.";
                else if (!this.input.Contains('.'))
                    this.input += ".";
                this.fresh = false;
                break;

            default:
                var negative = this.input.StartsWith('-') && !this.fresh;
                var digits = this.fresh ? "0" : negative ? this.input[1..] : this.input;
                if (digits.Count(Char.IsAsciiDigit) >= MaxDigits)
                    return;
                digits = digits == "0" ? key : digits + key;
                this.input = negative ? "-" + digits : digits;
                this.fresh = false;
                break;
        }
        this.Save();
    }

    /// <summary>Puts the number in <paramref name="unit"/> on the clipboard, with its abbreviation.</summary>
    public string Copy(UnitChoice unit)
    {
        var text = $"{Format(this.Convert(unit))} {unit.Abbreviation}";
        this.clipboard.SetText(text);
        return text;
    }

    void Save()
    {
        this.settings.UnitsQuantity = this.Quantity.Name;
        this.settings.UnitsFrom = this.From.Id;
        this.settings.UnitsValue = this.input;
    }

    // ---------------------------------------------------------------------------------------------

    static IReadOnlyList<UnitChoice> Choices(UnitQuantity quantity) => quantity.Units
        .Select(u => new UnitChoice(u, Name(u), Abbreviation(u)))
        .ToList();

    /// <summary>The unit a quantity starts in: the metric everyday one.</summary>
    static int DefaultFrom(UnitQuantity quantity)
    {
        var index = quantity.Units.ToList().FindIndex(u => u is LengthUnit.Meter or MassUnit.Kilogram or TemperatureUnit.DegreeCelsius or VolumeUnit.Liter
            or AreaUnit.SquareMeter or SpeedUnit.KilometerPerHour or DurationUnit.Hour or InformationUnit.Megabyte or EnergyUnit.Kilocalorie
            or PowerUnit.Kilowatt or PressureUnit.Bar or AngleUnit.Degree or FuelEfficiencyUnit.LiterPer100Kilometers or FrequencyUnit.Hertz);
        return Math.Max(index, 0);
    }

    /// <summary>The unit's translated name; worked out from UnitsNet's English name for one without an entry.</summary>
    static string Name(Enum unit)
    {
        var name = UnitNames[$"Unit{unit.GetType().Name.Replace("Unit", "", StringComparison.Ordinal)}{unit}"];
        return name.ResourceNotFound ? EnglishName(unit) : name.Value;
    }

    static string EnglishName(Enum unit)
    {
        var plural = UnitsNet.Quantity.TryGetUnitInfo(unit, out var info) ? info.PluralName : unit.ToString();
        var words = Words().Replace(plural, " $1").Trim();
        return words
            .Replace("Us ", "US ").Replace("Uk ", "UK ").Replace(" Of ", " of ").Replace(" Per ", " per ")
            .Replace("Degrees ", "").Replace("Month30", "Months").Replace("Year365", "Years").Replace("Months30", "Months").Replace("Years365", "Years")
            .Replace("Customary ", "").Replace(" For", "-force").Replace("Force ", "")
            .Replace("Liters per100 Kilometers", "Liters per 100 km");
    }

    static string Abbreviation(Enum unit)
    {
        try
        {
            return UnitsNetSetup.Default.UnitAbbreviations.GetDefaultAbbreviation(unit.GetType(), System.Convert.ToInt32(unit, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return unit.ToString();
        }
    }

    /// <summary>The number typed, as digits only, for carrying on typing.</summary>
    static string Raw(double value) => Math.Round(value, Decimals(value)).ToString("0.###############", CultureInfo.InvariantCulture);

    /// <summary>
    /// Readable: grouped thousands, about seven significant digits, and an exponent once it's past what
    /// that reads well as (a terabyte in bits, a nanometre in miles).
    /// </summary>
    public static string Format(double value)
    {
        if (Double.IsNaN(value) || Double.IsInfinity(value))
            return "—";
        var size = Math.Abs(value);
        if (size != 0 && (size >= 1e12 || size < 1e-6))
            return value.ToString("0.#####E+0", CultureInfo.CurrentCulture);
        return Math.Round(value, Decimals(value)).ToString("#,0.##########", CultureInfo.CurrentCulture);
    }

    static int Decimals(double value)
    {
        var size = Math.Abs(value);
        if (size == 0)
            return 0;
        return Math.Clamp(7 - (int)Math.Floor(Math.Log10(size)) - 1, 0, 12);
    }

    /// <summary>The typed number with its thousands grouped, keeping a trailing point or zeros as typed.</summary>
    static string Group(string raw)
    {
        var negative = raw.StartsWith('-');
        var body = negative ? raw[1..] : raw;
        var point = body.IndexOf('.');
        var whole = point < 0 ? body : body[..point];
        var grouped = Int64.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out var w) ? w.ToString("#,0", CultureInfo.CurrentCulture) : whole;
        var fraction = point < 0 ? "" : CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + body[(point + 1)..];
        return (negative ? "-" : "") + grouped + fraction;
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex Words();
}
