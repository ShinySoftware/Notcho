using Notcho.Chips;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Every chip's quick tools (<see cref="IQuickToolSource"/>), and which the person put in the bar under every tab and on the
/// closed notch. It knows no chip: a tool shows where its id is picked, while its chip offers it.
/// </summary>
[Singleton]
public sealed class QuickToolsService
{
    readonly IReadOnlyList<IQuickToolSource> sources;
    readonly AppSettings settings;

    public QuickToolsService(IEnumerable<IQuickToolSource> sources, AppSettings settings)
    {
        this.sources = sources.OrderBy(s => s.Order).ToList();
        this.settings = settings;
        foreach (var source in this.sources)
            source.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        settings.Changed += (_, key) =>
        {
            if (key is nameof(AppSettings.QuickToolsBar) or nameof(AppSettings.QuickToolsNotch) or nameof(AppSettings.ClickToOpen))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>A tool came, went or was lit, or where they show changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Each source with what it has now, for Settings: sources with none left out.</summary>
    public IReadOnlyList<(IQuickToolSource Source, IReadOnlyList<QuickTool> Tools)> All
        => this.sources.Select(s => (s, s.Tools)).Where(x => x.Tools.Count > 0).ToList();

    /// <summary>The tools in the bar under every tab, in their sources' order.</summary>
    public IReadOnlyList<QuickTool> Bar => this.Picked(this.settings.QuickToolsBar);

    /// <summary>
    /// The tools on the closed notch, in their sources' order: only while it opens on a click, as hovering would open it
    /// before one could be pressed.
    /// </summary>
    public IReadOnlyList<QuickTool> Notch => this.settings.ClickToOpen ? this.Picked(this.settings.QuickToolsNotch) : [];

    public QuickToolPlace PlaceOf(string id)
        => (this.settings.QuickToolsBar.Contains(id) ? QuickToolPlace.Bar : QuickToolPlace.Off)
           | (this.settings.QuickToolsNotch.Contains(id) ? QuickToolPlace.Notch : QuickToolPlace.Off);

    public void SetPlace(string id, QuickToolPlace place)
    {
        this.settings.QuickToolsBar = With(this.settings.QuickToolsBar, id, place.HasFlag(QuickToolPlace.Bar));
        this.settings.QuickToolsNotch = With(this.settings.QuickToolsNotch, id, place.HasFlag(QuickToolPlace.Notch));
    }

    static IReadOnlyList<string> With(IReadOnlyList<string> ids, string id, bool on)
        => on ? ids.Append(id).Distinct().ToList() : ids.Where(i => i != id).ToList();

    IReadOnlyList<QuickTool> Picked(IReadOnlyList<string> ids)
        => ids.Count == 0 ? [] : this.sources.SelectMany(s => s.Tools).Where(t => ids.Contains(t.Id)).ToList();

    /// <summary>
    /// What the tools picked for a place look like now, so a bar or a notch is built again only when a button would look
    /// different (one lit, one gone).
    /// </summary>
    public static string KeyOf(IReadOnlyList<QuickTool> tools) => String.Join('|', tools.Select(t => $"{t.Id}:{t.IsOn}:{t.Symbol}:{t.Tint.ToArgbHex()}"));
}
