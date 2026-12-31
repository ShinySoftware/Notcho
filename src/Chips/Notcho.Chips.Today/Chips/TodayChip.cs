using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Today: the day in one place, from every chip that offers part of it (<see cref="ITodaySource"/>): the weather, what's wrong,
/// what's running, the day's events and the tasks due at their times, what's to do, tomorrow and a few headlines; and late
/// in the day its wrap-up (<see cref="TodayWrapUp"/>), from every chip that has something to say about the day behind
/// (<see cref="IDayRecapSource"/>). It refers to no chip: one that isn't there simply has nothing on it.
/// </summary>
public sealed class TodayChip : NotchoChip
{
    public override string Id => "today";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddTodayChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TodaySettings>();
        chip.SettingsPage<TodayPage>();
        chip.Tab((sp, host) => new TodayTab(sp.GetRequiredService<TodayService>(), sp.GetRequiredService<TodayWrapUp>(), host, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<TodayTabLocalized>(), sp.GetRequiredService<ILauncher>()), t =>
        {
            t.Id = TodayService.TabId;
            t.Symbol = "sun.horizon.fill";
            t.Name = sp => sp.GetRequiredService<TodayChipLocalized>().Today;
            t.Keywords = sp => sp.GetRequiredService<TodayChipLocalized>().Keywords;
            t.About = sp => sp.GetRequiredService<TodayChipLocalized>().About;
            t.Group = TabGroup.Now;
            t.GroupOrder = -1;
            // Where the day starts: its own row at the top of the list, above the favourites.
            t.AboveFavourites = true;
            t.RebuildOn<TodayService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOn<TodayWrapUp>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<TodaySettings>(nameof(TodaySettings.TodayWrapUpHour));
            t.OnOpen = sp => _ = sp.GetRequiredService<TodayService>().RefreshAsync();
        });
        // The Assistant reads the day and its wrap-up, as the sources offer them.
        chip.AiTools<TodayAiTools>();
    }
}
