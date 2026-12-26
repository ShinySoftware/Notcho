using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Which side of the display the lower third sits on. Stored by name: never renamed.</summary>
public enum OnAirSide
{
    Left,
    Right
}

/// <summary>On air's settings: what the lower third and the be-right-back card say, their look, and their shortcuts.</summary>
public sealed class OnAirSettings : ChipSettings
{
    /// <summary>The shortcuts offered for each card, none to start with.</summary>
    public static readonly IReadOnlyList<string> LowerThirdKeyChoices = ["Control+Option+Command+3", "Control+Option+Command+Y"];
    public static readonly IReadOnlyList<string> BrbKeyChoices = ["Control+Option+Command+B", "Control+Option+Command+Z"];

    /// <summary>The countdowns the tab and Settings offer, in minutes; 0 is none.</summary>
    public static readonly IReadOnlyList<int> BrbMinuteChoices = [0, 2, 5, 10, 15];

    /// <summary>The accent colours offered, by their hex (stored as written).</summary>
    public static readonly IReadOnlyList<string> Colours = ["#FF375F", "#0A84FF", "#FF9F0A", "#30D158", "#BF5AF2"];

    /// <summary>Backed up but not synced: the shortcuts are this computer's keyboard's.</summary>
    static readonly HashSet<string> ThisMachine = [nameof(OnAirLowerThirdKey), nameof(OnAirBrbKey)];

    public override IReadOnlySet<string> MachineKeys => ThisMachine;

    /// <summary>The lower third's first line: a name. Empty until it's written.</summary>
    public string OnAirName
    {
        get => this.Text(nameof(this.OnAirName)) ?? "";
        set => this.Set(nameof(this.OnAirName), value);
    }

    /// <summary>The lower third's second line: a title, a handle or a topic. May be empty.</summary>
    public string OnAirTitle
    {
        get => this.Text(nameof(this.OnAirTitle)) ?? "";
        set => this.Set(nameof(this.OnAirTitle), value);
    }

    /// <summary>The lower third's side of the display.</summary>
    public OnAirSide OnAirSide
    {
        get => Enum.TryParse<OnAirSide>(this.Text(nameof(this.OnAirSide)), out var side) ? side : OnAirSide.Left;
        set => this.Set(nameof(this.OnAirSide), value.ToString());
    }

    /// <summary>The accent on both cards, a hex colour.</summary>
    public string OnAirColour
    {
        get => this.Text(nameof(this.OnAirColour)) is { Length: > 0 } c ? c : Colours[0];
        set => this.Set(nameof(this.OnAirColour), value);
    }

    /// <summary>What the be-right-back card says; empty is the card's own words.</summary>
    public string OnAirBrbMessage
    {
        get => this.Text(nameof(this.OnAirBrbMessage)) ?? "";
        set => this.Set(nameof(this.OnAirBrbMessage), value);
    }

    /// <summary>The be-right-back card's countdown, in minutes, from when it comes up; 0 is none.</summary>
    public int OnAirBrbMinutes
    {
        get => (int)Math.Clamp(this.Double(nameof(this.OnAirBrbMinutes), 5), 0, 120);
        set => this.Set(nameof(this.OnAirBrbMinutes), (double)value);
    }

    /// <summary>The shortcut that shows or hides the lower third; empty for none.</summary>
    public string OnAirLowerThirdKey
    {
        get => this.Text(nameof(this.OnAirLowerThirdKey)) ?? "";
        set => this.Set(nameof(this.OnAirLowerThirdKey), value);
    }

    /// <summary>The shortcut that shows or hides the be-right-back card; empty for none.</summary>
    public string OnAirBrbKey
    {
        get => this.Text(nameof(this.OnAirBrbKey)) ?? "";
        set => this.Set(nameof(this.OnAirBrbKey), value);
    }
}
