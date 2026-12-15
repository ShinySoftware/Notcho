namespace Notcho.Pixels;

/// <summary>
/// A little town street: someone walking their dog, a neighbour who sits on the bench and waters the planter, pigeons
/// pecking at the pavement, buses and cars along the road, birds overhead, the odd shower and a balloon let go. The
/// shop windows light up at night.
/// </summary>
sealed class TownScene : PixelScene
{
    const int Skyline = 40;
    const int Kerb = 47;
    const int PeopleGround = 46;
    const uint Pavement = 0xFFB9B6AE;
    const uint PavementSeam = 0xFFA09D96;
    const uint Road = 0xFF4A4D57;
    const uint Glass = 0xFF9FC6E0;
    const uint Lit = 0xFFFFD27A;
    const uint Rain = 0xFF9CC3E6;

    static readonly uint[] Walls = [0xFFC0605A, 0xFFD9A35B, 0xFF7FA6A0, 0xFFB8A2C8, 0xFFE0D2B0, 0xFF8FA4C8];

    readonly Actor walker;
    readonly Actor dog;
    readonly Actor neighbour;
    readonly Actor[] pigeons;
    readonly List<Building> buildings = [];
    readonly List<int> lamps = [];
    int benchX;
    int treeX;
    double raining;

    sealed record Building(int X, int Width, int Top, uint Colour, bool Shop, int Seed);

    public TownScene(int seed) : base(seed)
    {
        var walkerLook = PersonLook.Dressed('b', 'h', 'N');
        var neighbourLook = PersonLook.Dressed('u', 'a', 'B');
        this.walker = new Actor("walker", walkerLook.Walk, 9, PeopleGround);
        this.dog = new Actor("dog", [Sprites.DogWalkA, Sprites.DogWalkB], 11, PeopleGround + 1);
        this.neighbour = new Actor("neighbour", neighbourLook.Walk, 8, PeopleGround);
        this.pigeons =
        [
            new Actor("pigeon", [Sprites.PigeonStand, Sprites.PigeonPeck], 6, PeopleGround),
            new Actor("pigeon", [Sprites.PigeonStand, Sprites.PigeonPeck], 6, PeopleGround - 1)
        ];

        this.walker.Acts =
        [
            new Act("stroll", [walkerLook.Stand]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 3 },
            new Act("shop", [walkerLook.Stand]) { Spot = () => this.AShop(), MinSeconds = 3, MaxSeconds = 6, Weight = During(9, 19, 1.2, 0.2) },
            new Act("bench", [walkerLook.Sit]) { Spot = () => this.benchX, FacesLeft = false, MinSeconds = 10, MaxSeconds = 30, Weight = _ => 0.8 },
            new Act("wave", [walkerLook.Wave, walkerLook.Stand]) { Fps = 3, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.5 },
        ];
        this.dog.Acts =
        [
            new Act("heel", [Sprites.DogSit]) { Spot = () => this.walker.X + (this.walker.FacesLeft ? 10 : -10), MinSeconds = 2, MaxSeconds = 4, Weight = _ => 5 },
            new Act("sniff", [Sprites.DogSniff, Sprites.DogWalkA]) { Fps = 3, MinSeconds = 3, MaxSeconds = 6, Weight = _ => 1.5 },
            new Act("sit", [Sprites.DogSit]) { MinSeconds = 3, MaxSeconds = 8, Weight = _ => 1 },
        ];
        this.neighbour.Acts =
        [
            new Act("stroll", [neighbourLook.Stand]) { MinSeconds = 1, MaxSeconds = 4, Weight = _ => 2 },
            new Act("bench", [neighbourLook.Sit]) { Spot = () => this.benchX + 4, FacesLeft = false, MinSeconds = 15, MaxSeconds = 45, Weight = _ => 1.5 },
            new Act("water", [neighbourLook.WaterA, neighbourLook.WaterB]) { Spot = () => this.treeX - 7, FacesLeft = false, MinSeconds = 4, MaxSeconds = 7, Weight = During(7, 11, 1.5, 0.2) },
            new Act("wave", [neighbourLook.Wave, neighbourLook.Stand]) { Fps = 3, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.6 },
            new Act("hum", [neighbourLook.Stand]) { Bubble = Sprites.Note, MinSeconds = 3, MaxSeconds = 6, Weight = _ => 0.5 },
        ];
        foreach (var pigeon in this.pigeons)
        {
            pigeon.Acts =
            [
                new Act("peck", [Sprites.PigeonPeck, Sprites.PigeonStand]) { Fps = 3, MinSeconds = 4, MaxSeconds = 10, Weight = _ => 3 },
                new Act("hop", [Sprites.PigeonStand]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 1 },
            ];
        }

        this.Actors.Add(this.walker);
        this.Actors.Add(this.dog);
        this.Actors.Add(this.neighbour);
        this.Actors.AddRange(this.pigeons);
    }

    public override PixelTheme Theme => PixelTheme.Town;

    protected override void Layout()
    {
        this.buildings.Clear();
        var x = 0;
        var index = 0;
        while (x < this.Width)
        {
            var hash = Sky.Hash(index, 7);
            var width = 24 + hash % 14;
            this.buildings.Add(new Building(x, width, 8 + hash % 14, Walls[hash % Walls.Length], index % 2 == 1, hash));
            x += width + 1;
            index++;
        }
        this.lamps.Clear();
        for (var lamp = 34; lamp < this.Width - 4; lamp += 72)
            this.lamps.Add(lamp);
        this.treeX = Math.Max(20, (int)(this.Width * 0.3));
        this.benchX = Math.Max(this.treeX + 20, (int)(this.Width * 0.58));
        foreach (var actor in new[] { this.walker, this.dog, this.neighbour }.Concat(this.pigeons))
        {
            actor.MinX = 6;
            actor.MaxX = this.Width - 6;
        }
    }

    /// <summary>The middle of a shop front, picked at random.</summary>
    double AShop()
    {
        var shops = this.buildings.Where(b => b.Shop && b.X + b.Width < this.Width).ToList();
        if (shops.Count == 0)
            return this.Between(6, this.Width - 6);
        var shop = shops[this.Rng.Next(shops.Count)];
        return shop.X + shop.Width / 2d;
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        Sky.Fill(canvas, 0, 0, this.Width, Skyline, this.Hour);
        Sky.Bodies(canvas, 0, 0, this.Width, Skyline - 10, this.Hour, this.Width);

        foreach (var building in this.buildings)
            this.DrawBuilding(canvas, building, lit: false);

        // The pavement, the kerb and the road with its lane markings.
        canvas.Fill(0, Skyline, this.Width, Kerb - Skyline, Pavement);
        for (var x = 5; x < this.Width; x += 10)
            canvas.Fill(x, Skyline, 1, Kerb - Skyline, PavementSeam);
        canvas.Fill(0, Kerb, this.Width, 1, 'C');
        canvas.Fill(0, Kerb + 1, this.Width, Height - Kerb - 1, Road);
        for (var x = 0; x < this.Width; x += 10)
            canvas.Fill(x, 52, 5, 1, 'w');

        this.DrawTree(canvas);
        this.DrawBench(canvas);
        foreach (var lamp in this.lamps)
        {
            canvas.Fill(lamp, 22, 1, Kerb - 22, 'C');
            canvas.Fill(lamp - 1, 21, 3, 1, 'C');
            canvas.Fill(lamp - 1, 22, 3, 1, 'm');
        }
    }

    void DrawBuilding(PixelCanvas canvas, Building b, bool lit)
    {
        if (!lit)
        {
            canvas.Fill(b.X, b.Top, b.Width, Skyline - b.Top, b.Colour);
            canvas.Fill(b.X, b.Top, b.Width, 1, Ink.Mix(b.Colour, 0xFF000000, 0.35));
            canvas.Fill(b.X - 1, b.Top - 1, b.Width + 2, 1, Ink.Mix(b.Colour, 0xFF000000, 0.5));
        }
        // Windows in rows down to the shop front, each lit or not at night on its own.
        var bottom = b.Shop ? 28 : 33;
        var row = 0;
        for (var y = b.Top + 4; y + 3 <= bottom; y += 7)
        {
            var column = 0;
            for (var x = b.X + 3; x + 3 <= b.X + b.Width - 2; x += 7)
            {
                var on = Sky.Hash(b.Seed + column, row + (int)(this.Time / 45)) % 3 != 0;
                if (!lit)
                    canvas.Fill(x, y, 4, 4, Glass);
                else if (on)
                    canvas.Fill(x, y, 4, 4, Lit);
                column++;
            }
            row++;
        }
        if (lit)
        {
            if (b.Shop)
                canvas.Fill(b.X + 3, 33, b.Width - 12, 6, Lit);
            return;
        }
        // A door, and for a shop an awning over its window.
        canvas.Fill(b.X + b.Width - 7, 33, 4, 7, 'N');
        if (b.Shop)
        {
            canvas.Fill(b.X + 3, 33, b.Width - 12, 6, Glass);
            for (var x = b.X + 1; x < b.X + b.Width - 1; x++)
                canvas.Fill(x, 29, 1, 3, (x / 2) % 2 == 0 ? 'r' : 'w');
        }
    }

    void DrawTree(PixelCanvas canvas)
    {
        var x = this.treeX;
        canvas.Fill(x - 4, 41, 9, 4, 'C');
        canvas.Fill(x - 3, 41, 7, 1, 'N');
        canvas.Fill(x, 28, 1, 13, 'N');
        for (var dy = -6; dy <= 6; dy++)
        {
            for (var dx = -7; dx <= 7; dx++)
            {
                if (dx * dx + dy * dy * 2 <= 50)
                    canvas.Set(x + dx, 26 + dy, Sky.Hash(dx + 20, dy + 20) % 4 == 0 ? 'G' : 'g');
            }
        }
    }

    void DrawBench(PixelCanvas canvas)
    {
        var x = this.benchX;
        canvas.Fill(x - 2, 38, 14, 2, 'n');
        canvas.Fill(x - 2, 43, 14, 1, 'n');
        canvas.Fill(x - 1, 44, 1, 3, 'C');
        canvas.Fill(x + 10, 44, 1, 3, 'C');
    }

    protected override void DrawLights(PixelCanvas canvas)
    {
        Sky.Stars(canvas, 0, 0, this.Width, 18, this.Hour, this.Time);
        if (!this.IsNight)
            return;
        foreach (var building in this.buildings)
            this.DrawBuilding(canvas, building, lit: true);
        foreach (var lamp in this.lamps)
        {
            canvas.Glow(lamp, 24, 14, Lit, 0.3);
            canvas.Fill(lamp - 1, 22, 3, 1, 0xFFFFF2B0);
        }
    }

    protected override void Happen(double seconds)
    {
        // A bus or a car along the road, one way or the other.
        if (this.Count("bus") == 0 && this.Chance(6, seconds))
            this.Vehicle("bus", 30, 10, 'y', 20);
        if (this.Count("car") == 0 && this.Chance(14, seconds))
            this.Vehicle("car", 15, 6, "rbgo"[this.Rng.Next(4)], 34);

        // Birds over the rooftops by day.
        if (this.IsDay && this.Count("flock") == 0 && this.Chance(5, seconds))
        {
            var fromLeft = this.Rng.Next(2) == 0;
            for (var i = 0; i < 3; i++)
            {
                this.Add(new Visitor("flock", Sprites.BirdUp, Sprites.BirdDown)
                {
                    X = fromLeft ? -8 - i * 9 : this.Width + 2 + i * 9, Y = 4 + i * 3 % 7, Vx = fromLeft ? 14 : -14, Fps = 5, FacesLeft = !fromLeft
                });
            }
        }

        // A balloon someone let go of, now and then.
        if (this.IsDay && this.Count("balloon") == 0 && this.Chance(1.5, seconds))
            this.Add(new Visitor("balloon", Sprites.Balloon) { X = this.Between(10, this.Width - 10), Y = 34, Vy = -5, Vx = 2 });

        // A passing shower.
        if (this.raining <= 0 && this.Chance(1, seconds))
            this.raining = this.Between(25, 50);
        if (this.raining > 0)
        {
            this.raining -= seconds;
            // About a drop a second for every five pixels across, the fraction made up by chance.
            var expected = this.Width / 5d * seconds;
            var drops = (int)expected + (this.Rng.NextDouble() < expected - Math.Floor(expected) ? 1 : 0);
            for (var i = 0; i < drops; i++)
            {
                this.Add(new Visitor("rain")
                {
                    X = this.Between(0, this.Width), Y = -2, Vy = 60, Vx = -6, InFront = true, Life = this.Between(0.75, 0.9),
                    Paint = (c, v, _) =>
                    {
                        c.Set((int)v.X, (int)v.Y, Rain);
                        c.Set((int)v.X, (int)v.Y + 1, Rain);
                    }
                });
            }
        }
    }

    void Vehicle(string kind, int length, int height, char colour, double speed)
    {
        var fromLeft = this.Rng.Next(2) == 0;
        var body = Ink.Of(colour);
        this.Add(new Visitor(kind)
        {
            X = fromLeft ? -length - 2 : this.Width + 2, Y = Height - 2 - height, Vx = fromLeft ? speed : -speed, InFront = true,
            Paint = (c, v, time) =>
            {
                var x = (int)Math.Round(v.X);
                var y = (int)Math.Round(v.Y);
                c.Fill(x, y + (kind == "car" ? 2 : 0), length, height - (kind == "car" ? 2 : 0), body);
                if (kind == "car")
                {
                    c.Fill(x + 3, y, length - 6, 2, body);
                    c.Fill(x + 4, y + 1, length - 8, 2, 0xFF9FC6E0);
                }
                else
                {
                    for (var wx = x + 2; wx + 3 < x + length - 1; wx += 5)
                        c.Fill(wx, y + 2, 4, 3, 0xFF9FC6E0);
                    c.Fill(x, y + height - 3, length, 1, Ink.Mix(body, 0xFF000000, 0.3));
                }
                foreach (var wheel in new[] { x + 3, x + length - 5 })
                    c.Fill(wheel, y + height - 1, 3, 2, 'k');
            }
        });
    }
}
