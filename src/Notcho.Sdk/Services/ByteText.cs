namespace Notcho.Services;

/// <summary>Sizes and rates in bytes, as the notch writes them.</summary>
public static class ByteText
{
    static readonly ByteUnitsLocalized L = new(Strings.For<ByteUnits>());

    /// <summary>"1.2 MB": a size, in the language Notcho shows.</summary>
    public static string Bytes(double bytes)
    {
        string[] units = [L.UnitB, L.UnitKB, L.UnitMB, L.UnitGB, L.UnitTB];
        var i = 0;
        while (bytes >= 1024 && i < units.Length - 1)
        {
            bytes /= 1024;
            i++;
        }
        return i == 0 ? $"{bytes:0} {units[i]}" : $"{bytes:0.0} {units[i]}";
    }

    /// <summary>
    /// A rate in four characters at most, for the closed notch: "0K" to "999K", then "1.0M", "12M" and so on.
    /// Never wider than <see cref="CompactWidest"/>, so a reading ticking in place keeps its width.
    /// </summary>
    public static string Compact(double bytes)
    {
        string[] units = ["K", "M", "G", "T"];
        var value = bytes / 1024;
        var i = 0;
        while (value >= 999.5 && i < units.Length - 1)
        {
            value /= 1024;
            i++;
        }
        return i > 0 && value < 9.95 ? $"{value:0.0}{units[i]}" : $"{value:0}{units[i]}";
    }

    /// <summary>"24 MB": a file's size, as the tray, the converter and Drop write it.</summary>
    public static string FileSize(long bytes) => bytes switch
    {
        < 1024 => L.SizeBytesFormat(bytes),
        < 1024 * 1024 => L.SizeKilobytesFormat($"{bytes / 1024.0:0.#}"),
        < 1024L * 1024 * 1024 => L.SizeMegabytesFormat($"{bytes / 1024.0 / 1024:0.#}"),
        _ => L.SizeGigabytesFormat($"{bytes / 1024.0 / 1024 / 1024:0.##}")
    };

    /// <summary>The widest <see cref="Compact"/> can be, to measure by.</summary>
    public const string CompactWidest = "888M";
}

/// <summary>The size units' names (B, KB, MB, GB, TB), in the language Notcho shows.</summary>
public sealed class ByteUnits;
