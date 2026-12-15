namespace Notcho.Pixels;

/// <summary>
/// A cosy room: someone who works at the desk by day, reads in the evening, waters the plant and sleeps at night, and
/// a cat that naps on the rug, sits on the window sill and chases the odd mouse. The window shows the sky by the hour,
/// and the clock on the wall the real time.
/// </summary>
sealed class RoomScene : PixelScene
{
    const int Wall = 40;
    const int PersonGround = 50;
    const int CatGround = 53;
    const int WindowTop = 7;
    const int WindowWidth = 24;
    const int WindowHeight = 17;
    const uint WallPaper = 0xFFE3CFAE;
    const uint WallStripe = 0xFFD9C29E;
    const uint Floor = 0xFFB98552;
    const uint FloorSeam = 0xFF9A6A3E;
    const uint LampLight = 0xFFFFD98A;

    readonly Actor person;
    readonly Actor cat;
    int windowX;
    int plantX;
    int deskX;
    int bedX;
    int rugX;

    public RoomScene(int seed) : base(seed)
    {
        var look = PersonLook.Dressed('r', 'h', 'B');
        this.person = new Actor("person", look.Walk, 10, PersonGround);
        this.cat = new Actor("cat", [Sprites.CatWalkA, Sprites.CatWalkB], 12, CatGround);
        this.person.Acts =
        [
            new Act("wander", [look.Stand]) { MinSeconds = 1, MaxSeconds = 4, Weight = _ => 2 },
            new Act("work", [look.Sit, look.Type]) { Fps = 3, Spot = () => this.deskX + 2, FacesLeft = false, MinSeconds = 20, MaxSeconds = 60, Weight = During(9, 18, 4, 1.2) },
            new Act("read", [look.Read]) { Spot = () => this.deskX + 2, FacesLeft = false, MinSeconds = 20, MaxSeconds = 50, Weight = During(18, 23, 3, 1) },
            new Act("water", [look.WaterA, look.WaterB]) { Spot = () => this.plantX - 7, FacesLeft = false, MinSeconds = 4, MaxSeconds = 7, Weight = During(7, 11, 1.2, 0.3) },
            new Act("gaze", [look.Stand]) { Spot = () => this.windowX + WindowWidth / 2, MinSeconds = 4, MaxSeconds = 8, Weight = _ => 0.6 },
            new Act("dance", [look.Stand, look.Step]) { Fps = 4, Bounces = true, Bubble = Sprites.Note, MinSeconds = 5, MaxSeconds = 10, Weight = _ => 0.6 },
            new Act("wave", [look.Wave, look.Stand]) { Fps = 3, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.4 },
            new Act("sleep", [look.Asleep]) { Spot = () => this.bedX + 9, FacesLeft = false, Lift = 6, Bubble = Sprites.Sleepy, MinSeconds = 60, MaxSeconds = 240, Weight = During(23, 7, 14, 0.15) },
        ];
        this.cat.Acts =
        [
            new Act("wander", [Sprites.CatSit]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 2 },
            new Act("nap", [Sprites.CatCurled]) { Spot = () => this.rugX, Bubble = Sprites.Sleepy, MinSeconds = 30, MaxSeconds = 90, Weight = During(12, 17, 3, 1.5) },
            new Act("groom", [Sprites.CatGroom, Sprites.CatSit]) { Fps = 2, MinSeconds = 5, MaxSeconds = 10, Weight = _ => 1 },
            new Act("sill", [Sprites.CatSit]) { Spot = () => this.windowX + WindowWidth / 2, FacesLeft = true, Lift = CatGround - 7 - (WindowTop + WindowHeight + 2), MinSeconds = 10, MaxSeconds = 30, Weight = _ => 1.2 },
        ];
        this.Actors.Add(this.person);
        this.Actors.Add(this.cat);
    }

    public override PixelTheme Theme => PixelTheme.Room;

    protected override void Layout()
    {
        this.windowX = Math.Max(20, (int)(this.Width * 0.18));
        this.plantX = this.windowX + WindowWidth + 8;
        this.bedX = this.Width - 34;
        this.deskX = Math.Min(Math.Max((int)(this.Width * 0.52), this.plantX + 14), this.bedX - 26);
        this.rugX = (this.plantX + this.deskX) / 2;
        this.person.MinX = 6;
        this.person.MaxX = this.Width - 6;
        this.cat.MinX = 6;
        this.cat.MaxX = this.Width - 6;
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        // The wall, papered in stripes, and the skirting board.
        canvas.Fill(0, 0, this.Width, Wall, WallPaper);
        for (var x = 2; x < this.Width; x += 6)
            canvas.Fill(x, 0, 1, Wall, WallStripe);
        canvas.Fill(0, Wall - 2, this.Width, 2, 'n');

        // The floorboards.
        canvas.Fill(0, Wall, this.Width, Height - Wall, Floor);
        for (var y = Wall + 3; y < Height; y += 4)
        {
            canvas.Fill(0, y, this.Width, 1, FloorSeam);
            for (var x = (y * 7) % 23; x < this.Width; x += 23)
                canvas.Fill(x, y - 3, 1, 3, FloorSeam);
        }

        this.DrawShelf(canvas);
        this.DrawWindow(canvas);
        this.DrawPlant(canvas);
        this.DrawClock(canvas);
        this.DrawDesk(canvas);
        this.DrawBed(canvas);

        // The rug, in front of everything on the wall.
        canvas.Fill(this.rugX - 13, 50, 26, 4, 'u');
        canvas.Fill(this.rugX - 12, 51, 24, 2, 'p');
        canvas.Fill(this.rugX - 10, 51, 20, 2, 'u');
    }

    void DrawShelf(PixelCanvas canvas)
    {
        if (this.windowX < 20)
            return;
        canvas.Fill(3, 14, 12, 26, 'N');
        canvas.Fill(4, 15, 10, 24, 'n');
        char[] books = ['r', 'b', 'g', 'y', 'u', 'o', 'b', 'r', 'g'];
        foreach (var shelf in new[] { 15, 22, 29 })
        {
            for (var i = 0; i < 4; i++)
                canvas.Fill(5 + i * 2, shelf + 1 + (i % 2), 2, 5 - (i % 2), books[(shelf + i) % books.Length]);
            canvas.Fill(4, shelf + 6, 10, 1, 'N');
        }
    }

    void DrawWindow(PixelCanvas canvas)
    {
        var x = this.windowX;
        canvas.Fill(x - 1, WindowTop - 1, WindowWidth + 2, WindowHeight + 2, 'w');
        Sky.Fill(canvas, x, WindowTop, WindowWidth, WindowHeight, this.Hour);
        Sky.Bodies(canvas, x, WindowTop, WindowWidth, WindowHeight, this.Hour, this.Width);
        canvas.Fill(x + WindowWidth / 2, WindowTop, 1, WindowHeight, 'w');
        canvas.Fill(x, WindowTop + WindowHeight / 2, WindowWidth, 1, 'w');
        // The sill.
        canvas.Fill(x - 3, WindowTop + WindowHeight + 1, WindowWidth + 6, 2, 'l');
        // Curtains, drawn back.
        canvas.Fill(x - 4, WindowTop - 2, 3, WindowHeight + 3, 'R');
        canvas.Fill(x + WindowWidth + 1, WindowTop - 2, 3, WindowHeight + 3, 'R');
        canvas.Fill(x - 5, WindowTop - 3, WindowWidth + 10, 1, 'N');
    }

    void DrawPlant(PixelCanvas canvas)
    {
        var x = this.plantX;
        canvas.Fill(x - 3, 37, 7, 6, 'O');
        canvas.Fill(x - 3, 37, 7, 1, 'n');
        // Leaves, a little higher every morning it's watered would be nice; for now, as they are.
        canvas.Fill(x, 26, 1, 11, 'G');
        foreach (var (dx, dy) in new[] { (-3, 28), (2, 27), (-4, 31), (2, 31), (-2, 34), (1, 34), (-1, 25) })
        {
            canvas.Fill(x + dx, dy, 3, 2, 'g');
            canvas.Set(x + dx + (dx < 0 ? 0 : 2), dy + 1, 'G');
        }
    }

    void DrawClock(PixelCanvas canvas)
    {
        var cx = this.deskX + 10;
        const int cy = 13;
        for (var a = 0; a < 360; a += 10)
        {
            var radians = a * Math.PI / 180;
            canvas.Set(cx + (int)Math.Round(Math.Cos(radians) * 4), cy + (int)Math.Round(Math.Sin(radians) * 4), 'N');
        }
        canvas.Fill(cx - 3, cy - 2, 7, 5, 'w');
        canvas.Fill(cx - 2, cy - 3, 5, 7, 'w');
        // The real time: the hour hand short, the minute hand long.
        var minutes = (this.Hour - Math.Floor(this.Hour)) * 60;
        var minuteAngle = minutes / 60 * 2 * Math.PI - Math.PI / 2;
        var hourAngle = (this.Hour % 12) / 12 * 2 * Math.PI - Math.PI / 2;
        canvas.Line(cx, cy, cx + (int)Math.Round(Math.Cos(minuteAngle) * 3), cy + (int)Math.Round(Math.Sin(minuteAngle) * 3), Ink.Of('k'));
        canvas.Line(cx, cy, cx + (int)Math.Round(Math.Cos(hourAngle) * 2), cy + (int)Math.Round(Math.Sin(hourAngle) * 2), Ink.Of('r'));
    }

    void DrawDesk(PixelCanvas canvas)
    {
        var x = this.deskX;
        // The chair, behind whoever sits on it.
        canvas.Fill(x - 4, 38, 2, 12, 'N');
        canvas.Fill(x - 4, 46, 9, 1, 'N');
        // The desk.
        canvas.Fill(x + 4, 44, 22, 2, 'n');
        canvas.Fill(x + 5, 46, 1, 5, 'N');
        canvas.Fill(x + 24, 46, 1, 5, 'N');
        // A laptop and a lamp on it.
        canvas.Fill(x + 9, 38, 7, 5, 'C');
        canvas.Fill(x + 10, 39, 5, 3, this.IsWorking ? 0xFF8FD3FF : Ink.Of('B'));
        canvas.Fill(x + 8, 43, 9, 1, 'c');
        canvas.Fill(x + 21, 36, 1, 8, 'C');
        canvas.Fill(x + 19, 33, 5, 3, 'y');
        canvas.Fill(x + 19, 43, 5, 1, 'C');
    }

    void DrawBed(PixelCanvas canvas)
    {
        var x = this.bedX;
        canvas.Fill(x, 36, 2, 15, 'N');
        canvas.Fill(x + 30, 42, 2, 9, 'N');
        canvas.Fill(x + 2, 43, 28, 3, 'w');
        canvas.Fill(x + 2, 46, 28, 2, 'n');
        canvas.Fill(x + 3, 41, 5, 2, 'm');
        // Made, while no one's in it.
        if (!this.IsAsleep)
            canvas.Fill(x + 8, 42, 22, 3, 'u');
    }

    bool IsAsleep => !this.person.IsMoving && this.person.Doing?.Name == "sleep";

    bool IsWorking => !this.person.IsMoving && this.person.Doing?.Name == "work";

    protected override void DrawLights(PixelCanvas canvas)
    {
        Sky.Stars(canvas, this.windowX, WindowTop, WindowWidth, WindowHeight, this.Hour, this.Time);
        if (this.IsNight && !this.IsAsleep)
        {
            canvas.Glow(this.deskX + 21, 36, 16, LampLight, 0.35);
            canvas.Fill(this.deskX + 19, 33, 5, 3, LampLight);
        }
        if (this.IsWorking)
            canvas.Glow(this.deskX + 12, 40, 6, 0xFF8FD3FF, 0.25);
    }

    protected override void Happen(double seconds)
    {
        // A mouse dashes across the floor, and the cat goes after it.
        if (this.Count("mouse") == 0 && this.Chance(3, seconds))
        {
            var fromLeft = this.Rng.Next(2) == 0;
            var mouse = new Visitor("mouse", Sprites.Mouse, Sprites.MouseStep)
            {
                X = fromLeft ? -6 : this.Width + 1, Y = CatGround - 3, Vx = fromLeft ? 30 : -30, FacesLeft = !fromLeft, Fps = 10
            };
            this.Add(mouse);
            this.cat.Chasing = () => mouse.IsGone(this.Width) ? null : mouse.X;
            this.cat.Bubble = Sprites.Surprise;
            this.cat.BubbleLeft = 2;
        }

        // A bird lands on the sill outside for a moment, by day.
        if (this.IsDay && this.Count("bird") == 0 && this.Chance(6, seconds))
        {
            this.Add(new Visitor("bird", Sprites.SongbirdSit)
            {
                X = this.windowX + 2 + this.Rng.Next(WindowWidth - 6), Y = WindowTop + WindowHeight - 3, Life = this.Between(5, 12), FacesLeft = this.Rng.Next(2) == 0
            });
        }

        // A shooting star across the window, at night.
        if (this.IsNight && this.Count("star") == 0 && this.Chance(6, seconds))
        {
            var left = this.windowX;
            this.Add(new Visitor("star")
            {
                X = left + this.Rng.Next(WindowWidth / 2), Y = WindowTop + 1, Vx = 30, Vy = 12, Life = 0.6, Shines = true,
                Paint = (c, v, _) =>
                {
                    for (var i = 0; i < 3; i++)
                    {
                        var px = (int)v.X - i * 2;
                        var py = (int)v.Y - i;
                        if (px >= left && px < left + WindowWidth && py >= WindowTop && py < WindowTop + WindowHeight)
                            c.Set(px, py, i == 0 ? 0xFFFFFFFF : 0xFFBFD4FF);
                    }
                }
            });
        }
    }
}
