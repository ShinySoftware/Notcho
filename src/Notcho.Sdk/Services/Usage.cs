using System.Diagnostics;

namespace Notcho.Services;

/// <summary>
/// What Notcho is used for, said through .NET's own <see cref="ActivitySource"/> so no feature knows where it goes: a screen
/// shown (a tab, a Settings page), something done (a Deck key, a global key, a Get started step) and how long the slower
/// work takes (<see cref="Time"/>). The feedback library listens, and sends it to Glint while Settings ▸ Feedback ▸ Share
/// usage data is on; with nobody listening, or the switch off, every call is next to free and nothing is made but a
/// breadcrumb (<see cref="Breadcrumbs"/>), kept for the next error or crash report.
/// </summary>
/// <remarks>
/// Names are ids, never words a person reads or what they worked on: a tab's id, a page's id, a Deck action's id, a key's
/// owner, a step's id. Never a file, a message, a contact, a title or anything typed.
/// </remarks>
public static class Usage
{
    /// <summary>The source's name, which the listener asks for.</summary>
    public const string SourceName = "Notcho";

    /// <summary>The tag that makes an activity a screen or an action for Glint, rather than a span.</summary>
    const string KindTag = "glint.usage";

    /// <summary>Notcho's one source: every feature's screens, actions and timings.</summary>
    public static readonly ActivitySource Source = new(SourceName);

    /// <summary>A screen was shown: <c>tab/&lt;tab id&gt;</c>, <c>settings/&lt;page id&gt;</c>, <c>setup/&lt;goal&gt;</c>.</summary>
    public static void Screen(string name, params ReadOnlySpan<(string Key, string? Value)> properties)
        => Mark("screen", name, properties);

    /// <summary>Something was done: <c>deck/&lt;action id&gt;</c>, <c>key/&lt;owner&gt;</c>, <c>guide/&lt;step id&gt;</c>.</summary>
    public static void Action(string name, params ReadOnlySpan<(string Key, string? Value)> properties)
        => Mark("action", name, properties);

    /// <summary>
    /// Times some work, until the activity is disposed: <c>using var _ = Usage.Time("sync.push");</c>. Null when nobody is
    /// listening. Tag it with counts and kinds, and <see cref="Activity.SetStatus"/> an error with its type, never its message.
    /// </summary>
    public static Activity? Time(string name) => Source.StartActivity(name);

    static void Mark(string kind, string name, ReadOnlySpan<(string Key, string? Value)> properties)
    {
        using var activity = Source.HasListeners() ? Source.StartActivity(name) : null;
        if (activity == null)
        {
            // Not shared (usage data off): still on the trail sent with an error, as Glint puts a shared one there itself.
            Breadcrumbs.Add(kind == "screen" ? CrumbKind.Navigation : CrumbKind.Action, kind, name, properties);
            return;
        }
        activity.SetTag(KindTag, kind);
        foreach (var (key, value) in properties)
            activity.SetTag(key, value);
    }
}
