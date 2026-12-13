using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Each layout's name, as the tab's tooltips, Settings and the deck's keys show it, in one place so they agree. Never made:
/// it's a class rather than a static one only because its strings are looked up by it.
/// </summary>
sealed class SnapNames
{
    SnapNames()
    {
    }

    public static string Of(SnapLayout layout, SnapNamesLocalized l) => layout switch
    {
        SnapLayout.LeftHalf => l.LeftHalf,
        SnapLayout.RightHalf => l.RightHalf,
        SnapLayout.TopHalf => l.TopHalf,
        SnapLayout.BottomHalf => l.BottomHalf,
        SnapLayout.TopLeft => l.TopLeft,
        SnapLayout.TopRight => l.TopRight,
        SnapLayout.BottomLeft => l.BottomLeft,
        SnapLayout.BottomRight => l.BottomRight,
        SnapLayout.LeftThird => l.LeftThird,
        SnapLayout.CentreThird => l.CentreThird,
        SnapLayout.RightThird => l.RightThird,
        SnapLayout.LeftTwoThirds => l.LeftTwoThirds,
        SnapLayout.RightTwoThirds => l.RightTwoThirds,
        SnapLayout.Maximise => l.Maximise,
        SnapLayout.AlmostMaximise => l.AlmostMaximise,
        SnapLayout.Centre => l.Centre,
        SnapLayout.Restore => l.Restore,
        SnapLayout.NextDisplay => l.NextDisplay,
        _ => l.PreviousDisplay
    };
}
