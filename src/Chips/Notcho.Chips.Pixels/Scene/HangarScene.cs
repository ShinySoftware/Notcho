namespace Notcho.Pixels;

/// <summary>
/// A hangar on a moon base, drawn for Notcho, with characters of its own. A hero in a belted sand tunic and a rival in a
/// crimson hooded robe duel with glowing energy blades, cyan and violet, strike and parry by turns with sparks where they
/// meet, or practise alone; a white-robed, white-bearded sage meditates on the crates and comes to watch; a pilot in orange
/// with a white helmet works on the parked starfighter, sparks flying, and climbs in at night to warm its engines; and the
/// boxy robot rolls about and helps. Through the hangar's open mouth, behind its shimmering field: stars, a ringed planet,
/// and fighters streaking past trading bolts.
/// </summary>
sealed class HangarScene : PixelScene
{
    const int Floor = 50;
    const int Ceiling = 5;
    const uint Wall = 0xFF474B59;
    const uint WallRib = 0xFF5A5F70;
    const uint WallDark = 0xFF363946;
    const uint Ground = 0xFF3A3D48;
    const uint Stripe = 0xFFE3B24A;
    const uint Space = 0xFF060918;
    const uint Field = 0xFF6EC8FF;
    const uint HeroBlade = 0xFF6EE7FF;
    const uint RivalBlade = 0xFFB26BFF;

    /// <summary>Moves of the duel a second: strike, clash, strike back, clash.</summary>
    const double DuelPace = 1.6;

    readonly Actor hero;
    readonly Actor rival;
    readonly Actor sage;
    readonly Actor pilot;
    readonly Actor robot;
    int duelX;
    int shipX;
    int sageX;
    int mouthX;
    int lastMove = -1;

    public HangarScene(int seed) : base(seed)
    {
        var heroLook = SpaceLooks.Tunic('a');
        var rivalLook = SpaceLooks.Robe('R', 'd', beard: false, skin: 'S');
        var sageLook = SpaceLooks.Robe('w', 'c', beard: true);
        var pilotLook = PersonLook.Dressed('o', 'w', 'O');
        this.hero = new Actor("hero", heroLook.Walk, 9, Floor);
        this.rival = new Actor("rival", rivalLook.Walk, 8, Floor);
        this.sage = new Actor("sage", sageLook.Walk, 4, Floor);
        this.pilot = new Actor("pilot", pilotLook.Walk, 8, Floor);
        this.robot = new Actor("robot", [SpaceLooks.RobotA, SpaceLooks.RobotB], 6, Floor);
        this.hero.Acts =
        [
            new Act("spar", [heroLook.Stand, heroLook.Step]) { Fps = DuelPace, Spot = () => this.duelX - 6, FacesLeft = false, MinSeconds = 12, MaxSeconds = 30, Weight = During(8, 23, 5, 0.5), Extra = (c, x, y, t) => this.Practise(c, x, y + 7, t, right: true, HeroBlade) },
            new Act("wander", [heroLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1.5 },
            new Act("listen", [heroLook.Sit]) { Spot = () => this.sageX + 12, FacesLeft = true, MinSeconds = 10, MaxSeconds = 30, Weight = _ => 1 },
            new Act("rest", [heroLook.Asleep]) { Spot = () => this.shipX - 14, Bubble = Sprites.Sleepy, MinSeconds = 60, MaxSeconds = 180, Weight = During(23, 7, 10, 0) },
        ];
        this.rival.Acts =
        [
            new Act("spar", [rivalLook.Stand, rivalLook.Step]) { Fps = DuelPace, Spot = () => this.duelX + 6, FacesLeft = true, MinSeconds = 12, MaxSeconds = 30, Weight = During(8, 23, 5, 1), Extra = (c, x, y, t) => this.Practise(c, x, y + 6, t, right: false, RivalBlade) },
            new Act("brood", [rivalLook.Stand]) { Spot = () => this.mouthX - 8, FacesLeft = false, MinSeconds = 8, MaxSeconds = 16, Weight = _ => 1.5 },
            new Act("wander", [rivalLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
        ];
        this.sage.Acts =
        [
            new Act("meditate", [sageLook.Sit]) { Spot = () => this.sageX, FacesLeft = false, Lift = 6, MinSeconds = 30, MaxSeconds = 90, Weight = _ => 4 },
            new Act("watch", [sageLook.Stand]) { Spot = () => this.duelX - 20, FacesLeft = false, Bubble = Sprites.Wonder, MinSeconds = 6, MaxSeconds = 12, Weight = During(8, 23, 2, 0.2), Extra = Staff },
            new Act("stroll", [sageLook.Stand]) { MinSeconds = 3, MaxSeconds = 6, Weight = _ => 1, Extra = Staff },
            new Act("sleep", [sageLook.Sit]) { Spot = () => this.sageX, Lift = 6, Bubble = Sprites.Sleepy, MinSeconds = 60, MaxSeconds = 200, Weight = During(22, 6, 10, 0) },
        ];
        this.pilot.Acts =
        [
            new Act("fix", [pilotLook.Wave, pilotLook.Stand]) { Fps = 4, Spot = () => this.shipX + 2, FacesLeft = false, MinSeconds = 15, MaxSeconds = 40, Weight = _ => 5 },
            new Act("wander", [pilotLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
            new Act("hum", [pilotLook.Stand, pilotLook.Step]) { Fps = 4, Bounces = true, Bubble = Sprites.Note, MinSeconds = 4, MaxSeconds = 8, Weight = _ => 0.6 },
            new Act("cockpit", [pilotLook.Stand]) { Spot = () => this.shipX + 22, Hidden = true, MinSeconds = 60, MaxSeconds = 200, Weight = During(23, 6, 8, 0.2) },
        ];
        this.robot.Acts =
        [
            new Act("roll", [SpaceLooks.RobotA]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 3 },
            new Act("beep", [SpaceLooks.RobotBeep, SpaceLooks.RobotA]) { Fps = 3, Bubble = Sprites.Note, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 1 },
            new Act("help", [SpaceLooks.RobotBeep, SpaceLooks.RobotA]) { Fps = 2, Spot = () => this.shipX + 12, MinSeconds = 6, MaxSeconds = 15, Weight = _ => 1 },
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
        this.mouthX = this.Width - 44;
        this.shipX = Math.Max(this.mouthX - 54, 70);
        this.duelX = Math.Clamp((this.sageX + this.shipX) / 2 + 4, 44, this.shipX - 12);
        foreach (var actor in this.Actors)
        {
            actor.MinX = 6;
            actor.MaxX = Math.Max(actor.MinX + 20, this.mouthX - 4);
        }
    }

    /// <summary>Whether one's at the duel's spot and sparring.</summary>
    static bool Sparring(Actor actor) => !actor.IsMoving && actor.Doing?.Name == "spar";

    /// <summary>Both at it: the duel, drawn by the scene rather than each on their own.</summary>
    bool Dueling => Sparring(this.hero) && Sparring(this.rival);

    /// <summary>The duel's move now: 0 the hero strikes, 1 they clash, 2 the rival strikes, 3 they clash low.</summary>
    int Move => (int)(this.Time * DuelPace) % 4;

    /// <summary>One practising alone, swinging high and then forward, when the other isn't there to duel.</summary>
    void Practise(PixelCanvas canvas, int x, int handY, double time, bool right, uint colour)
    {
        if (this.Dueling)
            return;
        var dir = right ? 1 : -1;
        var hx = right ? x + 7 : x;
        var (tx, ty) = (int)(time * DuelPace) % 2 == 0 ? (hx + dir * 3, handY - 10) : (hx + dir * 10, handY - 3);
        Blade(canvas, hx, handY, tx, ty, colour);
    }

    /// <summary>A blade from the hilt to its tip: its colour, a darker edge, a white tip, the hilt grey.</summary>
    static void Blade(PixelCanvas canvas, int hx, int hy, int tx, int ty, uint colour)
    {
        canvas.Line(hx + 1, hy, tx + 1, ty, Ink.Mix(colour, 0xFF000000, 0.4));
        canvas.Line(hx, hy, tx, ty, colour);
        canvas.Set(tx, ty, 0xFFFFFFFF);
        canvas.Set(hx, hy, Ink.Of('c'));
        canvas.Set(hx, hy + 1, Ink.Of('C'));
    }

    /// <summary>The sage's staff, upright beside them, its crystal at the top.</summary>
    static void Staff(PixelCanvas canvas, int x, int y, double time)
    {
        canvas.Line(x + 8, y - 2, x + 8, y + 12, Ink.Of('n'));
        canvas.Set(x + 8, y - 3, 0xFF9FE8FF);
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        // The ceiling's gantry, its lamps hanging.
        canvas.Fill(0, 0, this.Width, Ceiling, WallDark);
        for (var x = 0; x < this.Width; x += 6)
            canvas.Line(x, 0, x + 3, Ceiling - 1, Ink.Of('C'));
        canvas.Fill(0, Ceiling - 1, this.Width, 1, 'C');
        for (var x = 20; x < this.mouthX; x += 40)
        {
            canvas.Fill(x, Ceiling, 1, 3, 'C');
            canvas.Fill(x - 2, Ceiling + 3, 5, 2, 'c');
        }

        // The wall: ribbed panels, a pipe along it, and a band of hazard stripes low down.
        canvas.Fill(0, Ceiling, this.Width, Floor - Ceiling, Wall);
        for (var x = 0; x < this.Width; x += 14)
        {
            canvas.Fill(x, Ceiling, 2, Floor - Ceiling, WallRib);
            canvas.Fill(x + 2, Ceiling, 1, Floor - Ceiling, WallDark);
        }
        canvas.Fill(0, 15, this.mouthX, 2, 0xFF6B6F7C);
        canvas.Fill(0, 15, this.mouthX, 1, 0xFF8A8F9C);
        for (var x = 0; x < this.mouthX; x += 6)
            canvas.Fill(x, Floor - 4, 3, 2, Stripe);

        this.DrawMouth(canvas);

        // The floor, with its yellow line.
        canvas.Fill(0, Floor, this.Width, Height - Floor, Ground);
        for (var x = 0; x < this.Width; x += 8)
            canvas.Fill(x, Floor + 1, 4, 1, Stripe);
        canvas.Fill(this.shipX + 4, Floor + 3, 36, 1, 0xFF2E3039);

        // Crates for the sage to sit on, and a barrel.
        canvas.Fill(this.sageX - 7, Floor - 6, 15, 6, 'n');
        canvas.Fill(this.sageX - 7, Floor - 6, 15, 1, 'l');
        canvas.Fill(this.sageX, Floor - 6, 1, 6, 'N');
        canvas.Fill(this.sageX + 10, Floor - 8, 5, 8, 0xFF6B4A6E);
        canvas.Fill(this.sageX + 10, Floor - 6, 5, 1, 0xFF4A2F4E);
        canvas.Fill(this.sageX + 10, Floor - 3, 5, 1, 0xFF4A2F4E);

        this.Fighter(canvas, this.shipX, Floor - 3);
    }

    /// <summary>The hangar's open mouth: space, a ringed planet, the field shimmering across it, its heavy frame.</summary>
    void DrawMouth(PixelCanvas canvas)
    {
        var (left, right) = (this.mouthX, this.Width - 3);
        canvas.Fill(left, Ceiling + 2, right - left, Floor - Ceiling - 2, Space);
        for (var i = 0; i < 18; i++)
        {
            var (sx, sy) = (left + 2 + Sky.Hash(i, 3) % (right - left - 4), Ceiling + 4 + Sky.Hash(i, 5) % (Floor - Ceiling - 8));
            canvas.Set(sx, sy, Math.Sin(this.Time * 0.7 + i) > 0.6 ? 0xFFFFFFFF : 0xFF8A93B8);
        }
        var (cx, cy) = (left + (right - left) * 2 / 3, Ceiling + 14);
        for (var y = -6; y <= 6; y++)
        {
            for (var x = -6; x <= 6; x++)
            {
                if (x * x + y * y <= 36)
                    canvas.Set(cx + x, cy + y, y is -3 or 2 ? 0xFFE0A070 : (x < -3 ? 0xFF8A5433 : 0xFFC97B4A));
            }
        }
        for (var x = -11; x <= 11; x++)
        {
            var y = (int)Math.Round(x * 0.22);
            if (Math.Abs(x) > 5 || y > 0)
                canvas.Set(cx + x, cy + y, 0xFFEBD8B2);
        }
        // The moon's surface at the bottom.
        for (var x = left; x < right; x++)
            canvas.Fill(x, Floor - 3 - Sky.Hash(x / 5, 9) % 3, 1, 3 + Sky.Hash(x / 5, 9) % 3, 0xFF6B6F7C);
        // The field: faint lines rippling across.
        for (var y = Ceiling + 3; y < Floor; y += 3)
        {
            var x = left + (int)((this.Time * 9 + y * 5) % (right - left));
            canvas.Fill(x, y, 3, 1, Ink.Mix(Field, Space, 0.55));
        }
        canvas.Fill(left - 3, Ceiling, 3, Floor - Ceiling, 0xFF2E3039);
        canvas.Fill(left - 1, Ceiling, 1, Floor - Ceiling, Ink.Mix(Field, Space, 0.3));
        canvas.Fill(right, Ceiling, 3, Floor - Ceiling, 0xFF2E3039);
        canvas.Fill(left - 3, Ceiling, right - left + 6, 2, 0xFF2E3039);
    }

    /// <summary>
    /// A starfighter of Notcho's own, side on: a long grey hull with a pointed nose, a red stripe, a canopy, a tail fin, two
    /// engines at the back, landing struts, and a ladder up to the cockpit.
    /// </summary>
    void Fighter(PixelCanvas canvas, int x, int y)
    {
        canvas.Fill(x + 8, y - 2, 1, 2, 'C');
        canvas.Fill(x + 6, y, 5, 1, 'C');
        canvas.Fill(x + 34, y - 2, 1, 2, 'C');
        canvas.Fill(x + 32, y, 5, 1, 'C');
        canvas.Fill(x + 2, y - 10, 38, 8, 'c');
        canvas.Fill(x + 2, y - 10, 38, 1, 'w');
        canvas.Fill(x + 2, y - 3, 38, 1, 'C');
        for (var i = 0; i < 6; i++)
            canvas.Fill(x + 40, y - 9 + i / 2, 6 - i, 6 - i, 'c');
        canvas.Fill(x + 2, y - 7, 44, 1, 'r');
        canvas.Fill(x + 26, y - 13, 10, 3, 'B');
        canvas.Fill(x + 27, y - 13, 4, 1, 'b');
        for (var i = 0; i < 7; i++)
            canvas.Fill(x + 3 + i, y - 17 + i, 2, 1, 'C');
        canvas.Fill(x + 3, y - 11, 8, 1, 'C');
        var warm = this.pilot.IsHidden;
        canvas.Fill(x, y - 10, 2, 3, 'C');
        canvas.Fill(x, y - 6, 2, 3, 'C');
        canvas.Fill(x - 1, y - 9, 1, 1, warm ? 0xFF6EC8FF : 0xFF2B3F73);
        canvas.Fill(x - 1, y - 5, 1, 1, warm ? 0xFF6EC8FF : 0xFF2B3F73);
        canvas.Line(x + 22, y - 2, x + 25, y - 10, Ink.Of('k'));
        canvas.Line(x + 24, y, x + 27, y - 8, Ink.Of('k'));
    }

    /// <summary>The duel, drawn over the duellists: each move's blades, and where they meet.</summary>
    protected override void DrawFront(PixelCanvas canvas)
    {
        if (!this.Dueling)
            return;
        var (hx, hy) = (this.Bounds(this.hero).X + 7, this.Bounds(this.hero).Y + 7);
        var (rx, ry) = (this.Bounds(this.rival).X, this.Bounds(this.rival).Y + 6);
        var meet = (hx + rx) / 2;
        switch (this.Move)
        {
            case 0:
                // The hero strikes high; the rival's blade up to meet it.
                Blade(canvas, hx, hy, meet + 1, hy - 10, HeroBlade);
                Blade(canvas, rx, ry, meet - 1, ry - 8, RivalBlade);
                break;
            case 2:
                Blade(canvas, rx, ry, meet - 1, ry - 10, RivalBlade);
                Blade(canvas, hx, hy, meet + 1, hy - 8, HeroBlade);
                break;
            case 1:
                Blade(canvas, hx, hy, meet + 3, hy - 6, HeroBlade);
                Blade(canvas, rx, ry, meet - 3, ry - 5, RivalBlade);
                break;
            default:
                Blade(canvas, hx, hy, meet + 4, hy - 1, HeroBlade);
                Blade(canvas, rx, ry, meet - 4, ry, RivalBlade);
                break;
        }
    }

    protected override void DrawLights(PixelCanvas canvas)
    {
        if (this.Dueling)
        {
            var meet = (this.Bounds(this.hero).X + 7 + this.Bounds(this.rival).X) / 2;
            canvas.Glow(meet - 2, Floor - 14, 3, HeroBlade, 0.12);
            canvas.Glow(meet + 2, Floor - 14, 3, RivalBlade, 0.12);
        }
        else
        {
            foreach (var (actor, colour, side) in new[] { (this.hero, HeroBlade, 1), (this.rival, RivalBlade, -1) })
            {
                if (Sparring(actor))
                {
                    var (x, y, _, _) = this.Bounds(actor);
                    canvas.Glow(x + 4 + side * 6, y + 2, 4, colour, 0.18);
                }
            }
        }
        // The hanging lamps at night, the engines warming, the sage's crystal.
        if (this.IsNight || Sky.Twilight(this.Hour) > 0.3)
        {
            for (var x = 20; x < this.mouthX; x += 40)
                canvas.Glow(x, Ceiling + 6, 7, 0xFFFFE6B0, 0.25);
        }
        if (this.pilot.IsHidden)
            canvas.Glow(this.shipX - 1, Floor - 10, 3, 0xFF6EC8FF, 0.35);
        if (!this.sage.IsMoving && this.sage.Doing?.Extra != null)
        {
            var (sx, sy, _, _) = this.Bounds(this.sage);
            canvas.Glow(sx + 8, sy - 3, 2, 0xFF9FE8FF, 0.3);
        }
    }

    protected override void Happen(double seconds)
    {
        // Sparks where the blades meet, once a clash.
        var move = this.Move;
        if (this.Dueling && move != this.lastMove && move is 1 or 3)
        {
            var meet = (this.Bounds(this.hero).X + 7 + this.Bounds(this.rival).X) / 2;
            var y = Floor - (move == 1 ? 15 : 10);
            for (var i = 0; i < 3; i++)
                this.Add(new Visitor("spark", Sprites.Sparkle) { X = meet - 1, Y = y, Vx = this.Between(-14, 14), Vy = this.Between(-16, -4), Gravity = 40, Life = 0.45, Shines = true });
        }
        this.lastMove = move;

        // Two fighters streak past the hangar's mouth, the second firing bolts at the first.
        if (this.Count("chase") == 0 && this.Chance(6, seconds))
        {
            var (left, right) = (this.mouthX, this.Width - 3);
            var y = this.Between(Ceiling + 6, Floor - 18);
            this.Add(new Visitor("chase")
            {
                X = right + 2, Y = y, Vx = -22, Life = (right - left + 20) / 22d,
                Paint = (c, v, time) =>
                {
                    void Ship(int sx, int sy, uint body)
                    {
                        if (sx > left && sx < right - 3)
                        {
                            c.Fill(sx, sy, 4, 1, body);
                            c.Set(sx + 4, sy, 0xFF6EC8FF);
                            c.Set(sx + 2, sy - 1, body);
                            c.Set(sx + 2, sy + 1, body);
                        }
                    }
                    var (lead, chaser) = ((int)v.X, (int)v.X + 12);
                    Ship(lead, (int)v.Y, 0xFFCDD2DA);
                    Ship(chaser, (int)v.Y + 2, 0xFF8C93A0);
                    var bolt = chaser - 3 - (int)(time * 40) % 8;
                    if ((int)(time * 5) % 2 == 0 && bolt > left && bolt < right - 2)
                        c.Fill(bolt, (int)v.Y + 1, 2, 1, (int)(time * 2) % 2 == 0 ? 0xFFFF3B3B : 0xFF3BFF6A);
                }
            });
        }

        // Sparks from the pilot's work on the ship.
        if (!this.pilot.IsMoving && this.pilot.Doing?.Name == "fix" && this.Count("weld") < 4 && this.Chance(1200, seconds))
        {
            this.Add(new Visitor("weld", Sprites.Sparkle)
            {
                X = this.shipX + 8, Y = Floor - 12, Vx = this.Between(-6, 6), Vy = -10, Gravity = 30, Life = 0.6, Shines = true
            });
        }
    }
}
