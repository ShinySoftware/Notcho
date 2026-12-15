using Notcho.Services;

namespace Notcho.Chips;

/// <summary>An automatic update waits while Keep Awake is on: a restart would let the computer sleep, and not turn it back on.</summary>
sealed class AwakeUpdateBlocker(KeepAwakeService awake, AwakeUpdateBlockerLocalized l) : IUpdateBlocker
{
    public string? Blocking => awake.IsActive ? l.KeepingAwake : null;
}
