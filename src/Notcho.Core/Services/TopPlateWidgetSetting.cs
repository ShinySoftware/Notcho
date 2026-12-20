namespace Notcho.Services;

/// <summary>A widget put on the top plate: which side of the notch, which feature's, and the size picked for it.</summary>
/// <remarks>Stored a line each ("Right|Weather|Medium"), each side's in order from the notch outwards.</remarks>
public sealed record TopPlateWidgetSetting(bool Right, string Id, WidgetSize Size)
{
    public override string ToString() => $"{(this.Right ? "Right" : "Left")}|{this.Id}|{this.Size}";

    /// <summary>Reads the lines back; one that can't be read is left out, and a widget is only there once.</summary>
    public static IReadOnlyList<TopPlateWidgetSetting> Parse(IEnumerable<string> lines) => lines
        .Select(l => l.Split('|'))
        .Where(p => p.Length == 3 && p[0] is "Left" or "Right" && p[1].Length > 0)
        .Select(p => new TopPlateWidgetSetting(p[0] == "Right", p[1], Enum.TryParse<WidgetSize>(p[2], out var size) && Enum.IsDefined(size) ? size : WidgetSize.Small))
        .DistinctBy(w => w.Id)
        .ToList();

    /// <summary>What a plate starts with: a few things worth seeing all day, less what the notch itself already shows.</summary>
    public static IReadOnlyList<TopPlateWidgetSetting> Defaults(IReadOnlyList<string> onNotch)
    {
        TopPlateWidgetSetting[] start =
        [
            new(false, "Music", WidgetSize.Medium),
            new(false, "Cpu", WidgetSize.Medium),
            new(false, "KeepAwake", WidgetSize.Small),
            new(true, "Weather", WidgetSize.Medium),
            new(true, "Battery", WidgetSize.Small),
            new(true, "Clock", WidgetSize.Medium),
            new(true, "AllNotchos", WidgetSize.Small)
        ];
        return start.Where(w => !onNotch.Contains(w.Id)).ToList();
    }
}
