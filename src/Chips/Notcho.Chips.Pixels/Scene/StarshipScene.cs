namespace Notcho.Pixels;

/// <summary>
/// A starship's bridge, drawn for Notcho: a wide viewscreen with stars streaking past, consoles along the wall, the
/// captain's chair in the middle, and a crew of Notcho's own: a captain who sits in the chair or paces, a helm officer at
/// the front console, a science officer at hers, and a boxy little robot trundling about. Off duty at night, the captain
/// goes to their quarters and the consoles glow. Now and then a ship crosses the screen, or a comet.
/// </summary>
sealed class StarshipScene : PixelScene
{
    const int Floor = 50;
    const int ScreenTop = 4;
    const int ScreenBottom = 26;
    const uint Hull = 0xFF2A3042;
    const uint HullLight = 0xFF3B4460;
    const uint Deck = 0xFF4A4F63;
    const uint DeckLine = 0xFF3A3E50;
    const uint Space = 0xFF060814;
    const uint Trim = 0xFFFF9966;
    const uint ConsoleGlow = 0xFF7FD6FF;

    /// <summary>The crew's robot, rolling on two wheels, its chest lights blinking.</summary>
    internal static readonly Sprite RobotA = new(
        "...c...",
        "..ccc..",
        ".cCCCc.",
        ".cbCbc.",
        ".ccccc.",
        "cCCCCCc",
        "cCyCoCc",
        ".CCCCC.",
        ".k...k.",
        "kCk.kCk");

    internal static readonly Sprite RobotB = new(
        "...c...",
        "..ccc..",
        ".cCCCc.",
        ".cbCbc.",
        ".ccccc.",
        "cCCCCCc",
        "cCoCyCc",
        ".CCCCC.",
        ".k...k.",
        "kkk.kkk");

    /// <summary>The robot looking up, an eye wider: it beeps.</summary>
    internal static readonly Sprite RobotBeep = new(
        "..ycy..",
        "..ccc..",
        ".cCCCc.",
        ".cwCbc.",
        ".ccccc.",
        "cCCCCCc",
        "cCyCyCc",
        ".CCCCC.",
        ".k...k.",
        "kCk.kCk");

    readonly Actor captain;
    readonly Actor helm;
    readonly Actor science;
    readonly Actor robot;
    int chairX;
    int helmX;
    int scienceX;
    int doorX;

    public StarshipScene(int seed) : base(seed)
    {
        var captainLook = PersonLook.Dressed('u', 'h', 'k');
        var helmLook = PersonLook.Dressed('t', 'a', 'k');
        var scienceLook = PersonLook.Dressed('g', 'N', 'k');
        this.captain = new Actor("captain", captainLook.Walk, 7, Floor);
        this.helm = new Actor("helm", helmLook.Walk, 8, Floor);
        this.science = new Actor("science", scienceLook.Walk, 8, Floor);
        this.robot = new Actor("robot", [RobotA, RobotB], 6, Floor);
        this.captain.Acts =
        [
            new Act("chair", [captainLook.Sit]) { Spot = () => this.chairX, FacesLeft = false, MinSeconds = 20, MaxSeconds = 60, Weight = During(7, 22, 5, 0.5) },
            new Act("pace", [captainLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 2 },
            new Act("look", [captainLook.Stand]) { Spot = () => this.chairX + 18, FacesLeft = false, MinSeconds = 5, MaxSeconds = 12, Weight = _ => 1 },
            new Act("wave", [captainLook.Wave, captainLook.Stand]) { Fps = 3, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.4 },
            new Act("quarters", [captainLook.Stand]) { Spot = () => this.doorX, Hidden = true, MinSeconds = 60, MaxSeconds = 240, Weight = During(23, 6, 10, 0.1) },
        ];
        this.helm.Acts =
        [
            new Act("helm", [helmLook.Type, helmLook.Sit]) { Fps = 3, Spot = () => this.helmX, FacesLeft = false, MinSeconds = 20, MaxSeconds = 60, Weight = _ => 6 },
            new Act("stretch", [helmLook.Wave, helmLook.Stand]) { Fps = 2, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.6 },
            new Act("wander", [helmLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
            new Act("nap", [helmLook.Sit]) { Spot = () => this.helmX, Bubble = Sprites.Sleepy, MinSeconds = 20, MaxSeconds = 60, Weight = During(1, 5, 4, 0) },
        ];
        this.science.Acts =
        [
            new Act("scan", [scienceLook.Type, scienceLook.Sit]) { Fps = 3, Spot = () => this.scienceX, FacesLeft = true, MinSeconds = 20, MaxSeconds = 50, Weight = _ => 5 },
            new Act("read", [scienceLook.Read]) { Spot = () => this.scienceX, FacesLeft = true, MinSeconds = 10, MaxSeconds = 25, Weight = During(18, 23, 3, 1) },
            new Act("wonder", [scienceLook.Stand]) { Spot = () => this.chairX + 26, FacesLeft = false, Bubble = Sprites.Wonder, MinSeconds = 4, MaxSeconds = 8, Weight = _ => 0.8 },
            new Act("wander", [scienceLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
        ];
        this.robot.Acts =
        [
            new Act("roll", [RobotA]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 3 },
            new Act("beep", [RobotBeep, RobotA]) { Fps = 3, Bubble = Sprites.Note, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 1 },
            new Act("charge", [RobotA]) { Spot = () => this.doorX + 12, Bubble = Sprites.Sleepy, MinSeconds = 30, MaxSeconds = 90, Weight = During(0, 6, 4, 0.2) },
        ];
        this.Actors.Add(this.captain);
        this.Actors.Add(this.helm);
        this.Actors.Add(this.science);
        this.Actors.Add(this.robot);
    }

    public override PixelTheme Theme => PixelTheme.Starship;

    protected override void Layout()
    {
        this.doorX = 10;
        this.chairX = this.Width / 2;
        this.helmX = Math.Max(this.doorX + 30, this.chairX - 30);
        this.scienceX = Math.Min(this.Width - 12, this.chairX + 44);
        foreach (var crew in new[] { this.captain, this.helm, this.science })
        {
            crew.MinX = 8;
            crew.MaxX = this.Width - 8;
        }
        this.robot.MinX = 6;
        this.robot.MaxX = this.Width - 6;
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        // The hull's wall, with a rail of trim under the screen.
        canvas.Fill(0, 0, this.Width, Floor, Hull);
        for (var x = 0; x < this.Width; x += 16)
            canvas.Fill(x, 0, 1, Floor, HullLight);

        // The viewscreen, its frame rounded at the ends as the console's blocks are.
        var (left, right) = (24, this.Width - 24);
        canvas.Fill(left - 2, ScreenTop - 2, right - left + 4, ScreenBottom - ScreenTop + 4, 0xFF161A26);
        canvas.Fill(left, ScreenTop, right - left, ScreenBottom - ScreenTop, Space);
        this.DrawStreaks(canvas, left, right);

        // Trim under the screen: blocks of the console's colours.
        uint[] trim = [Trim, 0xFFFFCC99, 0xFFCC99CC, 0xFF9999FF];
        var at = 4;
        var i = 0;
        while (at < this.Width - 4)
        {
            var w = 8 + Sky.Hash(i, 7) % 14;
            canvas.Fill(at, ScreenBottom + 4, Math.Min(w, this.Width - 4 - at), 2, trim[i % trim.Length]);
            at += w + 2;
            i++;
        }

        // The door at the left.
        canvas.Fill(this.doorX - 6, 30, 13, Floor - 30, 0xFF1C2030);
        canvas.Fill(this.doorX, 30, 1, Floor - 30, HullLight);

        // The deck.
        canvas.Fill(0, Floor, this.Width, Height - Floor, Deck);
        for (var x = 0; x < this.Width; x += 12)
            canvas.Fill(x, Floor, 1, Height - Floor, DeckLine);

        // The helm's console, the science station's, and the captain's chair.
        this.Console(canvas, this.helmX + 7, 9);
        this.Console(canvas, this.scienceX - 9, 9);
        canvas.Fill(this.chairX - 4, Floor - 9, 3, 9, 0xFF5A3A5E);
        canvas.Fill(this.chairX - 4, Floor - 4, 9, 2, 0xFF5A3A5E);
        canvas.Fill(this.chairX - 1, Floor - 2, 3, 2, 'C');
    }

    /// <summary>Stars streaking from the screen's middle outward, each on its own line and pace.</summary>
    void DrawStreaks(PixelCanvas canvas, int left, int right)
    {
        var (cx, cy) = ((left + right) / 2d, (ScreenTop + ScreenBottom) / 2d);
        for (var i = 0; i < 26; i++)
        {
            var angle = Sky.Hash(i, 11) % 360 * Math.PI / 180;
            var pace = 0.35 + Sky.Hash(i, 13) % 50 / 100d;
            var t = (this.Time * pace + Sky.Hash(i, 17) % 100 / 100d) % 1;
            var reach = t * t * (right - left) * 0.6;
            var (x, y) = ((int)(cx + Math.Cos(angle) * reach), (int)(cy + Math.Sin(angle) * reach * 0.5));
            var (tx, ty) = ((int)(cx + Math.Cos(angle) * reach * 0.8), (int)(cy + Math.Sin(angle) * reach * 0.4));
            if (x > left && x < right - 1 && y > ScreenTop && y < ScreenBottom - 1)
            {
                if (t > 0.4 && tx > left && tx < right && ty > ScreenTop && ty < ScreenBottom)
                    canvas.Line(tx, ty, x, y, 0xFF6F7FA8);
                canvas.Set(x, y, 0xFFFFFFFF);
            }
        }
    }

    void Console(PixelCanvas canvas, int x, int width)
    {
        canvas.Fill(x - width / 2, Floor - 7, width, 7, 0xFF353B52);
        canvas.Fill(x - width / 2, Floor - 8, width, 1, 0xFF9999FF);
        for (var i = 0; i < width - 2; i += 2)
            canvas.Set(x - width / 2 + 1 + i, Floor - 5, (Sky.Hash(x + i, (int)(this.Time * 2)) % 3) switch { 0 => 'y', 1 => 'o', _ => 't' });
    }

    protected override void DrawLights(PixelCanvas canvas)
    {
        // The consoles glow through the night shift.
        if (this.IsNight || Sky.Twilight(this.Hour) > 0.3)
        {
            canvas.Glow(this.helmX + 7, Floor - 6, 5, ConsoleGlow, 0.18);
            canvas.Glow(this.scienceX - 9, Floor - 6, 5, ConsoleGlow, 0.18);
        }
    }

    protected override void Happen(double seconds)
    {
        // A ship crosses the viewscreen.
        if (this.Count("ship") == 0 && this.Chance(6, seconds))
        {
            var fromLeft = this.Rng.Next(2) == 0;
            var y = this.Between(ScreenTop + 3, ScreenBottom - 6);
            this.Add(new Visitor("ship")
            {
                X = fromLeft ? 26 : this.Width - 30, Y = y, Vx = fromLeft ? 18 : -18, Life = (this.Width - 56) / 18d,
                Paint = (c, v, _) =>
                {
                    var (x, yy) = ((int)v.X, (int)v.Y);
                    c.Fill(x, yy + 1, 5, 1, 'c');
                    c.Fill(x + 1, yy, 3, 1, 'w');
                    c.Set(fromLeft ? x - 1 : x + 5, yy + 1, 0xFF6EC8FF);
                }
            });
        }

        // A comet, slowly, now and then.
        if (this.Count("comet") == 0 && this.Chance(3, seconds))
        {
            this.Add(new Visitor("comet")
            {
                X = 30, Y = ScreenTop + 3, Vx = 9, Vy = 2.5, Life = Math.Min(5, (this.Width - 70) / 9d), Shines = true,
                Paint = (c, v, _) =>
                {
                    c.Set((int)v.X, (int)v.Y, 0xFFFFFFFF);
                    for (var i = 1; i < 5; i++)
                        c.Set((int)v.X - i, (int)v.Y - i / 3, Ink.Mix(0xFFBFE6FF, Space, i / 5d));
                }
            });
        }
    }
}
