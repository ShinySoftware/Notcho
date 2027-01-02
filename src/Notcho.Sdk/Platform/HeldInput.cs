using Notcho.Deck;

namespace Notcho.Platform;

/// <summary>
/// Keys and buttons pressed through <see cref="IRemoteInput"/>, kept track of so that whatever is still held is let go
/// of in one go (<see cref="LetGo"/>): for another computer driving this one (the KVM's guest) and for the Assistant
/// driving the mouse and keyboard, neither of which may ever leave a key or a button down. Buttons carry their click
/// count (<see cref="ClickCounter"/>), so a second click soon enough in the same place is a double-click.
/// </summary>
/// <remarks>Not thread-safe: its owner calls it under its own lock, or from one thread.</remarks>
public sealed class HeldInput(IRemoteInput input, Func<long> milliseconds)
{
    readonly HashSet<string> keys = [];
    readonly HashSet<int> buttons = [];
    readonly ClickCounter clicks = new();

    /// <summary>The keys held now, by their DOM codes.</summary>
    public IReadOnlyCollection<string> Keys => this.keys;

    /// <summary>The buttons held now (0 left, 1 right, 2 middle, 3 back, 4 forward).</summary>
    public IReadOnlyCollection<int> Buttons => this.buttons;

    /// <summary>Anything is held now.</summary>
    public bool IsHolding => this.keys.Count > 0 || this.buttons.Count > 0;

    /// <summary>A key going down or up, kept track of.</summary>
    public void Press(InputKey key, bool down)
    {
        if (down)
            this.keys.Add(key.Code);
        else
            this.keys.Remove(key.Code);
        input.Press(key, down);
    }

    /// <summary>A button going down or up, with its click count, kept track of.</summary>
    public void Button(int which, bool down)
    {
        if (which is < 0 or > 4)
            return;
        if (down)
            this.buttons.Add(which);
        else
            this.buttons.Remove(which);
        var count = down ? this.clicks.Down(which, milliseconds()) : this.clicks.Up(which);
        input.Button(which, down, count);
    }

    /// <summary>The pointer moved this far: far enough, and the next click starts its count over.</summary>
    public void Moved(double dx, double dy) => this.clicks.Moved(dx, dy);

    /// <summary>Every key and button still held, let go of: keys first, so a modifier isn't left on a click's up.</summary>
    public void LetGo()
    {
        foreach (var key in this.keys.ToList().Select(InputKeys.Find).OfType<InputKey>())
            input.Press(key, false);
        foreach (var which in this.buttons.ToList())
            input.Button(which, false, this.clicks.Up(which));
        this.keys.Clear();
        this.buttons.Clear();
    }
}
