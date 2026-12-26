namespace Notcho.Pixels;

/// <summary>
/// A starship's bridge, drawn for Notcho, with a crew of its own. A viewscreen with stars streaking past and a planet
/// drifting by, wall consoles of pastel bars on black either side of it, a rail across the raised back of the bridge, the
/// captain's chair on its step in the middle, the helm's console in front, and the science station at the side. The
/// captain (grey-bearded, in purple) sits in the chair, paces and looks out, and goes to their quarters at night; the helm
/// officer (teal) flies from behind the console; the science officer (gold, blue-skinned) works her station; and a boxy
/// robot trundles about and beeps. Ships and comets cross the screen, and the consoles glow through the night shift.
/// </summary>
sealed class StarshipScene : PixelScene
{
    const int Floor = 50;
    const int ScreenTop = 5;
    const int ScreenBottom = 27;
    const int RailY = 36;
    const uint Ceiling = 0xFF1A1D28;
    const uint Wall = 0xFF2A3042;
    const uint WallLight = 0xFF343B52;
    const uint Deck = 0xFF4A4F63;
    const uint DeckLine = 0xFF3E4255;
    const uint Carpet = 0xFF5A3D4E;
    const uint Space = 0xFF04060E;
    const uint ConsoleGlow = 0xFF7FD6FF;
    static readonly uint[] Bars = [0xFFFF9966, 0xFFFFCC99, 0xFFCC99CC, 0xFF9999FF, 0xFFFFCC66, 0xFFCC6666];

    readonly Actor captain;
    readonly Actor helm;
    readonly Actor science;
    readonly Actor robot;
    int chairX;
    int helmX;
    int scienceX;
    int doorX;
    int screenLeft;
    int screenRight;

    public StarshipScene(int seed) : base(seed)
    {
        var captainLook = SpaceLooks.Uniform('u', 'c', beard: true);
        var helmLook = SpaceLooks.Uniform('e', 'a');
        var scienceLook = SpaceLooks.Uniform('y', 'w', 'q', 'T');
        this.captain = new Actor("captain", captainLook.Walk, 7, Floor);
        this.helm = new Actor("helm", helmLook.Walk, 8, Floor);
        this.science = new Actor("science", scienceLook.Walk, 8, Floor);
        this.robot = new Actor("robot", [SpaceLooks.RobotA, SpaceLooks.RobotB], 6, Floor);
        this.captain.Acts =
        [
            new Act("chair", [captainLook.Sit]) { Spot = () => this.chairX, FacesLeft = false, Lift = 3, MinSeconds = 25, MaxSeconds = 70, Weight = During(7, 23, 6, 0.5) },
            new Act("pace", [captainLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 2 },
            new Act("look", [captainLook.Stand]) { Spot = () => (this.screenLeft + this.screenRight) / 2d - 10, FacesLeft = false, Bubble = Sprites.Wonder, MinSeconds = 5, MaxSeconds = 10, Weight = _ => 1 },
            new Act("orders", [captainLook.Wave, captainLook.Stand]) { Fps = 2, Spot = () => this.helmX - 12, FacesLeft = false, MinSeconds = 3, MaxSeconds = 6, Weight = _ => 0.8 },
            new Act("quarters", [captainLook.Stand]) { Spot = () => this.doorX, Hidden = true, MinSeconds = 60, MaxSeconds = 240, Weight = During(23, 6, 10, 0.1) },
        ];
        this.helm.Acts =
        [
            new Act("helm", [helmLook.Type, helmLook.Sit]) { Fps = 3, Spot = () => this.helmX, FacesLeft = false, MinSeconds = 25, MaxSeconds = 70, Weight = _ => 7 },
            new Act("stretch", [helmLook.Wave, helmLook.Stand]) { Fps = 2, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 0.6 },
            new Act("wander", [helmLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 0.8 },
            new Act("doze", [helmLook.Sit]) { Spot = () => this.helmX, FacesLeft = false, Bubble = Sprites.Sleepy, MinSeconds = 20, MaxSeconds = 60, Weight = During(2, 5, 4, 0) },
        ];
        this.science.Acts =
        [
            new Act("scan", [scienceLook.Stand, scienceLook.Wave]) { Fps = 1.5, Spot = () => this.scienceX - 7, FacesLeft = false, MinSeconds = 20, MaxSeconds = 50, Weight = _ => 5 },
            new Act("read", [scienceLook.Read]) { Spot = () => this.scienceX - 7, FacesLeft = false, MinSeconds = 10, MaxSeconds = 25, Weight = During(18, 23, 3, 0.6) },
            new Act("report", [scienceLook.Stand]) { Spot = () => this.chairX + 12, FacesLeft = true, MinSeconds = 3, MaxSeconds = 6, Weight = _ => 0.8 },
            new Act("wander", [scienceLook.Stand]) { MinSeconds = 2, MaxSeconds = 5, Weight = _ => 1 },
        ];
        this.robot.Acts =
        [
            new Act("roll", [SpaceLooks.RobotA]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 3 },
            new Act("beep", [SpaceLooks.RobotBeep, SpaceLooks.RobotA]) { Fps = 3, Bubble = Sprites.Note, MinSeconds = 2, MaxSeconds = 4, Weight = _ => 1 },
            new Act("charge", [SpaceLooks.RobotA]) { Spot = () => this.doorX + 12, Bubble = Sprites.Sleepy, MinSeconds = 30, MaxSeconds = 90, Weight = During(0, 6, 4, 0.2) },
        ];
        this.Actors.Add(this.captain);
        this.Actors.Add(this.helm);
        this.Actors.Add(this.science);
        this.Actors.Add(this.robot);
    }

    public override PixelTheme Theme => PixelTheme.Starship;

    protected override void Layout()
    {
        this.doorX = 9;
        var screenWidth = Math.Min(132, this.Width - 64);
        this.screenLeft = (this.Width - screenWidth) / 2;
        this.screenRight = this.screenLeft + screenWidth;
        this.chairX = this.Width / 2;
        this.helmX = Math.Max(this.doorX + 22, this.chairX - 30);
        this.scienceX = this.Width - 12;
        foreach (var actor in this.Actors)
        {
            actor.MinX = 6;
            actor.MaxX = this.Width - 6;
        }
    }

    protected override void DrawBack(PixelCanvas canvas)
    {
        // The ceiling with its strip of lights, and the wall.
        canvas.Fill(0, 0, this.Width, 3, Ceiling);
        for (var x = 4; x < this.Width; x += 10)
            canvas.Fill(x, 2, 4, 1, 0xFF8C96B8);
        canvas.Fill(0, 3, this.Width, Floor - 3, Wall);
        for (var x = 0; x < this.Width; x += 22)
            canvas.Fill(x, 3, 1, RailY - 3, WallLight);

        this.DrawScreen(canvas);
        this.WallConsole(canvas, this.doorX + 10, this.screenLeft - 5);
        this.WallConsole(canvas, this.screenRight + 5, this.Width - 4);

        // The door at the left, its light by the frame.
        canvas.Fill(this.doorX - 6, 22, 13, Floor - 22, 0xFF1C2030);
        canvas.Fill(this.doorX - 6, 22, 13, 1, 0xFFFF9966);
        canvas.Fill(this.doorX, 23, 1, Floor - 23, WallLight);

        // The raised back of the bridge and its rail, with posts.
        canvas.Fill(0, RailY + 4, this.Width, Floor - RailY - 4, 0xFF333849);
        canvas.Fill(this.doorX + 8, RailY, this.Width - this.doorX - 8, 1, 'l');
        canvas.Fill(this.doorX + 8, RailY + 1, this.Width - this.doorX - 8, 1, 'n');
        for (var x = this.doorX + 12; x < this.Width; x += 16)
            canvas.Fill(x, RailY + 2, 1, 4, 'N');

        // The deck, its carpet under the command area.
        canvas.Fill(0, Floor, this.Width, Height - Floor, Deck);
        for (var x = 0; x < this.Width; x += 12)
            canvas.Fill(x, Floor, 1, Height - Floor, DeckLine);
        canvas.Fill(this.chairX - 26, Floor, 52, Height - Floor, Carpet);

        // The captain's chair on its step: a tall back behind them, a seat under them.
        canvas.Fill(this.chairX - 9, Floor - 3, 19, 3, 0xFF3A3F55);
        canvas.Fill(this.chairX - 9, Floor - 3, 19, 1, 0xFF5A6080);
        canvas.Fill(this.chairX - 5, Floor - 17, 3, 14, 0xFF4A2F4E);
        canvas.Fill(this.chairX - 5, Floor - 17, 3, 1, 0xFF6E4A72);
        canvas.Fill(this.chairX - 4, Floor - 6, 9, 3, 0xFF4A2F4E);

        // The science station at the right: a tall panel, a screen with a slow sweep, and bars.
        var sx = this.scienceX - 2;
        canvas.Fill(sx - 4, Floor - 22, 10, 22, 0xFF353B52);
        canvas.Fill(sx - 3, Floor - 21, 8, 9, 'z');
        var sweep = (int)(this.Time * 4) % 8;
        canvas.Fill(sx - 3 + sweep, Floor - 21, 1, 9, 0xFF3FD18A);
        canvas.Fill(sx - 3, Floor - 10, 8, 2, Bars[(int)(this.Time / 3) % Bars.Length]);
        canvas.Fill(sx - 3, Floor - 7, 3, 1, 0xFF9999FF);
        canvas.Fill(sx + 1, Floor - 7, 4, 1, 0xFFFF9966);
    }

    /// <summary>The viewscreen: stars streaking past from its middle, a planet drifting across, and its frame.</summary>
    void DrawScreen(PixelCanvas canvas)
    {
        var (left, right) = (this.screenLeft, this.screenRight);
        canvas.Fill(left - 2, ScreenTop - 2, right - left + 4, ScreenBottom - ScreenTop + 4, 0xFF161A26);
        canvas.Fill(left, ScreenTop, right - left, ScreenBottom - ScreenTop, Space);

        // A planet, slowly, its far side in shadow.
        var span = right - left + 40;
        var px = left - 20 + (int)(this.Time * 0.8 % span);
        const int py = ScreenBottom + 4;
        for (var y = ScreenTop; y < ScreenBottom; y++)
        {
            for (var x = Math.Max(left, px - 16); x < Math.Min(right, px + 17); x++)
            {
                var (dx, dy) = (x - px, y - py);
                if (dx * dx + dy * dy <= 256)
                    canvas.Set(x, y, dx < -6 ? 0xFF2D4A7A : (Sky.Hash(x / 3, y / 2) % 5 == 0 ? 0xFF6FB07A : 0xFF4A78C0));
            }
        }

        var (cx, cy) = ((left + right) / 2d, (ScreenTop + ScreenBottom) / 2d);
        for (var i = 0; i < 30; i++)
        {
            var angle = Sky.Hash(i, 11) % 360 * Math.PI / 180;
            var pace = 0.35 + Sky.Hash(i, 13) % 50 / 100d;
            var t = (this.Time * pace + Sky.Hash(i, 17) % 100 / 100d) % 1;
            var reach = t * t * (right - left) * 0.6;
            var (x, y) = ((int)(cx + Math.Cos(angle) * reach), (int)(cy + Math.Sin(angle) * reach * 0.5));
            var (tx, ty) = ((int)(cx + Math.Cos(angle) * reach * 0.82), (int)(cy + Math.Sin(angle) * reach * 0.41));
            if (x > left && x < right - 1 && y > ScreenTop && y < ScreenBottom - 1)
            {
                if (t > 0.4 && tx > left && tx < right && ty > ScreenTop && ty < ScreenBottom)
                    canvas.Line(tx, ty, x, y, 0xFF6F7FA8);
                canvas.Set(x, y, 0xFFFFFFFF);
            }
        }

        // The screen's corners rounded off.
        foreach (var (x, y) in new[] { (left, ScreenTop), (right - 1, ScreenTop), (left, ScreenBottom - 1), (right - 1, ScreenBottom - 1) })
            canvas.Set(x, y, 0xFF161A26);
    }

    /// <summary>
    /// A console on the wall from <paramref name="from"/> to <paramref name="to"/>: black, a broad bar down its left that
    /// sweeps round along its top, and rows of short bars beside it, a few changing now and then.
    /// </summary>
    void WallConsole(PixelCanvas canvas, int from, int to)
    {
        var width = to - from;
        if (width < 12)
            return;
        const int top = 8;
        const int bottom = 31;
        canvas.Fill(from, top, width, bottom - top, 'z');
        canvas.Fill(from + 1, top + 1, 4, bottom - top - 2, 0xFFFF9966);
        canvas.Fill(from + 1, top + 1, width - 2, 2, 0xFFFF9966);
        canvas.Set(from + 1, top + 1, 'z');
        canvas.Set(from + 5, top + 3, 0xFFFF9966);
        canvas.Fill(from + 1, top + 13, 4, 1, 'z');
        canvas.Fill(from + 1, top + 14, 4, bottom - top - 15, 0xFFCC99CC);
        for (var row = 0; row < 5; row++)
        {
            var y = top + 6 + row * 3;
            var x = from + 7;
            var i = 0;
            while (x < to - 2)
            {
                var w = 2 + Sky.Hash(from + row * 7 + i, 3) % 7;
                var change = Sky.Hash(from + row + i, (int)(this.Time / 2)) % 9 == 0;
                canvas.Fill(x, y, Math.Min(w, to - 2 - x), 2, Bars[(Sky.Hash(row, i + from) + (change ? 1 : 0)) % Bars.Length]);
                x += w + 1;
                i++;
            }
        }
    }

    /// <summary>The helm's console in front of whoever flies, its top lit, so they sit behind it.</summary>
    protected override void DrawFront(PixelCanvas canvas)
    {
        var x = this.helmX + 3;
        canvas.Fill(x - 2, Floor - 7, 15, 7, 0xFF353B52);
        canvas.Fill(x - 2, Floor - 8, 15, 1, 0xFF9999FF);
        canvas.Fill(x - 2, Floor - 7, 15, 1, 'z');
        for (var i = 0; i < 13; i += 2)
            canvas.Set(x - 1 + i, Floor - 7, (Sky.Hash(x + i, (int)(this.Time * 2)) % 3) switch { 0 => 'y', 1 => 'o', _ => 'x' });
        canvas.Fill(x - 2, Floor - 2, 15, 2, 0xFF2A2F42);
    }

    protected override void DrawLights(PixelCanvas canvas)
    {
        // The consoles glow through the night shift.
        if (this.IsNight || Sky.Twilight(this.Hour) > 0.3)
        {
            canvas.Glow(this.helmX + 9, Floor - 8, 5, ConsoleGlow, 0.18);
            canvas.Glow(this.scienceX - 1, Floor - 16, 5, 0xFF3FD18A, 0.18);
        }
    }

    protected override void Happen(double seconds)
    {
        // A ship crosses the viewscreen.
        if (this.Count("ship") == 0 && this.Chance(6, seconds))
        {
            var fromLeft = this.Rng.Next(2) == 0;
            var y = this.Between(ScreenTop + 3, ScreenBottom - 8);
            var (left, right) = (this.screenLeft, this.screenRight);
            this.Add(new Visitor("ship")
            {
                X = fromLeft ? left + 1 : right - 7, Y = y, Vx = fromLeft ? 14 : -14, Life = (right - left - 8) / 14d,
                Paint = (c, v, _) =>
                {
                    var (x, yy) = ((int)v.X, (int)v.Y);
                    c.Fill(x, yy + 1, 6, 1, 'c');
                    c.Fill(x + (fromLeft ? 3 : 1), yy, 2, 1, 'w');
                    c.Fill(x + 1, yy + 2, 4, 1, 'C');
                    c.Set(fromLeft ? x - 1 : x + 6, yy + 1, 0xFF6EC8FF);
                }
            });
        }

        // A comet, slowly, now and then.
        if (this.Count("comet") == 0 && this.Chance(3, seconds))
        {
            var (left, right) = (this.screenLeft, this.screenRight);
            this.Add(new Visitor("comet")
            {
                X = left + 6, Y = ScreenTop + 3, Vx = 9, Vy = 2, Life = Math.Min(5, (right - left - 14) / 9d), Shines = true,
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
