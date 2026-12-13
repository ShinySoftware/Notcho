using System.Runtime.CompilerServices;

namespace Notcho.Views;

/// <summary>
/// A tab with a height of its own (the Teleprompter's, see <c>TabOptions.ResizeBy</c>) hearing the panel's edge being
/// dragged: how much taller or shorter than its own size the panel is now, as it moves, so its content follows the
/// edge rather than waiting for the drag to end and the tab to be built again at its new size.
/// </summary>
/// <remarks>Registered against the tab's root view, the one the panel shows, as <see cref="GrowingList"/> is.</remarks>
public static class SizedTab
{
    static readonly ConditionalWeakTable<View, Action<double>> tabs = new();

    /// <summary>
    /// Tells the panel to call <paramref name="resized"/> with how much taller (positive) or shorter (negative) than its
    /// own size the tab has been dragged; nought puts it back.
    /// </summary>
    public static void Attach(View tab, Action<double> resized) => tabs.AddOrUpdate(tab, resized);

    /// <summary>The tab's handler for its height being dragged, if it has one.</summary>
    public static Action<double>? Of(View? tab) => tab != null && tabs.TryGetValue(tab, out var resized) ? resized : null;
}
