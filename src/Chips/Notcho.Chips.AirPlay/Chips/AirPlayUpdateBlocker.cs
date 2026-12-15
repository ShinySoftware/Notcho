using Notcho.Services;

namespace Notcho.Chips;

/// <summary>An automatic update waits while a device is mirroring over AirPlay: a restart would cut it off.</summary>
sealed class AirPlayUpdateBlocker(AirPlayService airPlay, AirPlayUpdateBlockerLocalized l) : IUpdateBlocker
{
    public string? Blocking => airPlay.Devices.Count > 0 ? l.DeviceConnected : null;
}
