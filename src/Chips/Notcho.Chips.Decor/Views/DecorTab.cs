using Notcho.Chips;
using Notcho.Decor;
using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Decorations at a glance: a still of the theme that's up (or would be) on a small screen, what's up now and why, and
/// the few choices worth making from the notch: off, through the year or one all year, which theme and how the lights
/// move; and a button for each celebration that's on. The rest is on the Settings page, behind the gear.
/// </summary>
sealed class DecorTab : VerticalStackLayout
{
    const double Spacing6 = 6;

    readonly DecorSettings settings;
    readonly DecorPageLocalized words;

    public DecorTab(DecorService decor, DecorSettings settings, ChipTabHost host, DecorPageLocalized words, DecorTabLocalized l)
    {
        this.settings = settings;
        this.words = words;
        this.Spacing = 10;

        var showing = decor.Theme ?? settings.DecorTheme;
        // A still, not the lights moving: drawn once for each look and kept, so opening the tab costs nothing.
        var scene = DecorThemes.Scene(showing, settings, still: false);
        var png = DecorPreview.Png(scene, (int)Math.Round(Ui.ContentWidth * 2));
        this.Children.Add(new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            Content = new Image
            {
                Source = ImageSource.FromStream(() => new MemoryStream(png)),
                WidthRequest = Ui.ContentWidth,
                HeightRequest = Math.Round(Ui.ContentWidth * DecorPreview.ScreenHeight / DecorPreview.ScreenWidth),
                Aspect = Aspect.AspectFit,
                AutomationId = "DecorPreview"
            }
        });

        var status = DecorPage.StatusOf(decor, settings, words);
        if (decor.Theme == null)
            status = String.Join(" ", new[] { status, l.PreviewFormat(DecorPage.ThemeName(words, showing)) }.Where(s => s.Length > 0));
        this.Children.Add(Ui.Caption(status));

        View When(string name, DecorSchedule schedule, string symbol)
            => this.Chip(name, () => settings.DecorSchedule = schedule, settings.DecorSchedule == schedule, Ui.Blue, symbol);
        this.Children.Add(Row(
        [
            When(words.Off, DecorSchedule.Off, "xmark"),
            When(words.Seasons, DecorSchedule.Seasons, "calendar"),
            When(words.Always, DecorSchedule.Always, "infinity")
        ]));

        // A theme picked here is the one up all year: through the year, the date picks.
        View Theme(DecorTheme theme) => this.Chip(DecorPage.ThemeName(words, theme), () =>
        {
            settings.DecorTheme = theme;
            settings.DecorSchedule = DecorSchedule.Always;
        }, decor.Theme == theme, Ui.Green, DecorPage.ThemeSymbol(theme));
        this.Children.Add(SettingsKit.ChipRows(Enum.GetValues<DecorTheme>().Select(Theme), Ui.ContentWidth));

        View Motion(string name, DecorBlinkKind motion)
            => this.Chip(name, () => settings.DecorMotion = motion, settings.DecorMotion == motion, Ui.Orange);
        var row = new List<View>
        {
            Motion(words.Twinkle, DecorBlinkKind.Twinkle),
            Motion(words.Chase, DecorBlinkKind.Chase),
            Motion(words.Steady, DecorBlinkKind.Steady)
        };
        var gear = Ui.SymbolButton("gearshape.fill", () => host.OpenSettings(), 13, Ui.Secondary, l.Settings, Ui.Raised, new Thickness(7, 5));
        gear.VerticalOptions = LayoutOptions.Center;
        row.Add(gear);
        this.Children.Add(Row(row));

        // Celebrations, played over everything at once (slide shows too): the reason to have them on a tab.
        var celebrations = decor.CanCelebrate ? decor.CelebrationsOn : [];
        if (celebrations.Count > 0)
        {
            View Play(DecorCelebrationKind kind) => this.Chip(DecorPage.CelebrationName(words, kind), () => decor.Play(kind), false, Ui.Pink, DecorPage.CelebrationSymbol(kind));
            this.Children.Add(SettingsKit.ChipRows(celebrations.Select(Play), Ui.ContentWidth));
        }
    }

    /// <summary>A chip as wide as its text, so <see cref="SettingsKit.ChipRows"/> can pack them.</summary>
    View Chip(string text, Action tapped, bool selected, Color tint, string? symbol = null)
    {
        var chip = Ui.Chip(text, tapped, selected, tint, symbol);
        chip.WidthRequest = Math.Ceiling(Ui.Platform.TextWidth(text, 12, bold: true)) + 24 + (symbol != null ? 16 : 0);
        return chip;
    }

    static View Row(IEnumerable<View> views)
    {
        var row = new HorizontalStackLayout { Spacing = Spacing6 };
        foreach (var view in views)
            row.Children.Add(view);
        return row;
    }
}
