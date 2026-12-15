namespace Notcho.Pixels;

/// <summary>
/// A campsite by a pond: a camper who fishes by day, sits by the fire and toasts marshmallows in the evening and sleeps
/// in the tent at night, and a frog on the bank. Fish leap, ducks paddle across, butterflies by day, fireflies and
/// shooting stars at night, and the fire lights it all up after dark.
/// </summary>
sealed class CampScene : PixelScene
{
    const int Horizon = 34;
    const int CamperGround = 50;
    const int PondY = 48;
    const uint Hills = 0xFF3D6B5A;
    const uint Pines = 0xFF2E5A44;
    const uint Grass = 0xFF6DBE5E;
    const uint GrassDark = 0xFF57A24C;
    const uint FireLight = 0xFFFFB45A;

    readonly Actor camper;
    readonly Actor frog;
    int tentX;
    int fireX;
    int pondLeft;
    int pondRight;

    public CampScene(int seed) : base(seed)
    {
        var look = PersonLook.Dressed('g', 'h', 'B');
        this.camper = new Actor("camper", look.Walk, 8, CamperGround);
        this.frog = new Actor("frog", [Sprites.FrogSit, Sprites.FrogHop], 5, 53);
        this.camper.Acts =
        [
            new Act("wander", [look.Stand]) { MinSeconds = 1, MaxSeconds = 4, Weight = _ => 2 },
            new Act("fire", [look.Sit]) { Spot = () => this.fireX - 10, FacesLeft = false, MinSeconds = 15, MaxSeconds = 40, Weight = During(17, 23, 4, 1) },
            new Act("roast", [look.Roast]) { Spot = () => this.fireX - 9, FacesLeft = false, MinSeconds = 10, MaxSeconds = 25, Weight = During(18, 23, 3, 0.3) },
            new Act("fish", [look.Sit]) { Spot = () => this.pondLeft - 6, FacesLeft = false, MinSeconds = 20, MaxSeconds = 60, Weight = During(6, 19, 3, 0.5), Extra = this.FishingLine },
            new Act("wave", [look.Wave, look.Stand]) { Fps = 3, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.5 },
            new Act("hum", [look.Stand, look.Step]) { Fps = 4, Bounces = true, Bubble = Sprites.Note, MinSeconds = 4, MaxSeconds = 8, Weight = _ => 0.5 },
            new Act("tent", [look.Stand]) { Spot = () => this.tentX + 12, Hidden = true, MinSeconds = 60, MaxSeconds = 240, Weight = During(23, 7, 12, 0.3) },
        ];
        this.frog.Acts =
        [
            new Act("sit", [Sprites.FrogSit]) { MinSeconds = 5, MaxSeconds = 15, Weight = _ => 3 },
            new Act("croak", [Sprites.FrogSit]) { Bubble = Sprites.Note, MinSeconds = 2, MaxSeconds = 3, Weight = _ => 1 },
        ];
        this.Actors.Add(this.camper);
        this.Actors.Add(this.frog);
    }

    public override PixelTheme Theme => PixelTheme.Camp;

    protected override void Layout()
    {
        this.tentX = 6;
        this.pondLeft = Math.Max(70, (int)(this.Width * 0.62));
        this.pondRight = this.Width - 4;
        this.fireX = Math.Min(Math.Max((int)(this.Width * 0.4), this.tentX + 44), this.pondLeft - 18);
        this.camper.MinX = 6;
        this.camper.MaxX = this.pondLeft - 5;
        this.frog.MinX = this.pondLeft - 16;
        this.frog.MaxX = this.pondLeft - 3;
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        Sky.Fill(canvas, 0, 0, this.Width, Horizon, this.Hour);
        Sky.Bodies(canvas, 0, 0, this.Width, Horizon - 12, this.Hour, this.Width);

        // Rolling hills, then a line of pines in front of them.
        for (var x = 0; x < this.Width; x++)
        {
            var top = (int)Math.Round(25 + 3 * Math.Sin(x / 13d) + 2 * Math.Sin(x / 5.3));
            canvas.Fill(x, top, 1, Horizon - top, Hills);
        }
        for (var x = 3; x < this.Width; x += 9 + Sky.Hash(x, 3) % 7)
        {
            var height = 8 + Sky.Hash(x, 5) % 5;
            for (var row = 0; row < height; row++)
            {
                var half = row / 2;
                canvas.Fill(x - half, Horizon + 1 - height + row, half * 2 + 1, 1, Pines);
            }
        }

        // The grass, with tufts.
        canvas.Fill(0, Horizon, this.Width, Height - Horizon, Grass);
        for (var y = Horizon; y < Height; y++)
        {
            for (var x = 0; x < this.Width; x++)
            {
                if (Sky.Hash(x, y) % 13 == 0)
                    canvas.Set(x, y, GrassDark);
            }
        }

        this.DrawPond(canvas);
        this.DrawTent(canvas);

        // The fire's ring of stones and its logs; the flames are drawn with the lights.
        canvas.Fill(this.fireX - 5, 49, 11, 2, 'c');
        canvas.Fill(this.fireX - 4, 50, 9, 1, 'C');
        canvas.Fill(this.fireX - 3, 47, 7, 2, 'n');
        canvas.Fill(this.fireX - 2, 48, 5, 1, 'N');
        // A log to sit on.
        canvas.Fill(this.fireX - 16, 47, 10, 3, 'n');
        canvas.Fill(this.fireX - 16, 47, 1, 3, 'l');
    }

    void DrawPond(PixelCanvas canvas)
    {
        var middle = (this.pondLeft + this.pondRight) / 2d;
        var reach = (this.pondRight - this.pondLeft) / 2d;
        for (var y = PondY - 5; y <= PondY + 5; y++)
        {
            var across = reach * Math.Sqrt(Math.Max(0, 1 - Math.Pow((y - PondY) / 5.5, 2)));
            var left = (int)Math.Round(middle - across);
            var width = (int)Math.Round(across * 2);
            canvas.Fill(left, y, width, 1, 'T');
            canvas.Fill(left + 2, y, Math.Max(0, width - 4), 1, 't');
        }
        // Glints on the water that come and go.
        for (var x = this.pondLeft + 4; x < this.pondRight - 4; x += 3)
        {
            var y = PondY - 3 + Sky.Hash(x, 1) % 7;
            if (Math.Sin(this.Time * 1.3 + x) > 0.85)
                canvas.Fill(x, y, 2, 1, 'w');
        }
        // A lily pad, and reeds at the edge.
        canvas.Fill((int)middle + 6, PondY + 1, 4, 2, 'g');
        foreach (var x in new[] { this.pondLeft + 1, this.pondLeft + 3, this.pondRight - 2 })
            canvas.Fill(x, PondY - 9 + Sky.Hash(x, 9) % 3, 1, 8, 'G');
    }

    void DrawTent(PixelCanvas canvas)
    {
        var x = this.tentX;
        const int top = 30;
        const int bottom = 50;
        for (var y = top; y < bottom; y++)
        {
            var half = (y - top) * 12 / (bottom - top);
            canvas.Fill(x + 12 - half, y, half, 1, 'o');
            canvas.Fill(x + 12, y, half + 1, 1, 'O');
        }
        // The door, and the guy ropes.
        for (var y = 40; y < bottom; y++)
        {
            var half = (y - 40) * 4 / (bottom - 40);
            canvas.Fill(x + 12 - half, y, half * 2 + 1, 1, 'N');
        }
        canvas.Line(x + 12, top, x - 2, bottom, Ink.Of('c'));
        canvas.Line(x + 12, top, x + 27, bottom, Ink.Of('c'));
    }

    /// <summary>The rod from the camper's hands, and the line down to a float bobbing on the pond.</summary>
    void FishingLine(PixelCanvas canvas, int x, int y, double time)
    {
        var handX = x + 7;
        var handY = y + 6;
        var tipX = handX + 9;
        var tipY = y - 3;
        canvas.Line(handX, handY, tipX, tipY, Ink.Of('n'));
        var floatX = Math.Min(tipX + 5, this.pondRight - 4);
        var floatY = PondY - 2 + (Math.Sin(time * 2.5) > 0.6 ? 1 : 0);
        canvas.Line(tipX, tipY, floatX, floatY, 0xFFD8D8D8);
        canvas.Set(floatX, floatY, 'r');
        canvas.Set(floatX, floatY + 1, 'w');
    }

    bool InTent => !this.camper.IsMoving && this.camper.Doing?.Hidden == true;

    protected override void DrawLights(PixelCanvas canvas)
    {
        Sky.Stars(canvas, 0, 0, this.Width, 22, this.Hour, this.Time);
        var flame = (int)(this.Time * 6) % 2 == 0 ? Sprites.FlameA : Sprites.FlameB;
        if (this.IsNight || Sky.Twilight(this.Hour) > 0.3)
            canvas.Glow(this.fireX, 45, 20, FireLight, 0.4);
        canvas.Draw(flame, this.fireX - 2, 42);
        // A lantern in the tent while the camper's in it, after dark.
        if (this.InTent && this.IsNight)
            canvas.Glow(this.tentX + 12, 44, 7, 0xFFFFE08A, 0.45);
    }

    protected override void Happen(double seconds)
    {
        var pondWidth = this.pondRight - this.pondLeft;

        // A fish leaps out of the pond and back.
        if (this.Count("fish") == 0 && this.Chance(12, seconds))
        {
            var toLeft = this.Rng.Next(2) == 0;
            this.Add(new Visitor("fish", Sprites.Fish)
            {
                X = this.pondLeft + 8 + this.Rng.Next(Math.Max(1, pondWidth - 20)), Y = PondY - 2, Vy = -26, Gravity = 56, Vx = toLeft ? -7 : 7,
                Life = 0.9, FacesLeft = toLeft
            });
        }

        // A duck paddles across, by day.
        if (this.IsDay && this.Count("duck") == 0 && this.Chance(3, seconds))
            this.Add(new Visitor("duck", Sprites.Duck) { X = this.pondLeft + 3, Y = PondY - 3, Vx = 4, Life = (pondWidth - 12) / 4d, Fps = 1 });

        // Butterflies by day, over the grass.
        if (this.IsDay && this.Count("butterfly") < 2 && this.Chance(8, seconds))
        {
            var fromLeft = this.Rng.Next(2) == 0;
            this.Add(new Visitor("butterfly", Sprites.ButterflyOpen, Sprites.ButterflyShut)
            {
                X = fromLeft ? -3 : this.Width + 1, Y = this.Between(30, 42), Vx = fromLeft ? 7 : -7, Vy = this.Between(-1, 1), Fps = 6
            });
        }

        // Fireflies after dark, drifting and blinking.
        if (this.IsNight && this.Count("firefly") < 7 && this.Chance(120, seconds))
        {
            var phase = this.Rng.NextDouble() * 6;
            this.Add(new Visitor("firefly")
            {
                X = this.Between(4, this.Width - 4), Y = this.Between(30, 50), Vx = this.Between(-2, 2), Vy = this.Between(-1, 1), Life = this.Between(8, 16), Shines = true,
                Paint = (c, v, time) =>
                {
                    if (Math.Sin(time * 2 + phase) > 0)
                    {
                        c.Glow((int)v.X, (int)v.Y, 2, 0xFFF6FF8A, 0.5);
                        c.Set((int)v.X, (int)v.Y, 0xFFF6FF8A);
                    }
                }
            });
        }

        // A shooting star, at night.
        if (this.IsNight && this.Count("star") == 0 && this.Chance(6, seconds))
        {
            this.Add(new Visitor("star")
            {
                X = this.Between(0, this.Width * 0.7), Y = this.Between(1, 8), Vx = 60, Vy = 18, Life = 0.7, Shines = true,
                Paint = (c, v, _) =>
                {
                    for (var i = 0; i < 4; i++)
                        c.Set((int)v.X - i * 3, (int)v.Y - i, i == 0 ? 0xFFFFFFFF : 0xFFBFD4FF);
                }
            });
        }

        // Smoke from the fire, a wisp at a time.
        if (this.Count("smoke") < 6 && this.Chance(2400, seconds))
        {
            this.Add(new Visitor("smoke")
            {
                X = this.fireX + this.Between(-1, 1), Y = 40, Vy = -5, Vx = this.Between(-1, 1.5), Life = 3,
                Paint = (c, v, _) => c.Set((int)v.X, (int)v.Y, Ink.Mix(0xFFB0B0B0, 0xFF707070, v.Age / 3))
            });
        }
    }
}
