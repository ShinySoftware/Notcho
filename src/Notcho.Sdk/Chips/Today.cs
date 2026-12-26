using System.Diagnostics.CodeAnalysis;

namespace Notcho.Chips;

/// <summary>What something on the day is, which decides where Today puts it.</summary>
public enum TodayKind
{
    /// <summary>A calendar event: in the day's timeline, or at its top when it lasts all day.</summary>
    Event,

    /// <summary>A task that's due: in the timeline at its time, else in the list of what's to do; overdue ones there too.</summary>
    Task,

    /// <summary>Someone's birthday: at the top of the day.</summary>
    Birthday,

    /// <summary>Something running now (a timer counting down): along the top, while it runs.</summary>
    Running,

    /// <summary>Something wrong that wants seeing to (a site down): in red, first of all.</summary>
    Alert,

    /// <summary>Something to read: last, under the day.</summary>
    Headline,

    /// <summary>A figure that moved today (a stock well up or down): beside the day, over the headlines, with its <c>Figure</c>.</summary>
    Market
}

/// <summary>What a press on an entry's button does: join the meeting, check the task off.</summary>
/// <param name="Label">Said on the button, or as its hint when it's only a symbol.</param>
public sealed record TodayAction(string Label, string Symbol, Action Run);

/// <summary>
/// One thing on the day, from the chip it belongs to. Times are local. A click on it opens <see cref="Tab"/>, or
/// <see cref="Url"/> when there's one; <see cref="Action"/> is a button of its own beside it.
/// </summary>
/// <param name="Key">Unique among its source's entries and the same from one reading to the next, so Today can tell what changed.</param>
/// <param name="Day">The day it's on. An overdue task's is the day it was due.</param>
public sealed record TodayEntry(string Key, TodayKind Kind, string Title, DateOnly Day, string Symbol, Color Tint)
{
    /// <summary>When it starts; null for all day, or a task due on a day but at no time.</summary>
    public DateTime? Start { get; init; }

    /// <summary>When it ends, for an event or something running; null when it has no end.</summary>
    public DateTime? End { get; init; }

    /// <summary>A second line: where, who, from which paper.</summary>
    public string? Detail { get; init; }

    /// <summary>A short figure at its end, in its <see cref="Tint"/>: how far a market moved ("+3.2%").</summary>
    public string? Figure { get; init; }

    /// <summary>The tab a click opens.</summary>
    public string? Tab { get; init; }

    /// <summary>A page a click opens instead of the tab: a headline's story.</summary>
    public string? Url { get; init; }

    public TodayAction? Action { get; init; }

    /// <summary>Wants seeing to: overdue, down. Drawn in red.</summary>
    public bool Urgent { get; init; }
}

/// <summary>
/// A figure at the top of Today, beside the date: the weather now. Big <see cref="Value"/>, then <see cref="Title"/> and
/// <see cref="Detail"/> beside it.
/// </summary>
public sealed record TodayGlance(string Key, string Symbol, Color Tint, string Value, string Title)
{
    public string? Detail { get; init; }

    /// <summary>The tab a click opens.</summary>
    public string? Tab { get; init; }
}

/// <summary>
/// What a chip has for Today: its events, tasks, birthdays and so on for today and tomorrow, and any figures for the top.
/// A chip registers one with <c>chip.Today&lt;T&gt;()</c> and never refers to Today itself, so it runs the same without it;
/// Today reads every source and lays them out together, knowing none of them.
/// </summary>
public interface ITodaySource
{
    /// <summary>Lower case, unique, never renamed: the chip's id.</summary>
    string Id { get; }

    /// <summary>Where its figures come along the top, and its entries among others at the same time: lower first.</summary>
    int Order => 100;

    /// <summary>Whether it has anything to say here: the head can do it and the system allows it.</summary>
    bool IsAvailable => true;

    /// <summary>What it says changed. Raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>
    /// Its entries for <paramref name="today"/> and the day after, overdue tasks, what's running and what's wrong. Called on the
    /// main thread, often: it answers from what it has, never waiting.
    /// </summary>
    IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now);

    /// <summary>Its figures for the top, if any.</summary>
    IEnumerable<TodayGlance> Glances(DateTime now) => [];

    /// <summary>Fetches what's gone stale: asked as Today opens, and every minute while it shows.</summary>
    Task RefreshAsync(CancellationToken ct) => Task.CompletedTask;
}

public static class TodayChipBuilderExtensions
{
    /// <summary>What this chip has for the day, shown on Today (see <see cref="ITodaySource"/>).</summary>
    public static ChipBuilder Today<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, ITodaySource
    {
        chip.Services.AddSingleton<ITodaySource, T>();
        return chip;
    }
}
