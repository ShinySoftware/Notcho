using Notcho.Platform;

namespace Notcho.Views;

/// <summary>
/// Moves views by <see cref="SideMotion"/>'s rules, only while they move: the rows of a tab or a shelf dripping in one after
/// another. Nothing moves where the system asks for less motion (<see cref="IPlatformUi.PrefersReducedMotion"/>).
/// </summary>
public static class MotionKit
{
    const string DripName = "notcho.drip";

    /// <summary>A view's rows: its own children when it's a layout, else those of the layout its scroller holds; the first few.</summary>
    public static IReadOnlyList<View> Rows(View? view)
    {
        var layout = view switch
        {
            Layout own => own,
            ScrollView { Content: Layout inside } => inside,
            ContentView { Content: Layout inside } => inside,
            _ => null
        };
        return layout?.Children.OfType<View>().Take(SideMotion.MostRowsStaggered + 4).ToList() ?? [];
    }

    /// <summary>Drips <paramref name="view"/>'s rows in from a little above their places, one after another.</summary>
    public static void Drip(View view)
    {
        if (Ui.Platform.PrefersReducedMotion)
            return;
        var rows = Rows(view);
        if (rows.Count == 0)
            return;
        void Set(double t)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var row = SideMotion.Row(t, i);
                rows[i].Opacity = row.Opacity;
                rows[i].TranslationY = -row.Offset;
            }
        }
        view.AbortAnimation(DripName);
        Set(0);
        new Animation(Set, 0, 1).Commit(view, DripName, 16, (uint)SideMotion.Rows.TotalMilliseconds, Easing.Linear, (_, _) => Set(1));
    }
}
