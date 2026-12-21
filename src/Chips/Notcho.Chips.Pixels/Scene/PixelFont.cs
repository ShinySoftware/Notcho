namespace Notcho.Pixels;

/// <summary>
/// The letters the characters speak in: capitals five pixels high, drawn as the sprites are so they belong to the scene and
/// are the same on every head. An accent is a pixel or two over its letter, a clear row between them.
/// </summary>
static class PixelFont
{
    /// <summary>From one line's top to the next: the accent and its gap, the letter, and the row a cedilla hangs in.</summary>
    public const int LineHeight = 8;
    const int AccentRows = 2;
    const int LetterRows = 5;
    const int SpaceWidth = 2;

    static readonly Dictionary<char, string[]> Letters = new()
    {
        ['A'] = ".#. #.# ### #.# #.#".Split(' '),
        ['B'] = "##. #.# ##. #.# ##.".Split(' '),
        ['C'] = ".## #.. #.. #.. .##".Split(' '),
        ['D'] = "##. #.# #.# #.# ##.".Split(' '),
        ['E'] = "### #.. ##. #.. ###".Split(' '),
        ['F'] = "### #.. ##. #.. #..".Split(' '),
        ['G'] = ".## #.. #.# #.# .##".Split(' '),
        ['H'] = "#.# #.# ### #.# #.#".Split(' '),
        ['I'] = "### .#. .#. .#. ###".Split(' '),
        ['J'] = "..# ..# ..# #.# .#.".Split(' '),
        ['K'] = "#.# #.# ##. #.# #.#".Split(' '),
        ['L'] = "#.. #.. #.. #.. ###".Split(' '),
        ['M'] = "#...# ##.## #.#.# #...# #...#".Split(' '),
        ['N'] = "#..# ##.# #.## #..# #..#".Split(' '),
        ['O'] = "### #.# #.# #.# ###".Split(' '),
        ['P'] = "### #.# ### #.. #..".Split(' '),
        ['Q'] = "### #.# #.# ### ..#".Split(' '),
        ['R'] = "##. #.# ##. #.# #.#".Split(' '),
        ['S'] = "### #.. ### ..# ###".Split(' '),
        ['T'] = "### .#. .#. .#. .#.".Split(' '),
        ['U'] = "#.# #.# #.# #.# ###".Split(' '),
        ['V'] = "#.# #.# #.# #.# .#.".Split(' '),
        ['W'] = "#...# #...# #.#.# ##.## #...#".Split(' '),
        ['X'] = "#.# #.# .#. #.# #.#".Split(' '),
        ['Y'] = "#.# #.# .#. .#. .#.".Split(' '),
        ['Z'] = "### ..# .#. #.. ###".Split(' '),
        ['0'] = ".#. #.# #.# #.# .#.".Split(' '),
        ['1'] = ".#. ##. .#. .#. ###".Split(' '),
        ['2'] = "##. ..# .#. #.. ###".Split(' '),
        ['3'] = "### ..# .## ..# ###".Split(' '),
        ['4'] = "#.# #.# ### ..# ..#".Split(' '),
        ['5'] = "### #.. ##. ..# ##.".Split(' '),
        ['6'] = ".## #.. ### #.# ###".Split(' '),
        ['7'] = "### ..# ..# .#. .#.".Split(' '),
        ['8'] = "### #.# ### #.# ###".Split(' '),
        ['9'] = "### #.# ### ..# ##.".Split(' '),
        ['.'] = ". . . . #".Split(' '),
        [','] = ".. .. .. .# #.".Split(' '),
        ['!'] = "# # # . #".Split(' '),
        ['?'] = "### ..# .## ... .#.".Split(' '),
        ['\''] = "# # . . .".Split(' '),
        ['-'] = "... ... ### ... ...".Split(' '),
        [':'] = ". # . # .".Split(' '),
        ['%'] = "#.# ..# .#. #.. #.#".Split(' '),
        ['¿'] = ".#. ... ##. #.. ###".Split(' '),
        ['¡'] = "# . # # #".Split(' '),
    };

    /// <summary>The letter under each accent, and the accent: where its pixels go says which it is.</summary>
    static readonly Dictionary<char, (char Letter, string Accent)> Accented = new()
    {
        ['Á'] = ('A', "..#"), ['É'] = ('E', "..#"), ['Í'] = ('I', "..#"), ['Ó'] = ('O', "..#"), ['Ú'] = ('U', "..#"),
        ['À'] = ('A', "#.."), ['È'] = ('E', "#.."), ['Ù'] = ('U', "#.."),
        ['Â'] = ('A', ".#."), ['Ê'] = ('E', ".#."), ['Î'] = ('I', ".#."), ['Ô'] = ('O', ".#."), ['Û'] = ('U', ".#."),
        ['Ë'] = ('E', "#.#"), ['Ï'] = ('I', "#.#"), ['Ü'] = ('U', "#.#"), ['Ñ'] = ('N', ".##.")
    };

    /// <summary>Whether everything in a line can be drawn.</summary>
    public static bool Knows(string text) => text.All(c => c == ' ' || Shape(c) != null);

    /// <summary>A letter's rows with its accent and what hangs under it; null for one there's no drawing of.</summary>
    static (string[] Rows, string? Accent, bool Cedilla)? Shape(char c)
    {
        var upper = Char.ToUpperInvariant(c == '\u2019' ? '\'' : c);
        if (Letters.TryGetValue(upper, out var rows))
            return (rows, null, false);
        if (Accented.TryGetValue(upper, out var accented))
            return (Letters[accented.Letter], accented.Accent, false);
        return upper == 'Ç' ? (Letters['C'], null, true) : null;
    }

    static int WidthOf(char c) => c == ' ' ? SpaceWidth : Shape(c)?.Rows[0].Length ?? 0;

    /// <summary>How wide a line is, with a clear pixel between its letters.</summary>
    public static int Width(string text) => text.Length == 0 ? 0 : text.Sum(WidthOf) + text.Length - 1;

    /// <summary>Broken at its spaces into lines no wider than <paramref name="width"/>; a longer word has a line to itself.</summary>
    public static IReadOnlyList<string> Wrap(string text, int width)
    {
        List<string> lines = [];
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line == "" ? word : line + " " + word;
            if (line != "" && Width(longer) > width)
            {
                lines.Add(line);
                longer = word;
            }
            line = longer;
        }
        if (line != "")
            lines.Add(line);
        return lines;
    }

    /// <summary>Draws one line with its top left at (x, y).</summary>
    public static void Draw(PixelCanvas canvas, string text, int x, int y, uint colour)
    {
        foreach (var c in text)
        {
            if (Shape(c) is { } shape)
            {
                if (shape.Accent != null)
                    Row(shape.Accent, x, y);
                for (var row = 0; row < LetterRows; row++)
                    Row(shape.Rows[row], x, y + AccentRows + row);
                if (shape.Cedilla)
                    canvas.Set(x + 1, y + AccentRows + LetterRows, colour);
            }
            x += WidthOf(c) + 1;
        }

        void Row(string pixels, int left, int top)
        {
            foreach (var column in Enumerable.Range(0, pixels.Length).Where(i => pixels[i] == '#'))
                canvas.Set(left + column, top, colour);
        }
    }
}
