using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Joined windows over a pretend desktop: a drag joins, the others follow, and minimising takes the set.</summary>
public sealed class JoinedWindowsTests
{
    sealed class Desktop : IAppWindows
    {
        public readonly List<SnapWindow> Shown = [];
        public readonly HashSet<string> Minimized = [];
        public bool IsTrusted => true;
        public void RequestTrust() { }
        public IReadOnlyList<SnapWindow> Windows() => this.Shown.Where(w => !this.Minimized.Contains(w.Id)).ToList();

        public Rect? Move(SnapWindow window, Rect frame)
        {
            var at = this.Shown.FindIndex(w => w.Id == window.Id);
            this.Shown[at] = this.Shown[at] with { Frame = frame };
            return frame;
        }

        public bool IsMinimized(SnapWindow window) => this.Minimized.Contains(window.Id);

        public bool SetMinimized(SnapWindow window, bool minimized)
        {
            if (minimized)
                this.Minimized.Add(window.Id);
            else
                this.Minimized.Remove(window.Id);
            return true;
        }

        public Point Pointer { get; set; }
        public bool IsButtonDown { get; set; }
        public Task<string?> LaunchAsync(string appPath, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public void Put(string id, Rect frame) => this.Move(this.Shown.First(w => w.Id == id), frame);

        public Rect Frame(string id) => this.Shown.First(w => w.Id == id).Frame;
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }

    static WindowSetsSettings Settings(bool join)
    {
        var settings = new WindowSetsSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.WindowSetsJoin = join;
        return settings;
    }

    static SnapWindow W(string id, string app, Rect frame) => new(id, app, frame);

    [Fact]
    public void ADragLetGoOverAnothersTitleJoinsThem()
    {
        var clock = TestClock.Fixed();
        var desktop = new Desktop();
        desktop.Shown.Add(W("a", "Mail", new Rect(100, 100, 400, 300)));
        desktop.Shown.Add(W("b", "Notes", new Rect(600, 100, 600, 700)));
        var joined = new JoinedWindows(Settings(true), [desktop], new Inline(), clock);
        joined.Look();
        desktop.IsButtonDown = true;
        desktop.Put("a", new Rect(650, 110, 400, 300));
        desktop.Pointer = new Point(700, 120);
        joined.Look();
        clock.Advance(TimeSpan.FromSeconds(1));
        joined.Look();
        desktop.IsButtonDown = false;
        joined.Look();
        Assert.Equal(0, joined.GroupOf("a"));
        Assert.Equal(0, joined.GroupOf("b"));
        // The two share the room b had, side by side, b first.
        Assert.Equal(new Rect(600, 100, 300, 700), desktop.Frame("b"));
        Assert.Equal(new Rect(900, 100, 300, 700), desktop.Frame("a"));
    }

    [Fact]
    public void LetGoTooSoonNothingJoins()
    {
        var clock = TestClock.Fixed();
        var desktop = new Desktop();
        desktop.Shown.Add(W("a", "Mail", new Rect(100, 100, 400, 300)));
        desktop.Shown.Add(W("b", "Notes", new Rect(600, 100, 600, 700)));
        var joined = new JoinedWindows(Settings(true), [desktop], new Inline(), clock);
        joined.Look();
        desktop.IsButtonDown = true;
        desktop.Put("a", new Rect(650, 110, 400, 300));
        desktop.Pointer = new Point(700, 120);
        joined.Look();
        desktop.IsButtonDown = false;
        joined.Look();
        Assert.Equal(-1, joined.GroupOf("a"));
    }

    [Fact]
    public void TheOthersFollowAndMinimiseWithIt()
    {
        var desktop = new Desktop();
        desktop.Shown.Add(W("a", "Mail", new Rect(0, 0, 600, 800)));
        desktop.Shown.Add(W("b", "Notes", new Rect(600, 0, 600, 800)));
        var joined = new JoinedWindows(Settings(false), [desktop], new Inline(), TestClock.Fixed());
        joined.JoinAsTheyAre(desktop.Windows());
        desktop.Put("a", new Rect(0, 0, 700, 800));
        joined.Look();
        Assert.Equal(new Rect(700, 0, 500, 800), desktop.Frame("b"));

        desktop.Minimized.Add("a");
        joined.Look();
        Assert.Contains("b", desktop.Minimized);
        // One brought back brings the other.
        desktop.Minimized.Remove("b");
        joined.Look();
        Assert.Empty(desktop.Minimized);
        Assert.Equal(0, joined.GroupOf("a"));
    }
}
