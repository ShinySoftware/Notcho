namespace Notcho.Pixels;

/// <summary>
/// Something a character does for a while. It walks to the act's spot first (somewhere along its stretch, when the act
/// has none), then plays the act's frames there until its time is up and it picks again.
/// </summary>
sealed record Act(string Name, Sprite[] Frames)
{
    /// <summary>How likely it's picked, by the hour of the day (0 to 24): sleeping at night, reading by day.</summary>
    public Func<double, double> Weight { get; init; } = _ => 1;

    public double MinSeconds { get; init; } = 4;

    public double MaxSeconds { get; init; } = 10;

    /// <summary>Where it's done, across the scene; null to wander somewhere along the character's stretch.</summary>
    public Func<double>? Spot { get; init; }

    /// <summary>Frames a second.</summary>
    public double Fps { get; init; } = 2;

    /// <summary>What shows over the character's head while doing it: a Z asleep, a note dancing.</summary>
    public Sprite? Bubble { get; init; }

    /// <summary>Which way it faces doing it; null for the way it walked there.</summary>
    public bool? FacesLeft { get; init; }

    /// <summary>Pixels above the character's ground: a cat on the window sill, someone lying on a bed.</summary>
    public int Lift { get; init; }

    /// <summary>Out of sight while doing it: asleep in the tent.</summary>
    public bool Hidden { get; init; }

    /// <summary>Bobs up and down on every other frame: dancing.</summary>
    public bool Bounces { get; init; }

    /// <summary>
    /// Anything drawn with it after the character, given the canvas, the character's frame's top left and the scene's
    /// time: a fishing rod and line.
    /// </summary>
    public Action<PixelCanvas, int, int, double>? Extra { get; init; }
}

/// <summary>A character: where it is, what it's doing, and the acts it picks from.</summary>
sealed class Actor(string name, Sprite[] walk, double speed, int ground)
{
    public string Name { get; } = name;

    public Sprite[] Walk { get; } = walk;

    /// <summary>Pixels a second walking; twice that running after something.</summary>
    public double Speed { get; } = speed;

    /// <summary>The row its feet are on.</summary>
    public int Ground { get; set; } = ground;

    /// <summary>The middle of it, across the scene.</summary>
    public double X { get; set; }

    /// <summary>The stretch it keeps to, laid out with the scene.</summary>
    public double MinX { get; set; }

    public double MaxX { get; set; }

    public bool FacesLeft { get; set; }

    public IReadOnlyList<Act> Acts { get; set; } = [];

    public Act? Doing { get; set; }

    /// <summary>Where it's walking to, or null once there.</summary>
    public double? Target { get; set; }

    /// <summary>Seconds left of what it's doing, counted once it's there.</summary>
    public double TimeLeft { get; set; }

    /// <summary>Seconds left of a hop, from being clicked.</summary>
    public double Hop { get; set; }

    public Sprite? Bubble { get; set; }

    public double BubbleLeft { get; set; }

    /// <summary>What it's saying, or null.</summary>
    public Speech? Speech { get; set; }

    /// <summary>Someone who could tell you something, rather than an animal.</summary>
    public bool IsPerson => this.Name is "person" or "walker" or "neighbour" or "camper" or "skeleton" or "chip"
        or "captain" or "helm" or "science" or "hero" or "rival" or "sage" or "pilot";

    public bool IsAsleep => !this.IsMoving && this.Doing?.Bubble == Sprites.Sleepy;

    /// <summary>Something it's running after, where it is now, or null once it's gone (the cat after a mouse).</summary>
    public Func<double?>? Chasing { get; set; }

    public bool IsMoving => this.Target != null || this.Chasing != null;

    public bool IsHidden => !this.IsMoving && this.Doing?.Hidden == true;

    /// <summary>Its frame now, <paramref name="time"/> seconds into the scene.</summary>
    public Sprite Frame(double time)
    {
        if (this.IsMoving || this.Doing == null)
            return this.Walk[(int)(time * (this.Chasing != null ? 8 : 4)) % this.Walk.Length];
        return this.Doing.Frames[(int)(time * this.Doing.Fps) % this.Doing.Frames.Length];
    }
}

/// <summary>
/// Something passing through, not a character: a bird across the sky, a bus, a fish leaping. It moves on its own line
/// (falling, when it has gravity) and is gone once it's off the scene or its time is up.
/// </summary>
sealed class Visitor(string kind, params Sprite[] frames)
{
    /// <summary>What it is ("bus", "mouse"), to count how many are about.</summary>
    public string Kind { get; } = kind;

    public Sprite[] Frames { get; } = frames;

    public double X { get; set; }

    public double Y { get; set; }

    public double Vx { get; set; }

    public double Vy { get; set; }

    /// <summary>Pixels a second, every second, downwards.</summary>
    public double Gravity { get; set; }

    public double Fps { get; set; } = 4;

    public double Life { get; set; } = double.MaxValue;

    public double Age { get; set; }

    public bool FacesLeft { get; set; }

    /// <summary>Drawn after the night has fallen over the scene, so it shines: fireflies.</summary>
    public bool Shines { get; set; }

    /// <summary>Drawn in front of the characters: a bus on the road before the pavement.</summary>
    public bool InFront { get; set; }

    /// <summary>Drawn its own way rather than as frames (a bus, rain), at its place.</summary>
    public Action<PixelCanvas, Visitor, double>? Paint { get; set; }

    public bool IsGone(int width) => this.Age > this.Life || this.X < -40 || this.X > width + 40 || this.Y > PixelScene.Height + 10 || this.Y < -30;
}

/// <summary>
/// One of the scenes: its backdrop, its characters and what passes through, run by the clock. A scene is as wide as
/// the room it's given and always <see cref="Height"/> pixels high; it lays its things out again for a new width.
/// Nothing here knows about MAUI: a frame is drawn into a <see cref="PixelCanvas"/>, and tests can run a scene for hours
/// in a moment.
/// </summary>
abstract class PixelScene
{
    public const int Height = 56;

    /// <summary>The narrowest a scene is laid out: anything narrower is cut off on the right.</summary>
    public const int MinWidth = 144;

    const double HopSeconds = 0.5;

    /// <summary>Seconds before the first of them says something, and between one saying something and the next.</summary>
    const double FirstWordsAfter = 6;
    const double MinQuiet = 45;
    const double MaxQuiet = 140;
    /// <summary>What happened is still worth mentioning this long after, once the scene is seen again.</summary>
    static readonly TimeSpan NewsKeeps = TimeSpan.FromMinutes(2);
    /// <summary>The last few things said, which aren't said again yet.</summary>
    const int Remembered = 6;

    readonly List<Visitor> visitors = [];

    readonly Queue<(PixelNews News, DateTime At)> news = [];
    readonly Queue<string> said = [];
    double quiet = FirstWordsAfter;

    protected PixelScene(int seed) => this.Rng = new Random(seed);

    /// <summary>What the characters say; null and they keep quiet.</summary>
    public IPixelTalk? Talk { get; set; }

    protected Random Rng { get; }

    /// <summary>Seconds the scene has run.</summary>
    protected double Time { get; private set; }

    /// <summary>The hour on the clock, 0 to 24, with the minutes.</summary>
    protected double Hour { get; private set; } = 12;

    public int Width { get; private set; }

    /// <summary>Frames the scene has been moved on by, and drawn: to tell a stalled timer from a view that isn't redrawn.</summary>
    public int Updates { get; private set; }

    public int Renders { get; private set; }

    public List<Actor> Actors { get; } = [];

    public IReadOnlyList<Visitor> Visitors => this.visitors;

    /// <summary>Which theme this is.</summary>
    public abstract PixelTheme Theme { get; }

    /// <summary>Lays the scene out across a new width, keeping its characters on their stretches.</summary>
    public void Resize(int width)
    {
        width = Math.Max(MinWidth, width);
        if (width == this.Width)
            return;
        this.Width = width;
        this.Layout();
        foreach (var actor in this.Actors)
        {
            actor.X = Math.Clamp(actor.X == 0 ? this.Between(actor.MinX, actor.MaxX) : actor.X, actor.MinX, actor.MaxX);
            actor.Target = null;
            actor.Doing = null;
            actor.TimeLeft = 0;
        }
    }

    /// <summary>Puts the scene's things where they go across <see cref="Width"/>, and each character's stretch.</summary>
    protected abstract void Layout();

    /// <summary>Moves the scene on by <paramref name="seconds"/>, with the clock at <paramref name="now"/>.</summary>
    public void Update(double seconds, DateTime now)
    {
        if (this.Width == 0)
            this.Resize(MinWidth);
        this.Updates++;
        this.Hour = now.Hour + now.Minute / 60d + now.Second / 3600d;
        this.Time += seconds;
        foreach (var actor in this.Actors)
            this.Step(actor, seconds);
        this.Speak(seconds, now);
        this.Happen(seconds);
        foreach (var visitor in this.visitors)
        {
            visitor.Age += seconds;
            visitor.Vy += visitor.Gravity * seconds;
            visitor.X += visitor.Vx * seconds;
            visitor.Y += visitor.Vy * seconds;
        }
        this.visitors.RemoveAll(v => v.IsGone(this.Width));
    }

    void Step(Actor actor, double seconds)
    {
        actor.Hop = Math.Max(0, actor.Hop - seconds);
        actor.BubbleLeft -= seconds;
        if (actor.BubbleLeft <= 0)
            actor.Bubble = null;

        if (actor.Chasing != null)
        {
            var quarry = actor.Chasing();
            if (quarry is double at)
            {
                Walk(actor, Math.Clamp(at, actor.MinX, actor.MaxX), actor.Speed * 2.2, seconds);
                return;
            }
            actor.Chasing = null;
            actor.Doing = null;
            actor.TimeLeft = 0;
        }

        if (actor.Target is double target)
        {
            if (Walk(actor, target, actor.Speed, seconds))
            {
                actor.Target = null;
                if (actor.Doing?.FacesLeft is bool left)
                    actor.FacesLeft = left;
            }
            return;
        }

        actor.TimeLeft -= seconds;
        if (actor.TimeLeft <= 0)
            this.Pick(actor);
    }

    /// <summary>Something happened: one of them mentions it, now or as soon as the scene is seen again.</summary>
    public void Tell(PixelNews happened, DateTime now)
    {
        if (this.news.All(n => n.News != happened))
            this.news.Enqueue((happened, now));
    }

    /// <summary>One speaks at a time: what's happened first, then now and then something out of nowhere.</summary>
    void Speak(double seconds, DateTime now)
    {
        foreach (var speaking in this.Actors.Where(a => a.Speech != null))
        {
            speaking.Speech!.Left -= seconds;
            if (speaking.Speech.Left <= 0 || speaking.IsHidden)
                speaking.Speech = null;
        }
        this.quiet -= seconds;
        while (this.news.TryPeek(out var old) && now - old.At > NewsKeeps)
            this.news.Dequeue();
        if (this.Talk == null || this.Actors.Any(a => a.Speech != null))
            return;

        var about = this.Actors.Where(a => !a.IsHidden).ToList();
        if (about.Count > 0 && this.news.TryDequeue(out var next))
        {
            // Whoever can talk and is up, then whoever can talk; an animal if there's nobody else.
            var teller = about.OrderBy(_ => this.Rng.Next()).OrderByDescending(a => a.IsPerson).ThenBy(a => a.IsAsleep).First();
            if (this.Say(teller, this.Talk.About(next.News)))
                teller.Hop = HopSeconds;
            return;
        }
        if (this.quiet > 0)
            return;
        this.quiet = this.Between(MinQuiet, MaxQuiet);
        // The people have more to say than the animals.
        var awake = about.Where(a => !a.IsAsleep).SelectMany(a => Enumerable.Repeat(a, a.IsPerson ? 3 : 1)).ToList();
        if (awake.Count > 0)
        {
            var speaker = awake[this.Rng.Next(awake.Count)];
            this.Say(speaker, this.Talk.Chatter(speaker.Name, this.Hour, this.Theme));
        }
    }

    /// <summary>Has a character say one of these, not one just said if there's another; false with nothing to say.</summary>
    bool Say(Actor actor, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
            return false;
        var fresh = lines.Where(l => !this.said.Contains(l)).ToList();
        var pick = fresh.Count > 0 ? fresh : lines;
        var line = pick[this.Rng.Next(pick.Count)];
        this.said.Enqueue(line);
        if (this.said.Count > Remembered)
            this.said.Dequeue();
        foreach (var other in this.Actors)
            other.Speech = null;
        actor.Speech = new Speech(line);
        return true;
    }

    /// <summary>Steps a character towards a place; true once it's there.</summary>
    static bool Walk(Actor actor, double target, double speed, double seconds)
    {
        var gap = target - actor.X;
        if (Math.Abs(gap) <= speed * seconds)
        {
            actor.X = target;
            return true;
        }
        actor.FacesLeft = gap < 0;
        actor.X += Math.Sign(gap) * speed * seconds;
        return false;
    }

    /// <summary>Picks what a character does next, by each act's weight at this hour, and sends it there.</summary>
    void Pick(Actor actor)
    {
        if (actor.Acts.Count == 0)
            return;
        var weights = actor.Acts.Select(a => Math.Max(0, a.Weight(this.Hour))).ToArray();
        var total = weights.Sum();
        var roll = this.Rng.NextDouble() * total;
        var chosen = actor.Acts[^1];
        for (var i = 0; i < actor.Acts.Count; i++)
        {
            if (roll < weights[i])
            {
                chosen = actor.Acts[i];
                break;
            }
            roll -= weights[i];
        }
        actor.Doing = chosen;
        actor.TimeLeft = this.Between(chosen.MinSeconds, chosen.MaxSeconds);
        var spot = chosen.Spot?.Invoke() ?? this.Between(actor.MinX, actor.MaxX);
        actor.Target = Math.Clamp(spot, actor.MinX, actor.MaxX);
        if (chosen.Bubble != null)
        {
            actor.Bubble = chosen.Bubble;
            actor.BubbleLeft = actor.TimeLeft + 2;
        }
    }

    /// <summary>
    /// A click on the scene, in its pixels. A character clicked hops with a heart; anywhere else, the nearest one goes
    /// to see what's there. True when a character was clicked.
    /// </summary>
    public bool Poke(double x, double y)
    {
        var hit = this.Actors.FirstOrDefault(a => !a.IsHidden && this.Bounds(a) is var b && x >= b.X - 3 && x <= b.X + b.Width + 3 && y >= b.Y - 3 && y <= b.Y + b.Height + 3);
        if (hit != null)
        {
            hit.Hop = HopSeconds;
            hit.Bubble = Sprites.Heart;
            hit.BubbleLeft = 2;
            this.Say(hit, this.Talk?.Hello(hit.Name) ?? []);
            return true;
        }
        this.Add(new Visitor("sparkle", Sprites.Sparkle) { X = x - 1, Y = y - 1, Life = 0.8, Shines = true });
        var curious = this.Actors.Where(a => !a.IsHidden && x >= a.MinX && x <= a.MaxX).OrderBy(a => Math.Abs(a.X - x)).FirstOrDefault();
        if (curious != null)
        {
            curious.Chasing = null;
            curious.Doing = null;
            curious.Target = x;
            curious.TimeLeft = 2;
            curious.Bubble = Sprites.Surprise;
            curious.BubbleLeft = 2.5;
        }
        return false;
    }

    /// <summary>Where a character is drawn now, in the scene's pixels.</summary>
    public (int X, int Y, int Width, int Height) Bounds(Actor actor)
    {
        var frame = actor.Frame(this.Time);
        var lift = actor.IsMoving ? 0 : actor.Doing?.Lift ?? 0;
        var bob = !actor.IsMoving && actor.Doing?.Bounces == true ? (int)(this.Time * actor.Doing.Fps) % 2 : 0;
        var hop = actor.Hop > 0 ? (int)Math.Round(Math.Sin(Math.PI * (1 - actor.Hop / HopSeconds)) * 5) : 0;
        var x = (int)Math.Round(actor.X - frame.Width / 2d);
        var y = actor.Ground - frame.Height - lift - bob - hop;
        return (x, y, frame.Width, frame.Height);
    }

    /// <summary>Draws the scene as it is now into <paramref name="canvas"/>, sized to it.</summary>
    public void Render(PixelCanvas canvas)
    {
        if (this.Width == 0)
            this.Resize(MinWidth);
        this.Renders++;
        canvas.Reset(this.Width, Height);
        this.DrawBack(canvas);
        foreach (var visitor in this.visitors.Where(v => !v.InFront && !v.Shines))
            this.Draw(canvas, visitor);
        foreach (var actor in this.Actors.Where(a => !a.IsHidden).OrderBy(a => a.Ground))
        {
            var (x, y, _, _) = this.Bounds(actor);
            canvas.Draw(actor.Frame(this.Time), x, y, actor.FacesLeft);
            if (!actor.IsMoving)
                actor.Doing?.Extra?.Invoke(canvas, x, y, this.Time);
        }
        foreach (var visitor in this.visitors.Where(v => v.InFront && !v.Shines))
            this.Draw(canvas, visitor);
        this.DrawFront(canvas);
        canvas.Shade((1 - Sky.Daylight(this.Hour)) * 0.5, Sky.Night);
        this.DrawLights(canvas);
        foreach (var visitor in this.visitors.Where(v => v.Shines))
            this.Draw(canvas, visitor);
        foreach (var actor in this.Actors.Where(a => a.Bubble != null && a.Speech == null && !a.IsHidden))
        {
            var (x, y, width, _) = this.Bounds(actor);
            var bubble = actor.Bubble!;
            canvas.Draw(bubble, x + width / 2 - bubble.Width / 2 + (actor.FacesLeft ? -2 : 2), y - bubble.Height - 2);
        }
        // Over everything, at any hour: it's there to be read.
        foreach (var actor in this.Actors.Where(a => a.Speech != null && !a.IsHidden))
        {
            var (x, y, width, _) = this.Bounds(actor);
            actor.Speech!.Draw(canvas, x + width / 2, y);
        }
    }

    void Draw(PixelCanvas canvas, Visitor visitor)
    {
        if (visitor.Paint != null)
        {
            visitor.Paint(canvas, visitor, this.Time);
            return;
        }
        var frame = visitor.Frames[(int)(visitor.Age * visitor.Fps) % visitor.Frames.Length];
        canvas.Draw(frame, (int)Math.Round(visitor.X), (int)Math.Round(visitor.Y), visitor.FacesLeft);
    }

    /// <summary>What's behind the characters: the sky, the walls, the furniture.</summary>
    protected abstract void DrawBack(PixelCanvas canvas);

    /// <summary>What's in front of them, before night falls over it all.</summary>
    protected virtual void DrawFront(PixelCanvas canvas)
    {
    }

    /// <summary>What shines through the night: lamps, lit windows, the fire, the stars.</summary>
    protected virtual void DrawLights(PixelCanvas canvas)
    {
    }

    /// <summary>The rare things that happen, given the seconds just gone: a mouse, a bus, a fish leaping.</summary>
    protected virtual void Happen(double seconds)
    {
    }

    protected void Add(Visitor visitor) => this.visitors.Add(visitor);

    /// <summary>Whether something that happens about <paramref name="perHour"/> times an hour happens in these seconds.</summary>
    protected bool Chance(double perHour, double seconds) => this.Rng.NextDouble() < perHour / 3600 * seconds;

    protected double Between(double min, double max) => min + this.Rng.NextDouble() * Math.Max(0, max - min);

    protected bool IsNight => Sky.Daylight(this.Hour) < 0.25;

    protected bool IsDay => Sky.Daylight(this.Hour) > 0.75;

    /// <summary>How many visitors of a kind are here now: one bus at a time.</summary>
    protected int Count(string kind) => this.visitors.Count(v => v.Kind == kind);

    /// <summary>A weight for the hours from <paramref name="from"/> to <paramref name="to"/> (round midnight when from is later), another otherwise.</summary>
    protected static Func<double, double> During(double from, double to, double inside, double outside)
        => hour => (from <= to ? hour >= from && hour < to : hour >= from || hour < to) ? inside : outside;
}

/// <summary>The scenes there are. Stored by name: never renamed. <see cref="Christmas"/> is offered in December only.</summary>
public enum PixelTheme { Room, Town, Camp, Notcho, Christmas, Starship, Hangar }
