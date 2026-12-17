using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>When the decorations are up. Stored by name: never renamed.</summary>
public enum DecorSchedule
{
    /// <summary>Never.</summary>
    Off,
    /// <summary>Each theme in its own season (December's lights, October's cobwebs), and nothing between them.</summary>
    Seasons,
    /// <summary>One theme, all year.</summary>
    Always
}

/// <summary>A set of decorations. Stored by name: never renamed.</summary>
public enum DecorTheme
{
    /// <summary>Strings of Christmas lights, holly in the corners, snow, and a Santa hat's fur on the notch. December.</summary>
    Holiday,
    /// <summary>Cheese melting off the edges, tortilla chips in the corners and falling, jalapeños. Notcho's own, on Nachos Day.</summary>
    Notcho,
    /// <summary>Gold and silver lights and confetti, and a burst of it at midnight. New Year's Eve and Day.</summary>
    NewYear,
    /// <summary>Orange and purple lights, cobwebs in the corners and falling leaves. October.</summary>
    Spooky,
    /// <summary>Icicles along a ridge of snow, and snow falling. January and February.</summary>
    Winter,
    /// <summary>Hearts on a string, and hearts drifting down. Before Valentine's Day.</summary>
    Hearts,
    /// <summary>Bunting, balloons in the corners and confetti. A birthday, set in Settings.</summary>
    Party
}

/// <summary>The colours of the Christmas lights. Stored by name: never renamed.</summary>
public enum DecorBulbs { Classic, Warm, CandyCane }

/// <summary>How big the decorations are. Stored by name: never renamed.</summary>
public enum DecorSize { Small, Medium, Large }

/// <summary>How they're drawn: smooth, or blocky 8-bit to go with Pixel Pals. Stored by name: never renamed.</summary>
public enum DecorStyle { Smooth, EightBit }

/// <summary>Something played over everything on purpose, for a few seconds. Stored by name: never renamed.</summary>
public enum DecorCelebrationKind
{
    /// <summary>Confetti fluttering down.</summary>
    Confetti,
    /// <summary>Nachos and their fixins raining down, tumbling, as on Notcho's website.</summary>
    Nachos,
    /// <summary>Rockets rising and bursting into sparks that fall and fade.</summary>
    Fireworks
}

/// <summary>How long a celebration plays. Stored by name: never renamed.</summary>
public enum DecorCelebrationLength { Short, Medium, Long }

/// <summary>How much of a celebration there is. Stored by name: never renamed.</summary>
public enum DecorCelebrationAmount { Few, Some, Lots }

/// <summary>The screen's decorations' settings.</summary>
public sealed class DecorSettings : ChipSettings
{
    /// <summary>
    /// Backed up but never synced: which edges and displays, the layer and the size fit this computer's screens, and
    /// whether to hold still on battery fits whether it has one.
    /// </summary>
    static readonly HashSet<string> ThisComputer = [nameof(DecorEdges), nameof(DecorAllDisplays), nameof(DecorDisplays), nameof(DecorOverWindows), nameof(DecorSize), nameof(DecorStillOnBattery)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>When they're up: off until asked for.</summary>
    public DecorSchedule DecorSchedule
    {
        get => Enum.TryParse<DecorSchedule>(this.Text(nameof(this.DecorSchedule)), out var schedule) ? schedule : DecorSchedule.Off;
        set => this.Set(nameof(this.DecorSchedule), value.ToString());
    }

    /// <summary>The theme kept up all year when <see cref="DecorSchedule"/> is <see cref="DecorSchedule.Always"/>.</summary>
    public DecorTheme DecorTheme
    {
        get => Enum.TryParse<DecorTheme>(this.Text(nameof(this.DecorTheme)), out var theme) ? theme : DecorTheme.Holiday;
        set => this.Set(nameof(this.DecorTheme), value.ToString());
    }

    /// <summary>The themes left out of the year, by name.</summary>
    public IReadOnlySet<DecorTheme> DecorSeasonsOff
    {
        get => (this.List(nameof(this.DecorSeasonsOff)) ?? []).Select(n => Enum.TryParse<DecorTheme>(n, out var t) ? (DecorTheme?)t : null).OfType<DecorTheme>().ToHashSet();
        set => this.Set(nameof(this.DecorSeasonsOff), value.Select(t => t.ToString()).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>The Christmas lights' colours.</summary>
    public DecorBulbs DecorBulbs
    {
        get => Enum.TryParse<DecorBulbs>(this.Text(nameof(this.DecorBulbs)), out var bulbs) ? bulbs : DecorBulbs.Classic;
        set => this.Set(nameof(this.DecorBulbs), value.ToString());
    }

    /// <summary>How the lights move: twinkling, chasing, or steady.</summary>
    public DecorBlinkKind DecorMotion
    {
        get => Enum.TryParse<DecorBlinkKind>(this.Text(nameof(this.DecorMotion)), out var motion) ? motion : DecorBlinkKind.Twinkle;
        set => this.Set(nameof(this.DecorMotion), value.ToString());
    }

    /// <summary>Snow, chips, leaves or confetti falling on the desktop, behind the windows.</summary>
    public bool DecorFalling
    {
        get => this.Bool(nameof(this.DecorFalling), true);
        set => this.Set(nameof(this.DecorFalling), value);
    }

    /// <summary>The closed notch dresses up for the theme too.</summary>
    public bool DecorDressNotch
    {
        get => this.Bool(nameof(this.DecorDressNotch), true);
        set => this.Set(nameof(this.DecorDressNotch), value);
    }

    public DecorStyle DecorStyle
    {
        get => Enum.TryParse<DecorStyle>(this.Text(nameof(this.DecorStyle)), out var style) ? style : DecorStyle.Smooth;
        set => this.Set(nameof(this.DecorStyle), value.ToString());
    }

    /// <summary>
    /// A celebration when a feature celebrates something (a timer done, the year turning) while the decorations are up:
    /// <see cref="DecorCelebrateWith"/>.
    /// </summary>
    public bool DecorCelebrate
    {
        get => this.Bool(nameof(this.DecorCelebrate), true);
        set => this.Set(nameof(this.DecorCelebrate), value);
    }

    /// <summary>The celebration a feature's celebrating plays: confetti, to start with.</summary>
    public DecorCelebrationKind DecorCelebrateWith
    {
        get => Enum.TryParse<DecorCelebrationKind>(this.Text(nameof(this.DecorCelebrateWith)), out var kind) ? kind : DecorCelebrationKind.Confetti;
        set => this.Set(nameof(this.DecorCelebrateWith), value.ToString());
    }

    /// <summary>The celebrations turned off, by name: no button, deck key or key for them. All on to start with.</summary>
    public IReadOnlySet<DecorCelebrationKind> DecorCelebrationsOff
    {
        get => (this.List(nameof(this.DecorCelebrationsOff)) ?? []).Select(n => Enum.TryParse<DecorCelebrationKind>(n, out var k) ? (DecorCelebrationKind?)k : null).OfType<DecorCelebrationKind>().ToHashSet();
        set => this.Set(nameof(this.DecorCelebrationsOff), value.Select(k => k.ToString()).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>How long a celebration plays.</summary>
    public DecorCelebrationLength DecorCelebrationLength
    {
        get => Enum.TryParse<DecorCelebrationLength>(this.Text(nameof(this.DecorCelebrationLength)), out var length) ? length : DecorCelebrationLength.Medium;
        set => this.Set(nameof(this.DecorCelebrationLength), value.ToString());
    }

    /// <summary>How much of a celebration there is: how many pieces, how many rockets.</summary>
    public DecorCelebrationAmount DecorCelebrationAmount
    {
        get => Enum.TryParse<DecorCelebrationAmount>(this.Text(nameof(this.DecorCelebrationAmount)), out var amount) ? amount : DecorCelebrationAmount.Some;
        set => this.Set(nameof(this.DecorCelebrationAmount), value.ToString());
    }

    /// <summary>The key (a <see cref="KeyBinding"/> name) tapped in any app to throw confetti; empty for none.</summary>
    public string DecorConfettiKey
    {
        get => this.Text(nameof(this.DecorConfettiKey)) ?? "";
        set => this.Set(nameof(this.DecorConfettiKey), value);
    }

    /// <summary>The key tapped in any app to rain nachos; empty for none.</summary>
    public string DecorNachosKey
    {
        get => this.Text(nameof(this.DecorNachosKey)) ?? "";
        set => this.Set(nameof(this.DecorNachosKey), value);
    }

    /// <summary>The key tapped in any app to set off fireworks; empty for none.</summary>
    public string DecorFireworksKey
    {
        get => this.Text(nameof(this.DecorFireworksKey)) ?? "";
        set => this.Set(nameof(this.DecorFireworksKey), value);
    }

    /// <summary>A celebration's key, by kind.</summary>
    public string KeyFor(DecorCelebrationKind kind) => kind switch
    {
        DecorCelebrationKind.Nachos => this.DecorNachosKey,
        DecorCelebrationKind.Fireworks => this.DecorFireworksKey,
        _ => this.DecorConfettiKey
    };

    /// <summary>Sets a celebration's key, by kind.</summary>
    public void SetKey(DecorCelebrationKind kind, string binding)
    {
        switch (kind)
        {
            case DecorCelebrationKind.Nachos:
                this.DecorNachosKey = binding;
                break;
            case DecorCelebrationKind.Fireworks:
                this.DecorFireworksKey = binding;
                break;
            default:
                this.DecorConfettiKey = binding;
                break;
        }
    }

    /// <summary>The day the party theme comes out through the year, "MM-dd"; empty for none.</summary>
    public string DecorBirthday
    {
        get => this.Text(nameof(this.DecorBirthday)) ?? "";
        set => this.Set(nameof(this.DecorBirthday), value);
    }

    /// <summary>Left in screen shares, screenshots and recordings.</summary>
    public bool DecorInShares
    {
        get => this.Bool(nameof(this.DecorInShares), false);
        set => this.Set(nameof(this.DecorInShares), value);
    }

    /// <summary>Which edges: the top, to start with.</summary>
    public DecorEdges DecorEdges
    {
        get => Enum.TryParse<DecorEdges>(this.Text(nameof(this.DecorEdges)), out var edges) ? edges : DecorEdges.Top;
        set => this.Set(nameof(this.DecorEdges), value.ToString());
    }

    /// <summary>Every display, ones plugged in later too, rather than those picked in <see cref="DecorDisplays"/>.</summary>
    public bool DecorAllDisplays
    {
        get => this.Bool(nameof(this.DecorAllDisplays), false);
        set => this.Set(nameof(this.DecorAllDisplays), value);
    }

    /// <summary>
    /// The displays picked, by <see cref="DecorDisplay.Id"/>, when <see cref="DecorAllDisplays"/> is off: none to start
    /// with, which is the main display. Picked displays that aren't plugged in stay picked, for when they are again.
    /// </summary>
    public IReadOnlyList<string> DecorDisplays
    {
        get => this.List(nameof(this.DecorDisplays)) ?? [];
        set => this.Set(nameof(this.DecorDisplays), value.Distinct().ToArray());
    }

    /// <summary>
    /// The edges always on top, over app windows; off to start with, so they're on the desktop behind them and never in
    /// the way of what's being worked on.
    /// </summary>
    public bool DecorOverWindows
    {
        get => this.Bool(nameof(this.DecorOverWindows), false);
        set => this.Set(nameof(this.DecorOverWindows), value);
    }

    public DecorSize DecorSize
    {
        get => Enum.TryParse<DecorSize>(this.Text(nameof(this.DecorSize)), out var size) ? size : DecorSize.Medium;
        set => this.Set(nameof(this.DecorSize), value.ToString());
    }

    /// <summary>Hold still (lit, nothing falling) while the computer runs on its battery.</summary>
    public bool DecorStillOnBattery
    {
        get => this.Bool(nameof(this.DecorStillOnBattery), true);
        set => this.Set(nameof(this.DecorStillOnBattery), value);
    }

    /// <summary>The birthday as a month and day, or null when none is set (or it can't be read).</summary>
    public static (int Month, int Day)? ReadBirthday(string saved)
    {
        var parts = saved.Split('-');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var month) || !int.TryParse(parts[1], out var day))
            return null;
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2024, month))
            return null;
        return (month, day);
    }

    public static string WriteBirthday(int month, int day) => $"{month:00}-{day:00}";
}

/// <summary>Which theme is up on a day, through the year.</summary>
public static class DecorSeasons
{
    /// <summary>
    /// The theme in season on <paramref name="day"/>, or null between seasons: a birthday first, then New Year's Eve and
    /// Day, December, Valentine's week, Nachos Day (6 November), October and winter. A theme left out lets the next one
    /// that's in season have the day.
    /// </summary>
    public static DecorTheme? For(DateTime day, IReadOnlySet<DecorTheme> off, (int Month, int Day)? birthday)
    {
        var (m, d) = (day.Month, day.Day);
        IEnumerable<DecorTheme> InSeason()
        {
            if (birthday is { } b && b.Month == m && (b.Day == d || (b.Month == 2 && b.Day == 29 && d == 28 && !DateTime.IsLeapYear(day.Year))))
                yield return DecorTheme.Party;
            if ((m == 12 && d == 31) || (m == 1 && d == 1))
                yield return DecorTheme.NewYear;
            if (m == 12)
                yield return DecorTheme.Holiday;
            if (m == 2 && d is >= 7 and <= 14)
                yield return DecorTheme.Hearts;
            if (m == 11 && d == 6)
                yield return DecorTheme.Notcho;
            if (m == 10)
                yield return DecorTheme.Spooky;
            if (m is 1 or 2)
                yield return DecorTheme.Winter;
        }
        return InSeason().Where(t => !off.Contains(t)).Select(t => (DecorTheme?)t).FirstOrDefault();
    }
}
