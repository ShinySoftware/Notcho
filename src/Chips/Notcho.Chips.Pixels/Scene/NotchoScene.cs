namespace Notcho.Pixels;

/// <summary>
/// Notcho's own party: a Day of the Dead skeleton in the nacho hat dancing about and playing with Notcho's features (the
/// NotchoDeck's keys, records on the decks, Draw on the easel, a game on the TV), and a nacho chip that wanders, dances
/// and dips itself in the salsa. Under papel picado and the Shiny logo in neon, a clock telling the real time,
/// against the teal sunburst of the app's icon. At Christmas (<see cref="PixelTheme.Christmas"/>, December only) the room is decked out:
/// a cactus Christmas tree with presents, lights for the papel picado, the hat in red and white, snow and a sleigh.
/// </summary>
sealed class NotchoScene : PixelScene
{
    const int Floor = 44;
    const int SkeletonGround = 53;
    const int ChipGround = 55;
    const uint WallTop = 0xFF1FC8B6;
    const uint WallBottom = 0xFF0A6670;
    const uint Tile = 0xFFC4673A;
    const uint Grout = 0xFFA4522C;
    // The Shiny logo's colours, as neon.
    const uint NeonPurple = 0xFFA35CFF;
    const uint NeonRose = 0xFFFF4FA0;
    const uint NeonGreen = 0xFF7CFF5A;
    const uint NeonYellow = 0xFFFFE04A;
    const uint Sparkle = 0xFFFF9A2A;

    static readonly string[] Hat =
    [
        "....oyyo....",
        "...yyyyyy...",
        "...yygyry...",
        "..oyyyyyyo..",
        "yyyyyyyyyyyy",
    ];

    static readonly string[] Skull =
    [
        "oy.wwwwww.yo",
        "..wwwrpwww..",
        "..wkkwwkkw..",
        "..wkkwwkkw..",
        "..wwwkkwww..",
        "...wkwkwk...",
        "....wwww....",
    ];

    static readonly string[] BodyStand =
    [
        ".....ww.....",
        "...kkkkkk...",
        "..wkwwwwkw..",
        "..wkkwwkkw..",
        "..wkwwwwkw..",
        "...kkkkkk...",
        "...ww..ww...",
        "..kkk..kkk..",
    ];

    static readonly string[] BodyStep =
    [
        ".....ww.....",
        "...kkkkkk...",
        "..wkwwwwkw..",
        "..wkkwwkkw..",
        "..wkwwwwkw..",
        "...kkkkkk...",
        "....wwww....",
        "...kkkkkk...",
    ];

    static readonly string[] BodyArmsUp =
    [
        ".w...ww...w.",
        "..wkkkkkkw..",
        "...kwwwwk...",
        "...kkwwkk...",
        "...kwwwwk...",
        "...kkkkkk...",
        "..ww....ww..",
        ".kkk....kkk.",
    ];

    static readonly string[] BodyKick =
    [
        ".w...ww.....",
        "..wkkkkkk...",
        "...kwwwwkw..",
        "...kkwwkkw..",
        "...kwwwwk...",
        "...kkkkkk...",
        "...ww...www.",
        "..kkk.....kk",
    ];

    static readonly string[] BodyPlayA =
    [
        ".....ww.....",
        "...kkkkkk...",
        "...kwwwwkwww",
        "...kkwwkk..w",
        "...kwwwwk...",
        "...kkkkkk...",
        "...ww..ww...",
        "..kkk..kkk..",
    ];

    static readonly string[] BodyPlayB =
    [
        ".....ww.....",
        "...kkkkkk...",
        "...kwwwwkww.",
        "...kkwwkk.w.",
        "...kwwwwk...",
        "...kkkkkk...",
        "...ww..ww...",
        "..kkk..kkk..",
    ];

    static readonly Sprite ChipStand = new(
        "...y...",
        "..yyy..",
        "..kyk..",
        ".yyyyy.",
        ".ykkky.",
        "yyyyyyy",
        ".k...k.");

    static readonly Sprite ChipStep = new(
        "...y...",
        "..yyy..",
        "..kyk..",
        ".yyyyy.",
        ".ykkky.",
        "yyyyyyy",
        "..k.k..");

    static readonly Sprite ChipCheesy = new(
        "...y...",
        "..yyy..",
        "..kyk..",
        ".yyyyy.",
        ".ykkky.",
        "yryyyry",
        ".r...r.");

    static readonly Sprite ChipSanta = new(
        "...w...",
        "..rrr..",
        "..kyk..",
        ".yyyyy.",
        ".ykkky.",
        "yyyyyyy",
        ".k...k.");

    static readonly Sprite ChipSantaStep = new(
        "...w...",
        "..rrr..",
        "..kyk..",
        ".yyyyy.",
        ".ykkky.",
        "yyyyyyy",
        "..k.k..");

    static readonly char[] Flags = ['r', 'y', 'g', 'p', 'b', 'o'];

    readonly bool festive;
    readonly Actor skeleton;
    readonly Actor chip;
    int signX;
    int deckX;
    int djX;
    int easelX;
    int tvX;
    int salsaX;
    /// <summary>When the drawing on the easel was started: it's drawn out over the act, and stays until the next one.</summary>
    double drawingFrom = double.MinValue;

    public NotchoScene(int seed, bool festive) : base(seed)
    {
        this.festive = festive;
        Sprite Dressed(string[] body)
        {
            var hat = festive ? Hat.Select(r => r.Replace('y', 'r').Replace('o', 'w').Replace('g', 'w')).ToArray() : Hat;
            var skull = festive ? Skull.Select(r => r.Replace('y', 'r').Replace('o', 'w')).ToArray() : Skull;
            return new Sprite([.. hat, .. skull, .. body]);
        }
        var stand = Dressed(BodyStand);
        var step = Dressed(BodyStep);
        var armsUp = Dressed(BodyArmsUp);
        var kick = Dressed(BodyKick);
        var playA = Dressed(BodyPlayA);
        var playB = Dressed(BodyPlayB);

        this.skeleton = new Actor("skeleton", [stand, step], 9, SkeletonGround);
        this.skeleton.Acts =
        [
            new Act("wander", [stand]) { MinSeconds = 1, MaxSeconds = 3, Weight = _ => 1.5 },
            new Act("dance", [armsUp, kick, armsUp, stand]) { Fps = 4, Bounces = true, Bubble = Sprites.Note, MinSeconds = 6, MaxSeconds = 14, Weight = _ => 3 },
            new Act("deck", [playA, playB]) { Fps = 3, Spot = () => this.deckX - 8, FacesLeft = false, MinSeconds = 6, MaxSeconds = 14, Weight = _ => 1.5 },
            new Act("records", [playA, playB, armsUp, playB]) { Fps = 3, Spot = () => this.djX - 10, FacesLeft = false, Bubble = Sprites.Note, MinSeconds = 8, MaxSeconds = 18, Weight = _ => 1.5 },
            new Act("draw", [playA, playB]) { Fps = 2, Spot = () => this.easelX - 10, FacesLeft = false, MinSeconds = 8, MaxSeconds = 14, Weight = _ => 1.2 },
            new Act("game", [playA, playB]) { Fps = 5, Spot = () => this.tvX - 12, FacesLeft = false, MinSeconds = 10, MaxSeconds = 25, Weight = _ => 1.2 },
            new Act("siesta", [stand]) { Bubble = Sprites.Sleepy, MinSeconds = 30, MaxSeconds = 90, Weight = During(0, 6, 6, 0.2) },
        ];

        Sprite[] walk = festive ? [ChipSanta, ChipSantaStep] : [ChipStand, ChipStep];
        this.chip = new Actor("chip", walk, 10, ChipGround);
        this.chip.Acts =
        [
            new Act("wander", [walk[0]]) { MinSeconds = 1, MaxSeconds = 4, Weight = _ => 2 },
            new Act("dance", walk) { Fps = 4, Bounces = true, MinSeconds = 4, MaxSeconds = 10, Weight = _ => 1.5 },
            new Act("dip", [ChipCheesy, walk[0]]) { Fps = 2, Spot = () => this.salsaX - 7, FacesLeft = false, Bubble = Sprites.Heart, MinSeconds = 4, MaxSeconds = 8, Weight = _ => 1 },
            new Act("follow", [walk[0]]) { Spot = () => this.skeleton.X + 10, MinSeconds = 3, MaxSeconds = 6, Weight = _ => 1.2 },
        ];
        this.Actors.Add(this.skeleton);
        this.Actors.Add(this.chip);
    }

    public override PixelTheme Theme => this.festive ? PixelTheme.Christmas : PixelTheme.Notcho;

    protected override void Layout()
    {
        this.signX = this.Width / 2;
        this.deckX = Math.Max(30, (int)(this.Width * 0.24));
        this.djX = this.deckX + Math.Max(26, (int)(this.Width * 0.17));
        this.easelX = this.djX + Math.Max(24, (int)(this.Width * 0.17));
        this.tvX = this.easelX + Math.Max(24, (int)(this.Width * 0.17));
        this.salsaX = this.Width - 9;
        this.skeleton.MinX = 8;
        this.skeleton.MaxX = this.Width - 8;
        this.chip.MinX = 6;
        this.chip.MaxX = this.Width - 6;
    }

    bool Doing(string act) => !this.skeleton.IsMoving && this.skeleton.Doing?.Name == act;

    protected override void DrawBack(PixelCanvas canvas)
    {
        this.DrawWall(canvas);
        this.DrawBanner(canvas, lit: false);

        // The tiled floor.
        canvas.Fill(0, Floor, this.Width, Height - Floor, Tile);
        canvas.Fill(0, Floor, this.Width, 1, Grout);
        for (var y = Floor + 4; y < Height; y += 4)
            canvas.Fill(0, y, this.Width, 1, Grout);
        for (var x = 0; x < this.Width; x += 6)
        {
            for (var y = Floor; y < Height; y += 4)
                canvas.Fill(x + (y / 4 % 2) * 3, y, 1, 4, Grout);
        }

        if (this.festive)
            this.DrawTree(canvas);
        else
            this.DrawCactus(canvas);
        this.DrawDeck(canvas);
        this.DrawRecords(canvas);
        this.DrawEasel(canvas);
        this.DrawTelevision(canvas);
        this.DrawSalsa(canvas);
    }

    /// <summary>Teal, darker towards the floor, with the icon's sunburst behind the sign.</summary>
    void DrawWall(PixelCanvas canvas)
    {
        for (var y = 0; y < Floor; y++)
        {
            var row = Ink.Mix(WallTop, WallBottom, y / (double)Floor);
            for (var x = 0; x < this.Width; x++)
            {
                var angle = Math.Atan2(y - 12, x - this.signX);
                var ray = (int)Math.Floor((angle + Math.PI) / Math.PI * 9) % 2 == 0;
                canvas.Set(x, y, ray ? Ink.Mix(row, 0xFFFFFFFF, 0.08) : row);
            }
        }
    }

    /// <summary>Papel picado across the top; at Christmas, a string of lights that blink.</summary>
    void DrawBanner(PixelCanvas canvas, bool lit)
    {
        for (var x = 0; x < this.Width; x++)
        {
            var sag = (int)Math.Round(Math.Sin(x / (double)this.Width * Math.PI * 3) * 1.5) + 2;
            if (!lit)
                canvas.Set(x, sag, this.festive ? Ink.Of('G') : Ink.Of('k'));
        }
        for (int x = 2, i = 0; x < this.Width - 4; x += 7, i++)
        {
            var sag = (int)Math.Round(Math.Sin(x / (double)this.Width * Math.PI * 3) * 1.5) + 2;
            if (this.festive)
            {
                var on = (i + (int)(this.Time * 2)) % 3 != 0;
                if (lit && on)
                {
                    canvas.Fill(x + 1, sag + 1, 2, 2, Ink.Of(Flags[i % Flags.Length]));
                    canvas.Glow(x + 1, sag + 2, 3, Ink.Of(Flags[i % Flags.Length]), 0.3);
                }
                if (!lit)
                    canvas.Fill(x + 1, sag + 1, 2, 2, Ink.Mix(Ink.Of(Flags[i % Flags.Length]), 0xFF000000, 0.5));
            }
            else if (!lit)
            {
                // A flag, cut out in a little pattern, swaying.
                var sway = Math.Sin(this.Time * 1.5 + i) > 0.7 ? 1 : 0;
                var colour = Ink.Of(Flags[i % Flags.Length]);
                canvas.Fill(x + sway, sag + 1, 5, 5, colour);
                canvas.Set(x + 1 + sway, sag + 2, Ink.Clear);
                canvas.Fill(x + 2 + sway, sag + 3, 1, 1, Ink.Mix(colour, WallTop, 0.6));
                canvas.Set(x + 3 + sway, sag + 2, Ink.Mix(colour, WallTop, 0.6));
                canvas.Set(x + sway, sag + 5, Ink.Mix(colour, WallTop, 0.6));
                canvas.Set(x + 4 + sway, sag + 5, Ink.Mix(colour, WallTop, 0.6));
            }
        }
    }

    void DrawCactus(PixelCanvas canvas)
    {
        canvas.Fill(4, 39, 9, 6, 'O');
        canvas.Fill(4, 39, 9, 1, 'n');
        canvas.Fill(7, 22, 3, 17, 'g');
        canvas.Fill(8, 22, 1, 17, 'G');
        canvas.Fill(4, 27, 2, 6, 'g');
        canvas.Fill(4, 32, 3, 2, 'g');
        canvas.Fill(11, 25, 2, 6, 'g');
        canvas.Fill(10, 30, 3, 2, 'g');
        // A marigold on top, for the day.
        canvas.Fill(7, 20, 3, 2, 'o');
        canvas.Set(8, 20, 'y');
    }

    /// <summary>The cactus as a Christmas tree: a star, baubles, lights (drawn shining) and presents under it.</summary>
    void DrawTree(PixelCanvas canvas)
    {
        for (var row = 0; row < 20; row++)
        {
            var half = 1 + row * 7 / 20;
            canvas.Fill(10 - half, 20 + row, half * 2 + 1, 1, row % 5 == 4 ? 'G' : 'g');
        }
        canvas.Fill(9, 40, 3, 4, 'N');
        canvas.Fill(3, 40, 5, 4, 'r');
        canvas.Fill(5, 40, 1, 4, 'y');
        canvas.Fill(13, 39, 6, 5, 'b');
        canvas.Fill(13, 41, 6, 1, 'w');
    }

    void DrawDeck(PixelCanvas canvas)
    {
        var x = this.deckX;
        canvas.Fill(x + 4, 40, 1, Floor - 40 + 2, 'C');
        canvas.Fill(x + 1, Floor + 1, 7, 1, 'C');
        canvas.Fill(x, 32, 10, 8, 'k');
        char[] keys = ['r', 'y', 'g', 'b', 'p', 'o'];
        for (var i = 0; i < 6; i++)
            canvas.Fill(x + 1 + (i % 3) * 3, 33 + (i / 3) * 3, 2, 2, Ink.Mix(Ink.Of(keys[i]), 0xFF000000, 0.35));
    }

    void DrawRecords(PixelCanvas canvas)
    {
        var x = this.djX;
        canvas.Fill(x - 2, 37, 20, 2, 'N');
        canvas.Fill(x - 1, 39, 1, Floor - 39 + 2, 'N');
        canvas.Fill(x + 16, 39, 1, Floor - 39 + 2, 'N');
        // A speaker on the table, its cone thumping while the records play.
        canvas.Fill(x + 12, 28, 6, 9, 'C');
        var thump = this.Doing("records") && (int)(this.Time * 4) % 2 == 0;
        canvas.Fill(x + 13, 31, 4, 4, thump ? 'w' : 'c');
        foreach (var deck in new[] { x, x + 6 })
        {
            canvas.Fill(deck, 35, 5, 2, 'k');
            canvas.Set(deck + 2, 35, 'r');
            // A shine going round the record while it spins.
            if (this.Doing("records"))
                canvas.Set(deck + (int)(this.Time * 8) % 5, 36, 'c');
        }
    }

    void DrawEasel(PixelCanvas canvas)
    {
        var x = this.easelX;
        // Low enough to stay clear of the sign over it, however narrow the scene.
        canvas.Line(x + 2, 37, x, Floor + 2, Ink.Of('n'));
        canvas.Line(x + 10, 37, x + 12, Floor + 2, Ink.Of('n'));
        canvas.Fill(x, 25, 13, 12, 'n');
        canvas.Fill(x + 1, 26, 11, 10, 'w');
        if (this.Doing("draw") && this.drawingFrom < this.Time - 30)
            this.drawingFrom = this.Time;
        // Draw's pen: a squiggle and an arrow, drawn out as the skeleton draws, kept until the next drawing.
        var drawn = Math.Clamp((this.Time - this.drawingFrom) / 8, 0, 1);
        var points = (int)(drawn * 40);
        for (var i = 0; i < points; i++)
        {
            var px = x + 2 + i / 4;
            var py = 30 + (int)Math.Round(Math.Sin(i / 3d) * 3);
            canvas.Set(px, py, i < 24 ? 'r' : 'b');
        }
        if (points >= 40)
        {
            canvas.Line(x + 3, 34, x + 9, 34, Ink.Of('g'));
            canvas.Set(x + 8, 33, 'g');
            canvas.Set(x + 8, 35, 'g');
        }
    }

    void DrawTelevision(PixelCanvas canvas)
    {
        var x = this.tvX;
        canvas.Fill(x - 1, 38, 18, 2, 'N');
        canvas.Fill(x, 40, 1, Floor - 40 + 2, 'N');
        canvas.Fill(x + 15, 40, 1, Floor - 40 + 2, 'N');
        canvas.Fill(x, 26, 16, 12, 'C');
        canvas.Fill(x + 1, 27, 14, 10, this.Doing("game") ? 0xFF102030 : 0xFF0B0F18);
    }

    void DrawSalsa(PixelCanvas canvas)
    {
        var x = this.salsaX;
        canvas.Fill(x - 5, 46, 11, 2, 'r');
        canvas.Fill(x - 4, 48, 9, 1, 'R');
        canvas.Set(x - 2, 45, 'y');
        canvas.Set(x + 1, 44, 'y');
        canvas.Set(x + 2, 45, 'y');
    }

    protected override void DrawLights(PixelCanvas canvas)
    {
        this.DrawSign(canvas);
        if (this.festive)
        {
            this.DrawBanner(canvas, lit: true);
            // The tree's star and its lights.
            canvas.Fill(9, 18, 3, 3, 'y');
            canvas.Glow(10, 19, 5, 0xFFFFF27A, 0.4);
            for (var i = 0; i < 9; i++)
            {
                var on = (i + (int)(this.Time * 3)) % 4 != 0;
                if (on)
                    canvas.Set(10 + (i % 2 == 0 ? -1 : 1) * (1 + i * 6 / 9) , 23 + i * 2, Ink.Of(Flags[i % Flags.Length]));
            }
        }

        // NotchoDeck's keys lighting under the skeleton's fingers.
        if (this.Doing("deck"))
        {
            var key = (int)(this.Time * 3) % 6;
            canvas.Fill(this.deckX + 1 + (key % 3) * 3, 33 + (key / 3) * 3, 2, 2, 'w');
            canvas.Glow(this.deckX + 5, 36, 7, 0xFFFFFFFF, 0.15);
        }

        // A game of bat and ball on the TV while it's played.
        if (this.Doing("game"))
        {
            var x = this.tvX + 1;
            var t = this.Time * 6;
            var ballX = x + 1 + (int)Math.Abs((t % 22) - 11);
            var ballY = 28 + (int)Math.Abs((t * 0.7 % 14) - 7);
            canvas.Fill(x + 1, Math.Clamp(ballY - 1, 27, 34), 1, 3, 'w');
            canvas.Fill(x + 12, Math.Clamp(ballY - 1, 27, 34), 1, 3, 'w');
            canvas.Set(Math.Min(ballX, x + 11), ballY, 'y');
            canvas.Glow(this.tvX + 8, 32, 9, 0xFF8FD3FF, 0.2);
        }
    }

    /// <summary>
    /// The neon sign: the Shiny logo (the open source Shiny libraries' mark) as a clock telling the real time. Its purple
    /// ring is the face, the pink and purple ball inside it with its green middle at the hub, the hands over it, and the
    /// logo's yellow ball going round the ring with the seconds; its orange sparkle twinkles. It shines day and night, and
    /// now and then a tube flickers.
    /// </summary>
    void DrawSign(PixelCanvas canvas)
    {
        var cx = this.signX;
        const int cy = 20;
        const int ring = 11;
        const int ball = 8;
        var flicker = Math.Sin(this.Time * 7.3) > 0.97;
        var purple = flicker ? Ink.Mix(NeonPurple, WallBottom, 0.6) : NeonPurple;
        canvas.Glow(cx, cy, 20, NeonPurple, 0.2);

        // The ball, pink at its top left to purple at its bottom right, with its green middle and a glint.
        for (var y = -ball; y <= ball; y++)
        {
            for (var x = -ball; x <= ball; x++)
            {
                var d = x * x + y * y;
                if (d <= ball * ball + 1)
                    canvas.Set(cx + x, cy + y, d <= 12 ? Ink.Mix(NeonGreen, 0xFF2FD14A, (x + y + 7) / 14d) : Ink.Mix(NeonRose, NeonPurple, (x + y + 2 * ball) / (4d * ball)));
            }
        }
        canvas.Fill(cx + 4, cy - 6, 2, 2, 0xFFF0C8FF);

        // The ring.
        for (var a = 0; a < 360; a += 3)
        {
            var r = a * Math.PI / 180;
            canvas.Set(cx + (int)Math.Round(Math.Cos(r) * ring), cy + (int)Math.Round(Math.Sin(r) * ring), purple);
        }

        // The hands, over the ball.
        var minutes = (this.Hour - Math.Floor(this.Hour)) * 60;
        var minuteAngle = minutes / 60 * 2 * Math.PI - Math.PI / 2;
        var hourAngle = (this.Hour % 12) / 12 * 2 * Math.PI - Math.PI / 2;
        canvas.Line(cx, cy, cx + (int)Math.Round(Math.Cos(minuteAngle) * 7), cy + (int)Math.Round(Math.Sin(minuteAngle) * 7), 0xFFFFFFFF);
        canvas.Line(cx, cy, cx + (int)Math.Round(Math.Cos(hourAngle) * 4), cy + (int)Math.Round(Math.Sin(hourAngle) * 4), 0xFF3A1060);
        canvas.Set(cx, cy, 0xFFFFFFFF);

        // The yellow ball on the ring, going round with the seconds.
        var seconds = this.Hour * 3600 % 60;
        var secondAngle = seconds / 60 * 2 * Math.PI - Math.PI / 2;
        var bx = cx + (int)Math.Round(Math.Cos(secondAngle) * ring);
        var by = cy + (int)Math.Round(Math.Sin(secondAngle) * ring);
        canvas.Fill(bx - 2, by - 1, 5, 3, NeonYellow);
        canvas.Fill(bx - 1, by - 2, 3, 5, NeonYellow);
        canvas.Glow(bx, by, 5, NeonYellow, 0.35);

        // The sparkle on its orange ball at the ring's top right, twinkling.
        var sx = cx + 9;
        var sy = cy - 9;
        canvas.Fill(sx - 2, sy - 1, 5, 3, Sparkle);
        canvas.Fill(sx - 1, sy - 2, 3, 5, Sparkle);
        var bright = Math.Sin(this.Time * 2.5) > 0 ? 0xFFFFFFFF : NeonYellow;
        canvas.Set(sx, sy, bright);
        canvas.Set(sx - 1, sy, NeonYellow);
        canvas.Set(sx + 1, sy, NeonYellow);
        canvas.Set(sx, sy - 1, NeonYellow);
        canvas.Set(sx, sy + 1, NeonYellow);
        canvas.Glow(sx, sy, 5, Sparkle, 0.3);
    }

    protected override void Happen(double seconds)
    {
        if (this.festive)
        {
            // Snow, a flake at a time.
            if (this.Count("snow") < this.Width / 5 && this.Chance(4000, seconds))
            {
                this.Add(new Visitor("snow")
                {
                    X = this.Between(0, this.Width), Y = -1, Vy = this.Between(5, 9), Vx = this.Between(-1.5, 1.5), Life = 12,
                    Paint = (c, v, time) => c.Set((int)Math.Round(v.X + Math.Sin(time + v.Vx * 3)), (int)v.Y, 0xFFF4F8FF)
                });
            }
            // Santa's sleigh across the top of the room, now and then.
            if (this.Count("sleigh") == 0 && this.Chance(5, seconds))
            {
                this.Add(new Visitor("sleigh")
                {
                    X = -30, Y = 8, Vx = 22, InFront = true,
                    Paint = (c, v, time) =>
                    {
                        var x = (int)v.X;
                        var y = (int)v.Y + (Math.Sin(time * 4) > 0 ? 1 : 0);
                        c.Fill(x, y, 7, 3, 'r');
                        c.Fill(x, y + 3, 8, 1, 'y');
                        c.Fill(x + 2, y - 2, 3, 2, 'r');
                        c.Set(x + 3, y - 3, 'w');
                        c.Line(x + 7, y + 1, x + 12, y + 1, Ink.Of('C'));
                        c.Fill(x + 12, y, 5, 2, 'n');
                        c.Set(x + 16, y - 1, 'n');
                        c.Set(x + 17, y - 1, 'r');
                        c.Set(x + 13, y + 2, 'n');
                        c.Set(x + 16, y + 2, 'n');
                    }
                });
            }
            return;
        }

        // Marigold petals drifting down.
        if (this.Count("petal") < 4 && this.Chance(300, seconds))
        {
            this.Add(new Visitor("petal")
            {
                X = this.Between(0, this.Width), Y = 6, Vy = this.Between(3, 6), Vx = this.Between(-2, 2), Life = 14,
                Paint = (c, v, time) => c.Set((int)Math.Round(v.X + Math.Sin(time * 2 + v.Vx)), (int)v.Y, Math.Sin(time * 3 + v.Vx) > 0 ? Ink.Of('o') : Ink.Of('y'))
            });
        }
        // A burst of confetti, now and then, more often while the skeleton dances.
        var rate = this.Doing("dance") ? 30 : 4;
        if (this.Count("confetti") == 0 && this.Chance(rate, seconds))
        {
            var at = this.Between(20, this.Width - 20);
            for (var i = 0; i < 18; i++)
            {
                var colour = Ink.Of(Flags[i % Flags.Length]);
                this.Add(new Visitor("confetti")
                {
                    X = at, Y = 20, Vx = this.Between(-14, 14), Vy = this.Between(-22, -8), Gravity = 26, Life = 2.2, InFront = true,
                    Paint = (c, v, _) => c.Set((int)v.X, (int)v.Y, colour)
                });
            }
        }
    }
}
