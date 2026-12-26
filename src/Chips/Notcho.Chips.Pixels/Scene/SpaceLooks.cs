namespace Notcho.Pixels;

/// <summary>
/// The space scenes' characters, all drawn for Notcho: a crew's two-tone uniforms made from the person's frames, hooded
/// robes, and the boxy robot.
/// </summary>
static class SpaceLooks
{
    /// <summary>A sprite's rows, to be changed and made into another.</summary>
    static string[] Rows(Sprite s) => Enumerable.Range(0, s.Height).Select(y => String.Concat(Enumerable.Range(0, s.Width).Select(x => s[x, y]))).ToArray();

    /// <summary>
    /// A person in a crew's uniform: the shirt's first two rows a charcoal yoke over the shoulders with a gold badge on
    /// the chest, the rest the uniform's colour, charcoal trousers; and a head of its own (<paramref name="head"/> changes
    /// the hair and skin letters: grey hair, blue skin).
    /// </summary>
    public static PersonLook Uniform(char colour, char hair, char skin = 's', char shade = 'S', bool beard = false)
    {
        Sprite Dress(Sprite sprite)
        {
            var rows = Rows(sprite);
            var shirt = Array.FindIndex(rows, r => r.Contains('r'));
            for (var y = 0; y < rows.Length; y++)
            {
                var row = rows[y];
                if (y == shirt)
                    row = row.Replace('r', 'D');
                else if (y == shirt + 1)
                {
                    row = row.Replace('r', 'D');
                    var badge = row.IndexOf('D', StringComparison.Ordinal);
                    if (badge >= 0 && badge + 1 < row.Length && row[badge + 1] == 'D')
                        row = row[..(badge + 1)] + 'y' + row[(badge + 2)..];
                }
                else
                    row = row.Replace('r', colour);
                // The face's lower row is a beard, for one who has one.
                if (beard && shirt > 0 && y == shirt - 1)
                    row = row.Replace('s', 'c');
                rows[y] = row.Replace('B', 'D').Replace('h', hair).Replace('s', skin).Replace('S', shade);
            }
            return new Sprite(rows);
        }
        return new(
            Dress(Sprites.PersonStand), Dress(Sprites.PersonStep), Dress(Sprites.PersonWave), Dress(Sprites.PersonSit),
            Dress(Sprites.PersonType), Dress(Sprites.PersonRead), Dress(Sprites.PersonWaterA), Dress(Sprites.PersonWaterB),
            Dress(Sprites.PersonRoast), Dress(Sprites.PersonAsleep));
    }

    /// <summary>
    /// A traveller in a sand tunic belted in leather, darker trousers and boots: the person's frames, the shirt's last
    /// row a belt.
    /// </summary>
    public static PersonLook Tunic(char hair)
    {
        Sprite Dress(Sprite sprite)
        {
            var rows = Rows(sprite);
            var last = Array.FindLastIndex(rows, r => r.Contains('r'));
            for (var y = 0; y < rows.Length; y++)
            {
                var row = y == last && last > 0 ? rows[y].Replace('r', 'j') : rows[y].Replace('r', 'f');
                rows[y] = row.Replace('B', 'F').Replace('h', hair).Replace('k', y >= rows.Length - 1 ? 'j' : 'k');
            }
            return new Sprite(rows);
        }
        return new(
            Dress(Sprites.PersonStand), Dress(Sprites.PersonStep), Dress(Sprites.PersonWave), Dress(Sprites.PersonSit),
            Dress(Sprites.PersonType), Dress(Sprites.PersonRead), Dress(Sprites.PersonWaterA), Dress(Sprites.PersonWaterB),
            Dress(Sprites.PersonRoast), Dress(Sprites.PersonAsleep));
    }

    // A hooded robe, 8 wide: 'R' the cloth, 'd' its shadow, 'X' the beard's place (cloth, or a beard).
    static readonly string[] RobeStand =
    [
        "..RRRR..",
        ".RRRRRR.",
        ".RRdsks.",
        ".RRdsss.",
        ".RRXXXX.",
        ".RRRXXR.",
        "RRRRRRRs",
        "RdRRRRR.",
        ".dRRRRR.",
        ".dRRRRR.",
        ".dRRRRR.",
        "dRRRRRRR",
        ".k....k.",
    ];

    static readonly string[] RobeStep =
    [
        "..RRRR..",
        ".RRRRRR.",
        ".RRdsks.",
        ".RRdsss.",
        ".RRXXXX.",
        ".RRRXXR.",
        "RRRRRRRs",
        "RdRRRRR.",
        ".dRRRRR.",
        ".dRRRRR.",
        ".dRRRRR.",
        ".dRRRRR.",
        "..kkkk..",
    ];

    static readonly string[] RobeSit =
    [
        "..RRRR..",
        ".RRRRRR.",
        ".RRdsks.",
        ".RRdsss.",
        ".RRXXXX.",
        ".RRRXXR.",
        "RRRRRRRR",
        "RdRssRRR",
        "dRRRRRRR",
        "dRRRRRRR",
    ];

    /// <summary>A hooded robe's frames: standing, stepping, and sitting cross-legged.</summary>
    public sealed record RobeLook(Sprite Stand, Sprite Step, Sprite Sit)
    {
        public Sprite[] Walk => [this.Stand, this.Step];
    }

    /// <summary>A hooded robe in a colour and its shadow, with a white beard or none, and the face's skin.</summary>
    public static RobeLook Robe(char cloth, char shadow, bool beard, char skin = 's')
    {
        Sprite Make(string[] rows) => new(rows.Select(r => r.Replace('X', beard ? 'i' : cloth).Replace('R', cloth).Replace('d', shadow).Replace('s', skin)).ToArray());
        return new(Make(RobeStand), Make(RobeStep), Make(RobeSit));
    }

    /// <summary>The robot rolling on its treads, its chest lights blinking, an arm folded at its side.</summary>
    public static readonly Sprite RobotA = new(
        "..ccccc..",
        ".cCCCCCc.",
        ".cCxCxCc.",
        ".ccccccc.",
        "...cCc...",
        ".CCCCCCC.",
        "cCyCoCCCc",
        "cCCCCCCCc",
        ".CCCCCCC.",
        "kCkCkCkCk",
        ".kkkkkkk.");

    public static readonly Sprite RobotB = new(
        "..ccccc..",
        ".cCCCCCc.",
        ".cCxCxCc.",
        ".ccccccc.",
        "...cCc...",
        ".CCCCCCC.",
        "cCoCyCCCc",
        "cCCCCCCCc",
        ".CCCCCCC.",
        "CkCkCkCkC",
        ".kkkkkkk.");

    /// <summary>The robot looking up, its arm out with a little light: it beeps, or it helps.</summary>
    public static readonly Sprite RobotBeep = new(
        "..ccccc..",
        ".cCCCCCc.",
        ".cCwCwCc.",
        ".ccccccc.",
        "...cCc...",
        ".CCCCCCCc",
        "cCyCyCCCy",
        "cCCCCCCC.",
        ".CCCCCCC.",
        "kCkCkCkCk",
        ".kkkkkkk.");
}
