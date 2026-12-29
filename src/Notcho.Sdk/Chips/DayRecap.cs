using System.Diagnostics.CodeAnalysis;

namespace Notcho.Chips;

/// <summary>Where something gathered for the end of the day goes in Today's wrap-up.</summary>
public enum DayRecapKind
{
    /// <summary>Something finished on the day: a task checked off.</summary>
    Done,

    /// <summary>A meeting held on the day: a calendar event, or one whose minutes were recorded, with what was said.</summary>
    Meeting,

    /// <summary>Something still to do that was due on the day or before it: offered to be moved on to tomorrow.</summary>
    Open
}

/// <summary>
/// One thing from the day, from the chip it belongs to, for the wrap-up Today writes at the end of it. Kept in memory for
/// that day only: what's in it (a task's words, a meeting's name, its summary) is never stored, synced or sent as usage.
/// </summary>
/// <param name="Key">Unique among its source's items: what its source is handed back to move it (<see cref="IDayRecapSource.Move"/>).</param>
public sealed record DayRecapItem(string Key, DayRecapKind Kind, string Title)
{
    /// <summary>When on the day it happened, was done or is due, local time; null for no time.</summary>
    public DateTime? At { get; init; }

    /// <summary>What there is to say about it besides its name: a meeting's summary from its minutes.</summary>
    public string? Detail { get; init; }

    /// <summary>Due on a day before this one, for something still open.</summary>
    public bool Overdue { get; init; }

    /// <summary>Its source can move it to another day (<see cref="IDayRecapSource.Move"/>): only something still open.</summary>
    public bool CanMove { get; init; }
}

/// <summary>
/// What a chip has to say about a day once it's over: what got done, the meetings, what's still open. A chip registers one
/// with <c>chip.DayRecap&lt;T&gt;()</c> and never refers to Today, which gathers every source as the person asks for the
/// day's wrap-up, knowing none of them.
/// </summary>
/// <remarks>
/// An interface of its own rather than more members on <see cref="ITodaySource"/>: the wrap-up is asked for once, on a
/// press, and may have to look further than a source keeps for the day ahead (the calendar's events already over), so it's
/// asynchronous where <see cref="ITodaySource.Entries"/> must answer at once; and a chip with nothing for the day ahead
/// (Meeting minutes) has something for the day behind, without having to pretend to be a part of Today.
/// </remarks>
public interface IDayRecapSource
{
    /// <summary>Lower case, unique, never renamed: the chip's id.</summary>
    string Id { get; }

    /// <summary>Where its items come among others of their kind at the same time: lower first.</summary>
    int Order => 100;

    /// <summary>Whether it has anything to say here: the head can do it and the system allows it.</summary>
    bool IsAvailable => true;

    /// <summary>Its items for <paramref name="day"/>, as things stand at <paramref name="now"/>. Called on the main thread.</summary>
    Task<IReadOnlyList<DayRecapItem>> RecapAsync(DateOnly day, DateTime now, CancellationToken ct);

    /// <summary>
    /// Moves its items by their keys to <paramref name="day"/>: what's still open, on to tomorrow. Through the chip's own
    /// service, so whatever rules it keeps (stamping a change for Settings sync) still hold. Does nothing by default.
    /// </summary>
    void Move(IReadOnlyList<string> keys, DateOnly day) { }
}

public static class DayRecapChipBuilderExtensions
{
    /// <summary>What this chip has to say about a day once it's over, for Today's wrap-up (see <see cref="IDayRecapSource"/>).</summary>
    public static ChipBuilder DayRecap<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, IDayRecapSource
    {
        chip.Services.AddSingleton<IDayRecapSource, T>();
        return chip;
    }
}
