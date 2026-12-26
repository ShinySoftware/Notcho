using Notcho.Chips;

namespace Notcho.Core.Tests;

/// <summary>Tabs shown as parts of another (Units of Calculator): the families, and favourites saved before a tab became a part.</summary>
public class TabPartsTests
{
    static readonly IReadOnlyList<NotchTabInfo> Tabs =
    [
        new("Calculator", "plus.forwardslash.minus", "Calculator", TabGroup.Tools, 0),
        new("Currency", "dollarsign", "Currency", TabGroup.Tools, 2, PartOf: "Calculator"),
        new("Units", "ruler", "Units", TabGroup.Tools, 1, PartOf: "Calculator"),
        new("Timer", "timer", "Timer", TabGroup.Now, 4),
        new("Notes", "note", "Notes", TabGroup.Files, 1)
    ];

    [Fact]
    public void A_familys_host_comes_first_then_its_parts_in_their_order()
    {
        Assert.Equal(["Calculator", "Units", "Currency"], NotchTabInfo.Family("Calculator", Tabs).Select(t => t.Id));
        Assert.Equal(["Calculator", "Units", "Currency"], NotchTabInfo.Family("Currency", Tabs).Select(t => t.Id));
    }

    [Fact]
    public void A_tab_without_parts_is_a_family_of_one()
        => Assert.Equal(["Timer"], NotchTabInfo.Family("Timer", Tabs).Select(t => t.Id));

    [Fact]
    public void A_part_leads_to_its_host()
    {
        Assert.Equal("Calculator", Tabs.First(t => t.Id == "Units").Lead);
        Assert.Equal("Timer", Tabs.First(t => t.Id == "Timer").Lead);
    }

    [Fact]
    public void Favourites_of_parts_become_their_host_once_in_place()
        => Assert.Equal(["Notes", "Calculator", "Timer"], NotchTabInfo.Leads(["Notes", "Units", "Timer", "Currency", "Calculator"], Tabs));

    [Fact]
    public void A_favourite_of_a_tab_that_isnt_here_is_kept()
        => Assert.Equal(["Gone", "Calculator"], NotchTabInfo.Leads(["Gone", "Units"], Tabs));
}
