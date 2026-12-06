namespace Notcho.Views;

/// <summary>
/// Where a winged view (PeekView.Lay) draws its black: how far in from each side of the window
/// it starts, and the window's whole width.
/// </summary>
public readonly record struct Wings(double LeftInset, double RightInset, double Width);
