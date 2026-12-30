using Notcho.Services;
using Shiny.Controls.Office.Presentation;

namespace Notcho.Core.Tests;

/// <summary>
/// The deck card's missing fonts: the families a deck's text is set in, and of those the ones this computer can't draw as
/// they are, a font with a stand-in made to its measurements counting as there when the stand-in is.
/// </summary>
public class DeckFontsTests : IDisposable
{
    readonly List<string> made = [];

    [Fact]
    public async Task TheDecksTextFontsAreListedOnce()
    {
        var path = TestDecks.Write(new TestSlide("One"), new TestSlide("Two"));
        this.made.Add(path);
        var deck = await SlideDeck.OpenAsync(path);
        Assert.Equal(["Helvetica"], DeckFonts.Used(deck));
    }

    [Fact]
    public void OnlyWhatTheComputerLacksIsMissing()
    {
        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Arial", "Carlito" };
        var missing = DeckFonts.Missing(["Arial", "Calibri", "Cambria", "Brand Sans", "arial"], installed.Contains);
        Assert.Equal(["Cambria", "Brand Sans"], missing);
    }

    [Fact]
    public void AStandInIsOnlyEnoughWhenItsThere()
        => Assert.Equal(["Calibri"], DeckFonts.Missing(["Calibri"], _ => false));

    public void Dispose()
    {
        foreach (var path in this.made.Where(File.Exists))
            File.Delete(path);
    }
}
