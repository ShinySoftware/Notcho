using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Settings ▸ General ▸ Open source licenses: the generated list (scripts/licenses.py) says something real for every
/// library, and the page opens by its id.
/// </summary>
public sealed class OpenSourceLicensesTests
{
    [Fact]
    public void ListsLibraries() => Assert.NotEmpty(OpenSourceLicenses.All);

    [Fact]
    public void EveryLibraryHasALicenseAndAWebAddress()
    {
        foreach (var library in OpenSourceLicenses.All)
        {
            Assert.False(String.IsNullOrWhiteSpace(library.License), library.Name);
            Assert.True(Uri.TryCreate(library.Url, UriKind.Absolute, out var url), library.Name);
            Assert.True(url!.Scheme is "https" or "http", library.Name);
        }
    }

    [Fact]
    public void EveryPackageHasAVersion()
        => Assert.All(OpenSourceLicenses.All.Where(x => x.Note == OpenSourceNote.None), x => Assert.False(String.IsNullOrWhiteSpace(x.Version), x.Name));

    [Fact]
    public void NoLibraryIsListedTwice()
        => Assert.Equal(OpenSourceLicenses.All.Count, OpenSourceLicenses.All.Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());

    [Fact]
    public void ALibraryInsideAnotherSaysWhich()
        => Assert.All(OpenSourceLicenses.All.Where(x => x.Note == OpenSourceNote.Through), x => Assert.False(String.IsNullOrWhiteSpace(x.Via), x.Name));

    [Fact]
    public void GroupsComeInOrderWithShinyFirst()
    {
        var groups = OpenSourceLicenses.All.Select(x => x.Group).ToList();
        Assert.Equal(OpenSourceGroup.Shiny, groups[0]);
        Assert.Equal(groups.OrderBy(g => g), groups);
    }

    /// <summary>The Shiny libraries the README's Libraries table names as Notcho's.</summary>
    [Theory]
    [InlineData("Shiny.Core")]
    [InlineData("Shiny.Hosting.Maui")]
    [InlineData("Shiny.Maui.Controls")]
    [InlineData("Shiny.Calendar")]
    [InlineData("Shiny.Contacts")]
    [InlineData("Shiny.Gps")]
    [InlineData("Shiny.Extensions.Stores")]
    [InlineData("Shiny.Extensions.DependencyInjection")]
    [InlineData("Shiny.DocumentDb.Sqlite")]
    [InlineData("Shiny.Net.Discovery")]
    [InlineData("Shiny.Net.Http")]
    [InlineData("Shiny.Net.HttpServer")]
    [InlineData("Shiny.UniversalHubs")]
    [InlineData("Shiny.Blazor.Controls")]
    [InlineData("Shiny.Maui.Controls.Office")]
    [InlineData("Shiny.ScreenRecorder")]
    [InlineData("Shiny.Speech")]
    [InlineData("Shiny.Speech.Whisper")]
    [InlineData("Shiny.Speech.Parakeet")]
    public void ListsShinyLibrary(string package)
        => Assert.Contains(OpenSourceLicenses.All, x => x.Name == package && x.Group == OpenSourceGroup.Shiny && x.License == "MIT");

    [Theory]
    [InlineData("xunit.v3")]
    [InlineData("Shiny.Extensions.Localization.Generator")]
    [InlineData("Microsoft.Maui.DevFlow.Agent")]
    [InlineData("Microsoft.AspNetCore.Components.WebAssembly.DevServer")]
    [InlineData("Shiny.Net.HttpServer.Testing")]
    public void LeavesOutWhatDoesNotShip(string package)
        => Assert.DoesNotContain(OpenSourceLicenses.All, x => x.Name == package);

    [Fact]
    public void ThePageOpensByItsId()
    {
        Assert.Equal("Licenses", CorePages.Page(CorePages.Licenses));
        Assert.Equal(CorePages.General, CorePages.Under(CorePages.Licenses));
        Assert.Equal(CorePages.General, CorePages.Page(CorePages.About));
        // Back from a feature's page goes to the list it's in; a page with a chip of its own goes nowhere else.
        Assert.Equal(CorePages.More, CorePages.Under("Computers"));
        Assert.Equal(CorePages.Notch, CorePages.Under(CorePages.Notch));
    }
}
