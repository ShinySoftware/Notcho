namespace Notcho.Chips;

/// <summary>
/// Something going on that an automatic update would cut short: a phone on the Deck, a talk being given, a timer
/// counting down. With Settings ▸ General ▸ Install updates automatically on, a new release waits until every running
/// chip's blocker says nothing is, then installs and restarts. Updates installed by hand don't ask. Registered with
/// <see cref="ChipBuilder.UpdateBlocker{T}"/>.
/// </summary>
public interface IUpdateBlocker
{
    /// <summary>
    /// Why an automatic update has to wait now, as a short phrase fit to show ("A timer is running"); null when it
    /// needn't. Read on the main thread, about once a minute while an update is waiting.
    /// </summary>
    string? Blocking { get; }
}
