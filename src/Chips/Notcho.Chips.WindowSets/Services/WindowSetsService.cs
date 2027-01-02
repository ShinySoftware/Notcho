using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Saved sets of windows: what's open saved by a name, and opened again, each window put back where it was, its app opened
/// first where it isn't running, and its windows waited for a few seconds. Through the head's <see cref="IAppWindows"/>, so it
/// needs what Snap needs (Accessibility on a Mac); none without one (under Wayland).
/// </summary>
[Singleton]
public sealed class WindowSetsService
{
    /// <summary>How long an app opened for a set is waited for, and how often its windows are looked for meanwhile.</summary>
    static readonly TimeSpan LaunchWait = TimeSpan.FromSeconds(10);
    static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(500);

    readonly WindowSetsSettings settings;
    readonly IAppWindows? windows;
    readonly JoinedWindows joined;
    readonly TimeProvider time;
    readonly ILogger<WindowSetsService> logger;
    bool opening;

    public WindowSetsService(WindowSetsSettings settings, IEnumerable<IAppWindows> windows, JoinedWindows joined, ILogger<WindowSetsService> logger, TimeProvider? time = null)
    {
        this.settings = settings;
        this.joined = joined;
        this.windows = windows.FirstOrDefault();
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
        settings.Changed += (_, key) =>
        {
            if (key == nameof(WindowSetsSettings.WindowSets))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>The head can move other apps' windows.</summary>
    public bool IsSupported => this.windows != null;

    /// <summary>The system lets Notcho move them now.</summary>
    public bool IsTrusted => this.windows?.IsTrusted == true;

    public void RequestTrust() => this.windows?.RequestTrust();

    /// <summary>The sets saved, in their order.</summary>
    public IReadOnlyList<WindowSet> Sets => this.settings.WindowSets.Select(WindowSetRules.Read).OfType<WindowSet>().ToList();

    /// <summary>The sets changed. Any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>A set is being opened now.</summary>
    public bool IsOpening => this.opening;

    void Keep(IReadOnlyList<WindowSet> sets) => this.settings.WindowSets = sets.Take(WindowSetRules.MostSets).Select(WindowSetRules.Write).ToList();

    /// <summary>Saves what's open as a new set, by <paramref name="name"/>; the windows saved, none when nothing could be read.</summary>
    public int Save(string name)
    {
        if (this.windows == null || !this.windows.IsTrusted)
            return 0;
        var open = this.windows.Windows();
        if (open.Count == 0)
            return 0;
        var sets = this.Sets;
        var clean = WindowSetRules.CleanName(name, sets) ?? name;
        var set = WindowSetRules.Capture(clean, open, this.joined.GroupOf);
        this.Keep([.. sets, set]);
        Usage.Action("windowsets.save", ("windows", set.Windows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return set.Windows.Count;
    }

    /// <summary>Saves what's open over a set, keeping its name and place.</summary>
    public void Replace(string name)
    {
        if (this.windows == null || !this.windows.IsTrusted)
            return;
        var open = this.windows.Windows();
        if (open.Count == 0)
            return;
        this.Keep(this.Sets.Select(s => s.Name == name ? WindowSetRules.Capture(name, open, this.joined.GroupOf) : s).ToList());
        Usage.Action("windowsets.replace");
    }

    public void Rename(string name, string typed)
    {
        var sets = this.Sets;
        if (WindowSetRules.CleanName(typed, sets, name) is not { } clean || clean == name)
            return;
        this.Keep(sets.Select(s => s.Name == name ? s with { Name = clean } : s).ToList());
    }

    public void Delete(string name)
    {
        this.Keep(this.Sets.Where(s => s.Name != name).ToList());
        Usage.Action("windowsets.delete");
    }

    /// <summary>
    /// Opens a set: every window of it that's open goes where it was, then the apps it needs are opened and their windows put
    /// in place as they come, for a few seconds. On the main thread (the head moves windows there).
    /// </summary>
    public async Task OpenAsync(string name, string from, CancellationToken cancellationToken = default)
    {
        if (this.windows is not { IsTrusted: true } windows || this.opening || this.Sets.FirstOrDefault(s => s.Name == name) is not { } set)
            return;
        this.opening = true;
        try
        {
            var plan = WindowSetRules.Plan(set, windows.Windows());
            var placed = new List<(SnapWindow Window, int Joined)>();
            foreach (var (window, frame, joined) in plan.Moves)
                placed.Add((windows.Move(window, frame) is { } at ? window with { Frame = at } : window, joined));
            if (plan.Launch.Count > 0)
            {
                foreach (var app in plan.Launch)
                {
                    var problem = await windows.LaunchAsync(app, cancellationToken);
                    if (problem != null)
                        this.logger.LogInformation("A window set's app couldn't be opened: {Problem}", problem);
                }
                await this.PlaceLateAsync(new WindowSet(set.Name, plan.Missing), windows, placed, cancellationToken);
            }
            // The windows that were joined are joined again, as they've been put back where they were.
            foreach (var group in placed.Where(p => p.Joined >= 0).GroupBy(p => p.Joined))
                this.joined.JoinAsTheyAre(group.Select(p => p.Window).ToList());
            Usage.Action("windowsets.open", ("from", from), ("windows", set.Windows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("opened", plan.Launch.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        finally
        {
            this.opening = false;
        }
    }

    /// <summary>The windows of apps just opened, put in place as they appear, until they all have or the wait is over.</summary>
    async Task PlaceLateAsync(WindowSet waiting, IAppWindows windows, List<(SnapWindow Window, int Joined)> placed, CancellationToken cancellationToken)
    {
        var until = this.time.GetUtcNow() + LaunchWait;
        var left = waiting;
        while (left.Windows.Count > 0 && this.time.GetUtcNow() < until && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(LookEvery, this.time, cancellationToken);
            var plan = WindowSetRules.Plan(left, windows.Windows());
            foreach (var (window, frame, joined) in plan.Moves)
                placed.Add((windows.Move(window, frame) is { } at ? window with { Frame = at } : window, joined));
            left = new WindowSet(left.Name, plan.Missing);
        }
    }
}
