namespace Notcho.Pixels;

/// <summary>The characters and the little things over their heads, every one facing right. Drawn for Notcho.</summary>
static class Sprites
{
    // A person, 8 wide: brown hair ('h'), a red shirt ('r') and navy trousers ('B'), recoloured for each character.
    public static readonly Sprite PersonStand = new(
        "..hhhh..",
        ".hhhhhh.",
        ".hhssks.",
        ".hsssss.",
        "..ssss..",
        ".rrrrrr.",
        "srrrrrrs",
        "srrrrrrs",
        ".rrrrrr.",
        ".BBBBBB.",
        ".BB..BB.",
        ".kk..kk.");

    public static readonly Sprite PersonStep = new(
        "..hhhh..",
        ".hhhhhh.",
        ".hhssks.",
        ".hsssss.",
        "..ssss..",
        ".rrrrrr.",
        "srrrrrrs",
        "srrrrrrs",
        ".rrrrrr.",
        ".BBBBBB.",
        "..BBBB..",
        "..kkkk..");

    public static readonly Sprite PersonWave = new(
        "..hhhh.s",
        ".hhhhhhs",
        ".hhssks.",
        ".hsssss.",
        "..ssss.s",
        ".rrrrrrs",
        "srrrrrr.",
        "srrrrrr.",
        ".rrrrrr.",
        ".BBBBBB.",
        ".BB..BB.",
        ".kk..kk.");

    public static readonly Sprite PersonSit = new(
        "..hhhh..",
        ".hhhhhh.",
        ".hhssks.",
        ".hsssss.",
        "..ssss..",
        ".rrrrrr.",
        "srrrrrrs",
        ".rrrrrr.",
        ".BBBBBBB",
        "......BB",
        "......kk");

    public static readonly Sprite PersonType = new(
        "..hhhh..",
        ".hhhhhh.",
        ".hhssks.",
        ".hsssss.",
        "..ssss..",
        ".rrrrrr.",
        "srrrrrss",
        ".rrrrrr.",
        ".BBBBBBB",
        "......BB",
        "......kk");

    public static readonly Sprite PersonRead = new(
        "..hhhh..",
        ".hhhhhh.",
        ".hhssks.",
        ".hsssss.",
        "..ssss..",
        ".rrrrrr.",
        "srrrbwbs",
        ".rrrbwb.",
        ".BBBBBBB",
        "......BB",
        "......kk");

    public static readonly Sprite PersonWaterA = new(
        "..hhhh....",
        ".hhhhhh...",
        ".hhssks...",
        ".hsssss...",
        "..ssss....",
        ".rrrrrr...",
        "srrrrrrss.",
        ".rrrrrr.cc",
        ".rrrrrr.cc",
        ".BBBBBB..t",
        ".BB..BB...",
        ".kk..kk...");

    public static readonly Sprite PersonWaterB = new(
        "..hhhh....",
        ".hhhhhh...",
        ".hhssks...",
        ".hsssss...",
        "..ssss....",
        ".rrrrrr...",
        "srrrrrrss.",
        ".rrrrrr.cc",
        ".rrrrrr.cc",
        ".BBBBBB...",
        ".BB..BB..t",
        ".kk..kk...");

    /// <summary>Sitting with a marshmallow on a stick, over the fire in front.</summary>
    public static readonly Sprite PersonRoast = new(
        "..hhhh.....",
        ".hhhhhh....",
        ".hhssks....",
        ".hsssss....",
        "..ssss.....",
        ".rrrrrr....",
        "srrrrrrsn..",
        ".rrrrrr..nw",
        ".BBBBBBB...",
        "......BB...",
        "......kk...");

    /// <summary>Lying down under a purple blanket, head to the left.</summary>
    public static readonly Sprite PersonAsleep = new(
        ".hh.........",
        "hhssuuuuuuuu",
        "hsSsuuuuuuuu",
        ".ssuuuuuuuuu");

    // A ginger cat, 10 wide.
    public static readonly Sprite CatWalkA = new(
        ".......o.o",
        "o......ooo",
        ".o.....oko",
        "..oOoOoooo",
        "..oooooo..",
        "..o..o.o..");

    public static readonly Sprite CatWalkB = new(
        ".......o.o",
        "o......ooo",
        ".o.....oko",
        "..oOoOoooo",
        "..oooooo..",
        "...o.o..o.");

    public static readonly Sprite CatSit = new(
        "...o.o.",
        "...ooo.",
        "...oko.",
        "..oooo.",
        "o.oOoo.",
        "o.oOoo.",
        ".ooooo.");

    public static readonly Sprite CatGroom = new(
        "...o.o.",
        "...ooo.",
        "...oOo.",
        "..ooop.",
        "o.oOoo.",
        "o.oOoo.",
        ".ooooo.");

    public static readonly Sprite CatCurled = new(
        "..oooo..",
        ".oOoOoo.",
        "oooooooo",
        ".oooooo.");

    // A brown dog, 10 wide.
    public static readonly Sprite DogWalkA = new(
        "......NNn.",
        "n.....nnkn",
        ".n...nnnnk",
        "..nnnnnnn.",
        "..nnnnnn..",
        "..n..n.n..");

    public static readonly Sprite DogWalkB = new(
        "......NNn.",
        "n.....nnkn",
        ".n...nnnnk",
        "..nnnnnnn.",
        "..nnnnnn..",
        "...n.n..n.");

    public static readonly Sprite DogSit = new(
        "...NNn.",
        "...nkn.",
        "...nnnk",
        "..nnnn.",
        "n.nnnn.",
        "n.nnnn.",
        ".nnnnn.");

    public static readonly Sprite DogSniff = new(
        "..........",
        "n.....NNn.",
        ".n...nnnkn",
        "..nnnnnnnk",
        "..nnnnnn..",
        "..n..n.n..");

    public static readonly Sprite Mouse = new(
        "..cc.",
        "cccck",
        ".c.c.");

    public static readonly Sprite MouseStep = new(
        "..cc.",
        "cccck",
        "c...c");

    public static readonly Sprite PigeonStand = new(
        ".cc.",
        "cccy",
        ".k..");

    public static readonly Sprite PigeonPeck = new(
        "....",
        ".ccc",
        "ckcy");

    public static readonly Sprite BirdUp = new(
        "C...C",
        ".CkC.",
        "..C..");

    public static readonly Sprite BirdDown = new(
        ".....",
        "CCkCC",
        ".C.C.");

    public static readonly Sprite SongbirdSit = new(
        ".bby",
        "bbbb",
        ".k.k");

    public static readonly Sprite FrogSit = new(
        ".k.k.",
        "ggggg",
        "gGgGg",
        "g...g");

    public static readonly Sprite FrogHop = new(
        ".k.k.",
        "ggggg",
        "gG.Gg",
        "G...G");

    public static readonly Sprite Fish = new(
        "o.oo.",
        ".oook",
        "o.oo.");

    public static readonly Sprite Duck = new(
        "...ww.",
        "...wky",
        "wwwww.",
        ".www..");

    public static readonly Sprite ButterflyOpen = new(
        "p.p",
        ".k.",
        "p.p");

    public static readonly Sprite ButterflyShut = new(
        ".p.",
        ".k.",
        ".p.");

    public static readonly Sprite Balloon = new(
        ".rr.",
        "rrwr",
        "rrrr",
        ".rr.",
        "..k.",
        "..k.",
        ".k..");

    public static readonly Sprite FlameA = new(
        "..y..",
        "..y..",
        ".yoy.",
        ".oro.",
        "orrro");

    public static readonly Sprite FlameB = new(
        ".y...",
        "..yy.",
        ".yoy.",
        "oroo.",
        "orrro");

    // Over a character's head.
    public static readonly Sprite Sleepy = new(
        "wwww",
        "..w.",
        ".w..",
        "wwww");

    public static readonly Sprite Heart = new(
        ".r.r.",
        "rrrrr",
        ".rrr.",
        "..r..");

    public static readonly Sprite Note = new(
        "..ww",
        "..w.",
        "..w.",
        "www.",
        "ww..");

    public static readonly Sprite Surprise = new(
        "y",
        "y",
        "y",
        ".",
        "y");

    public static readonly Sprite Wonder = new(
        "ww.",
        "..w",
        ".w.",
        "...",
        ".w.");

    public static readonly Sprite Sparkle = new(
        ".y.",
        "yyy",
        ".y.");
}

/// <summary>One character's frames, dressed in their own colours.</summary>
sealed record PersonLook(
    Sprite Stand, Sprite Step, Sprite Wave, Sprite Sit, Sprite Type, Sprite Read,
    Sprite WaterA, Sprite WaterB, Sprite Roast, Sprite Asleep)
{
    /// <summary>
    /// A person in another shirt, hair and trousers. The letters are swapped in turn (shirt, then hair, then trousers),
    /// so a shirt is never given the hair's or the trousers' letter.
    /// </summary>
    public static PersonLook Dressed(char shirt, char hair, char trousers)
    {
        Sprite Dress(Sprite s) => s.Recolour('r', shirt).Recolour('h', hair).Recolour('B', trousers);
        return new(
            Dress(Sprites.PersonStand), Dress(Sprites.PersonStep), Dress(Sprites.PersonWave), Dress(Sprites.PersonSit),
            Dress(Sprites.PersonType), Dress(Sprites.PersonRead), Dress(Sprites.PersonWaterA), Dress(Sprites.PersonWaterB),
            Dress(Sprites.PersonRoast), Dress(Sprites.PersonAsleep));
    }

    public Sprite[] Walk => [this.Stand, this.Step];
}
