namespace Notcho.Pixels;

/// <summary>
/// A hangar on a moon base, drawn for Notcho, with characters of its own: a hero in a sand tunic and a rival in a crimson
/// robe sparring with glowing energy blades (cyan and violet), a white-robed sage with a staff who watches and
/// meditates, a pilot in an orange flight suit tinkering with the parked starfighter, and the boxy robot rolling about.
/// Through the long window, stars, a ringed planet, and now and then fighters streaking past trading bolts.
/// </summary>
sealed class HangarScene : PixelScene
{
    const int Floor = 50;
    const int WindowTop = 4;
    const int WindowBottom = 24;
    const uint Wall = 0xFF4A4E5C;
    const uint WallLight = 0xFF5E6373;
    const uint Ground = 0xFF3A3D48;
    const uint Stripe = 0xFFE3B24A;
    const uint Space = 0xFF070A18;
    const uint HeroBlade = 0xFF6EE7FF;
    const uint RivalBlade = 0xFFB26BFF;

    readonly Actor hero;
    readonly Actor rival;
    readonly Actor sage;
    readonly Actor pilot;
    readonly Actor robot;
    int duelX;
    int shipX;
    int sageX;

    public HangarScene(int seed) : base(seed)
    {
        var heroLook = PersonLook.Dressed('l', 'a', 'n');
        var rivalLook = PersonLook.Dressed('R', 'k', 'k');
        var sageLook = PersonLook.Dressed('w', 'c', 'm');
        var pilotLook = PersonLook.Dressed('o', 'h', 'O');
        this.hero = new Actor("hero", heroLook.Walk, 9, Floor);
        this.rival = new Actor("rival", rivalLook.Walk, 8, Floor);
        this.sage = new Actor("sage", sageLook.Walk, 4, Floor);
        this.pilot = new Actor("pilot", pilotLook.Walk, 8, Floor);
        this.robot = new Actor("robot", [StarshipScene.RobotA, StarshipScene.RobotB], 6, Floor);
        this.hero.Acts =
        [
            new Act("spar", [heroLook.Stand, heroLook.Wave]) { Fps = 3, Spot = () => this.duelX - 6, FacesLeft = false, MinSeconds = 8, MaxSeconds = 20, Weight = During(8, 22, 4, 0.5), Extra = (c, x, y, t) => Blade(c, x, y, t, 3, right: true, HeroBlade) },
            new Act("wander", [heroLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 2 },
            new Act("listen", [heroLook.Sit]) { Spot = () => this.sageX + 10, FacesLeft = true, MinSeconds = 10, MaxSeconds = 30, Weight = _ => 1 },
            new Act("rest", [heroLook.Asleep]) { Spot = () => this.shipX + 20, Bubble = Sprites.Sleepy, MinSeconds = 60, MaxSeconds = 180, Weight = During(23, 7, 10, 0) },
        ];
        this.rival.Acts =
        [
            new Act("spar", [rivalLook.Wave, rivalLook.Stand]) { Fps = 3, Spot = () => this.duelX + 6, FacesLeft = true, MinSeconds = 8, MaxSeconds = 20, Weight = During(8, 22, 4, 1), Extra = (c, x, y, t) => Blade(c, x, y, t, 3, right: false, RivalBlade) },
            new Act("brood", [rivalLook.Stand]) { MinSeconds = 6, MaxSeconds = 14, Weight = _ => 2 },
            new Act("wander", [rivalLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
        ];
        this.sage.Acts =
        [
            new Act("meditate", [sageLook.Sit]) { Spot = () => this.sageX, FacesLeft = false, MinSeconds = 30, MaxSeconds = 90, Weight = _ => 4, Extra = Staff },
            new Act("watch", [sageLook.Stand]) { Spot = () => this.duelX - 20, FacesLeft = false, Bubble = Sprites.Wonder, MinSeconds = 6, MaxSeconds = 12, Weight = During(8, 22, 2, 0.2), Extra = Staff },
            new Act("stroll", [sageLook.Stand]) { MinSeconds = 3, MaxSeconds = 6, Weight = _ => 1, Extra = Staff },
            new Act("sleep", [sageLook.Sit]) { Spot = () => this.sageX, Bubble = Sprites.Sleepy, MinSeconds = 60, MaxSeconds = 200, Weight = During(22, 6, 10, 0), Extra = Staff },
        ];
        this.pilot.Acts =
        [
            new Act("fix", [pilotLook.Wave, pilotLook.Stand]) { Fps = 4, Spot = () => this.shipX - 3, FacesLeft = false, MinSeconds = 15, MaxSeconds = 40, Weight = _ => 5 },
            new Act("wander", [pilotLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
            new Act("hum", [pilotLook.Stand, pilotLook.Step]) { Fps = 4, Bounces = true, Bubble = Sprites.Note, MinSeconds = 4, MaxSeconds = 8, Weight = _ => 0.6 },
            new Act("cockpit", [pilotLook.Stand]) { Spot = () => this.shipX + 14, Hidden = true, MinSeconds = 60, MaxSeconds = 200, Weight = During(23, 6, 8, 0.2) },
        ];
        this.robot.Acts =
        [
            new Act("roll", [StarshipScene.RobotA]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 3 },
            new Act("beep", [StarshipScene.RobotBeep, StarshipScene.RobotA]) { Fps = 3, Bubble = Sprites.Note, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 1 },
            new Act("help", [StarshipScene.RobotBeep, StarshipScene.RobotA]) { Fps = 2, Spot = () => this.shipX + 6, MinSeconds = 6, MaxSeconds = 15, Weight = _ => 1 },
        ];
        this.Actors.Add(this.hero);
        this.Actors.Add(this.rival);
        this.Actors.Add(this.sage);
        this.Actors.Add(this.pilot);
        this.Actors.Add(this.robot);
    }

    public override PixelTheme Theme => PixelTheme.Hangar;

    protected override void Layout()
    {
        this.sageX = 14;
        this.shipX = Math.Max(this.Width - 52, 92);
        this.duelX = Math.Clamp((this.sageX + this.shipX) / 2 + 4, 50, this.shipX - 14);
        foreach (var actor in this.Actors)
        {
            actor.MinX = 6;
            actor.MaxX = this.Width - 6;
        }
    }

    /// <summary>
    /// An energy blade from the hand: held out ahead on one frame, raised on the other, with its grey hilt. The glow is
    /// added with the lights.
    /// </summary>
    static void Blade(PixelCanvas canvas, int x, int y, double time, double fps, bool right, uint colour)
    {
        var raised = (int)(time * fps) % 2 == 1;
        var dir = right ? 1 : -1;
        var (hx, hy) = (right ? x + 7 : x, raised ? y + 1 : y + 7);
        var (tx, ty) = raised ? (hx + dir * 2, hy - 8) : (hx + dir * 8, hy - 4);
        canvas.Line(hx, hy, tx, ty, colour);
        canvas.Set(hx, hy, Ink.Of('c'));
        canvas.Set(tx, ty, 0xFFFFFFFF);
    }

    /// <summary>The sage's staff, held upright beside them.</summary>
    static void Staff(PixelCanvas canvas, int x, int y, double time)
    {
        canvas.Line(x + 8, y - 2, x + 8, y + 11, Ink.Of('n'));
        canvas.Set(x + 8, y - 3, 0xFF9FE8FF);
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        canvas.Fill(0, 0, this.Width, Floor, Wall);
        for (var x = 0; x < this.Width; x += 20)
            canvas.Fill(x, 0, 2, Floor, WallLight);

        // The long window onto space: stars, the ringed planet, and the moon's grey edge.
        canvas.Fill(4, WindowTop - 1, this.Width - 8, WindowBottom - WindowTop + 2, 0xFF2B2E38);
        canvas.Fill(5, WindowTop, this.Width - 10, WindowBottom - WindowTop, Space);
        for (var i = 0; i < this.Width / 5; i++)
        {
            var (sx, sy) = (6 + Sky.Hash(i, 3) % (this.Width - 12), WindowTop + 1 + Sky.Hash(i, 5) % (WindowBottom - WindowTop - 2));
            var bright = Math.Sin(this.Time * (0.5 + Sky.Hash(i, 7) % 10 / 10d) + i) > 0.6;
            canvas.Set(sx, sy, bright ? 0xFFFFFFFF : 0xFF8A93B8);
        }
        this.Planet(canvas, this.Width - 34, 13);
        for (var x = 5; x < this.Width - 5; x++)
            canvas.Fill(x, WindowBottom - 2 - Sky.Hash(x / 6, 9) % 2, 1, 2 + Sky.Hash(x / 6, 9) % 2, 0xFF6B6F7C);
        for (var x = 4 + 30; x < this.Width - 8; x += 30)
            canvas.Fill(x, WindowTop - 1, 1, WindowBottom - WindowTop + 2, 0xFF2B2E38);

        // The hangar's floor, with its yellow safety stripes.
        canvas.Fill(0, Floor, this.Width, Height - Floor, Ground);
        for (var x = 0; x < this.Width; x += 8)
            canvas.Fill(x, Floor + 1, 4, 1, Stripe);

        // Crates by the sage, and the parked starfighter on its struts.
        canvas.Fill(this.sageX + 12, Floor - 6, 7, 6, 'n');
        canvas.Fill(this.sageX + 12, Floor - 6, 7, 1, 'l');
        canvas.Fill(this.sageX + 14, Floor - 10, 5, 4, 'N');
        this.Fighter(canvas, this.shipX, Floor - 4);
    }

    void Planet(PixelCanvas canvas, int cx, int cy)
    {
        for (var y = -5; y <= 5; y++)
        {
            for (var x = -5; x <= 5; x++)
            {
                if (x * x + y * y <= 25)
                    canvas.Set(cx + x, cy + y, y is -2 or 2 ? 0xFFE0A070 : 0xFFC97B4A);
            }
        }
        for (var x = -9; x <= 9; x++)
        {
            var y = (int)Math.Round(-x * 0.25);
            if (Math.Abs(x) > 4 || y > 0)
                canvas.Set(cx + x, cy + y, 0xFFEBD8B2);
        }
    }

    /// <summary>A starfighter of Notcho's own, side on: a long grey hull, a canopy, swept wings, a red stripe, and its engine.</summary>
    void Fighter(PixelCanvas canvas, int x, int y)
    {
        canvas.Fill(x + 4, y + 1, 2, 3, 'C');
        canvas.Fill(x + 28, y + 1, 2, 3, 'C');
        canvas.Fill(x, y - 6, 36, 6, 'c');
        canvas.Fill(x + 36, y - 5, 4, 4, 'c');
        canvas.Fill(x + 40, y - 4, 3, 2, 'c');
        canvas.Fill(x, y - 4, 40, 1, 'r');
        canvas.Fill(x + 20, y - 9, 8, 3, 'B');
        canvas.Fill(x + 21, y - 9, 3, 1, 'b');
        for (var i = 0; i < 6; i++)
            canvas.Fill(x + 8 + i * 2, y - 12 + i, 8, 1, 'C');
        canvas.Fill(x - 2, y - 5, 2, 4, 'C');
        // Its engine glows while the pilot's in the cockpit, warming up.
        var warm = this.pilot.IsHidden;
        canvas.Fill(x - 3, y - 4, 1, 2, warm ? 0xFF6EC8FF : 0xFF2B3F73);
    }

    protected override void DrawLights(PixelCanvas canvas)
    {
        foreach (var (actor, colour) in new[] { (this.hero, HeroBlade), (this.rival, RivalBlade) })
        {
            if (!actor.IsMoving && actor.Doing?.Name == "spar")
            {
                var (x, y, _, _) = this.Bounds(actor);
                canvas.Glow(x + 4 + (actor == this.hero ? 5 : -5), y + 2, 4, colour, 0.22);
            }
        }
        if (this.pilot.IsHidden)
            canvas.Glow(this.shipX - 3, Floor - 7, 3, 0xFF6EC8FF, 0.35);
        // The crystal on the sage's staff.
        var (sx, sy, _, _) = this.Bounds(this.sage);
        if (!this.sage.IsMoving)
            canvas.Glow(sx + 8, sy - 3, 2, 0xFF9FE8FF, 0.3);
    }

    protected override void Happen(double seconds)
    {
        // Two fighters streak past the window, the second firing bolts at the first.
        if (this.Count("chase") == 0 && this.Chance(5, seconds))
        {
            var fromLeft = this.Rng.Next(2) == 0;
            var y = this.Between(WindowTop + 3, WindowBottom - 8);
            var dir = fromLeft ? 1 : -1;
            this.Add(new Visitor("chase")
            {
                X = fromLeft ? 6 : this.Width - 6, Y = y, Vx = dir * 40, Life = (this.Width - 12) / 40d + 0.6,
                Paint = (c, v, time) =>
                {
                    void Ship(int sx, int sy, uint body)
                    {
                        if (sx > 5 && sx < this.Width - 8)
                        {
                            c.Fill(sx, sy, 3, 1, body);
                            c.Set(sx + (fromLeft ? -1 : 3), sy, 0xFF6EC8FF);
                            c.Set(sx + 1, sy - 1, body);
                            c.Set(sx + 1, sy + 1, body);
                        }
                    }
                    var (lead, chaser) = ((int)v.X, (int)v.X - dir * 14);
                    Ship(lead, (int)v.Y, 0xFFCDD2DA);
                    Ship(chaser, (int)v.Y + 2, 0xFF8C93A0);
                    var bolt = chaser + dir * (4 + (int)(time * 60) % 9);
                    if ((int)(time * 4) % 2 == 0 && bolt > 5 && bolt < this.Width - 8)
                        c.Fill(bolt, (int)v.Y + 1, 2, 1, (int)(time * 2) % 2 == 0 ? 0xFFFF3B3B : 0xFF3BFF6A);
                }
            });
        }

        // Sparks from the pilot's work on the ship.
        if (!this.pilot.IsMoving && this.pilot.Doing?.Name == "fix" && this.Count("spark") < 4 && this.Chance(1200, seconds))
        {
            this.Add(new Visitor("spark", Sprites.Sparkle)
            {
                X = this.shipX + 2, Y = Floor - 10, Vx = this.Between(-6, 6), Vy = -10, Gravity = 30, Life = 0.6, Shines = true
            });
        }
    }
}
