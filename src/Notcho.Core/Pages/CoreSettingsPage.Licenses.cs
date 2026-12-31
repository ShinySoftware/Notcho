using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>
/// Settings ▸ General ▸ Open source licenses: Shiny, which Notcho is built on, at the top, then every library Notcho
/// ships with its license and version, each opening its source. The list is generated from the packages the app really
/// references (<see cref="OpenSourceLicenses"/>), so it says what's in this build.
/// </summary>
sealed partial class CoreSettingsPage
{
    /// <summary>The Shiny Platform logo's width, leading the page; its height follows the picture's 1200 × 383.</summary>
    const double PlatformLogoWidth = 320;
    /// <summary>ShinySoft's logo, smaller, under it; its height follows the picture's 800 × 272.</summary>
    const double ShinySoftLogoWidth = 150;

    /// <summary>Shiny's card, then a section for each group of libraries, in the order they're listed.</summary>
    void AddLicenseSections(IList<TableSection> sections)
    {
        sections.Add(this.ShinySection());
        foreach (var group in OpenSourceLicenses.All.GroupBy(x => x.Group))
        {
            // The last group says what the pieces are, and then what's true of the whole list.
            var footer = group.Key == OpenSourceGroup.Bundled ? this.l.LicensesBundledFooter + Environment.NewLine + Environment.NewLine + this.l.LicensesFooter : null;
            var section = Section(this.LicenseGroupName(group.Key), footer);
            foreach (var library in group)
                section.Cells.Add(this.LibraryRow(library));
            sections.Add(section);
        }
    }

    /// <summary>
    /// The top of the page: the Shiny Platform's logo, what Shiny is, and its website and GitHub; then, smaller, ShinySoft
    /// Technologies, who make it. Notcho is Shiny's showcase, so it comes first, as a card of its own rather than one more row.
    /// </summary>
    TableSection ShinySection()
    {
        var section = Section(this.l.BuiltOnShiny, null);
        var line = Ui.Label(this.l.BuiltOnShinyLine, 13, color: Ui.Secondary);
        line.HorizontalTextAlignment = TextAlignment.Center;
        line.HorizontalOptions = LayoutOptions.Center;
        line.MaxLines = 3;
        line.LineBreakMode = LineBreakMode.WordWrap;

        var links = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                Chip("shinylib.net", () => _ = this.launcher.OpenAsync("https://www.shinylib.net"), tint: SettingsLook.Cheese, symbol: "globe"),
                Chip("github.com/shinyorg", () => _ = this.launcher.OpenAsync("https://github.com/shinyorg"), tint: SettingsLook.Cheese, symbol: "chevron.left.forwardslash.chevron.right")
            }
        };

        // Filling the cell: a custom cell right-aligns content narrower than itself.
        var hero = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(0, 12, 0, 16),
            WidthRequest = CellContentWidth,
            Children = { Logo("Notcho.ShinyPlatformLogo.png", PlatformLogoWidth, 383.0 / 1200), line, links }
        };
        section.Cells.Add(new CustomCell { CustomContent = hero, IsSelectable = false, AutomationId = "BuiltOnShiny" });

        var maker = Ui.Label(this.l.MadeByShinySoft, 12, color: Ui.Secondary);
        maker.VerticalOptions = LayoutOptions.Center;
        var made = new HorizontalStackLayout
        {
            Spacing = 12,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                maker,
                Logo("Notcho.ShinyLogo.png", ShinySoftLogoWidth, 272.0 / 800),
                Chip("shinysoft.biz", () => _ = this.launcher.OpenAsync("https://shinysoft.biz"), symbol: "sparkles")
            }
        };
        var footer = new VerticalStackLayout { Padding = new Thickness(0, 6), WidthRequest = CellContentWidth, Children = { made } };
        section.Cells.Add(new CustomCell { CustomContent = footer, IsSelectable = false, AutomationId = "MadeByShinySoft" });
        return section;
    }

    /// <summary>A logo embedded in Core, at a width, as tall as its picture's proportions make it.</summary>
    static Image Logo(string resource, double width, double ratio) => new()
    {
        Source = ImageSource.FromStream(() => typeof(CoreSettingsPage).Assembly.GetManifestResourceStream(resource)!),
        WidthRequest = width,
        HeightRequest = Math.Round(width * ratio),
        Aspect = Aspect.AspectFit,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.Center
    };

    /// <summary>A library's row: its name over its license and version (and how it comes with Notcho), opening its source.</summary>
    CommandCell LibraryRow(OpenSourceLibrary library)
    {
        var details = new[] { library.License, library.Version, this.LicenseNote(library) }.Where(x => !String.IsNullOrEmpty(x));
        var url = library.Url;
        return new CommandCell
        {
            Title = library.Name,
            Description = String.Join(" · ", details),
            AutomationId = $"License.{library.Name}",
            Command = new Command(() => _ = this.launcher.OpenAsync(url))
        };
    }

    /// <summary>A group's heading, in the language Notcho shows.</summary>
    string LicenseGroupName(OpenSourceGroup group) => group switch
    {
        OpenSourceGroup.Shiny => this.l.LicensesGroupShiny,
        OpenSourceGroup.Microsoft => this.l.LicensesGroupMicrosoft,
        OpenSourceGroup.Others => this.l.LicensesGroupOthers,
        _ => this.l.LicensesGroupBundled
    };

    /// <summary>How a library comes with Notcho, when it isn't simply a package of its own.</summary>
    string? LicenseNote(OpenSourceLibrary library) => library.Note switch
    {
        OpenSourceNote.Through => this.l.LicenseThroughFormat(library.Via ?? ""),
        OpenSourceNote.CopiedIn => this.l.LicenseCopiedIn,
        OpenSourceNote.Helper => this.l.LicenseHelper,
        OpenSourceNote.IfInstalled => this.l.LicenseIfInstalled,
        _ => null
    };
}
