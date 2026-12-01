using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>The battery, from GetSystemPowerStatus (what the taskbar's battery reads).</summary>
[Singleton]
sealed partial class WindowsBattery : IBatteryReader
{
    const byte NoBattery = 128;
    const byte Unknown = 255;
    const byte ChargingFlag = 8;

    [StructLayout(LayoutKind.Sequential)]
    struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

    public BatteryReading? Read()
    {
        if (!GetSystemPowerStatus(out var status))
            return null;
        if (status.BatteryFlag == Unknown || (status.BatteryFlag & NoBattery) != 0 || status.BatteryLifePercent == Unknown)
            return null;

        return new BatteryReading(status.BatteryLifePercent, (status.BatteryFlag & ChargingFlag) != 0, status.ACLineStatus == 1);
    }
}
