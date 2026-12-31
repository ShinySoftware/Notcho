using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>Pieces the Social, Code, Stocks and Contacts tabs share.</summary>
/// <remarks>Not a static class only so its strings can be looked up by it (see <see cref="L"/>).</remarks>
public sealed class TabParts
{
    /// <summary>The shared pieces' strings, for every tab that uses them (see <see cref="Strings"/>).</summary>
    internal static readonly TabPartsLocalized L = new(Strings.For<TabParts>());

    TabParts() { }

    /// <summary>The shared pieces' strings, for chips that word things the same way (a feed's "5 min ago").</summary>
    public static class Text
    {
        public static string ChooseInSettings => L.ChooseInSettings;
        public static string JustNow => L.JustNow;
        public static string MinutesAgoFormat(object minutes) => L.MinutesAgoFormat(minutes);
        public static string HoursAgoFormat(object hours) => L.HoursAgoFormat(hours);
        public static string DaysAgoFormat(object days) => L.DaysAgoFormat(days);
    }

    /// <summary>What a tab says before anything is set up in Settings, with the way there.</summary>
    public static View Empty(string symbol, Color tint, string title, string text, string action, Action tapped)
        => Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol(symbol, 16, tint), Ui.Label(title, 16, bold: true) } },
                Wrapped(Ui.Label(text, 12, color: Ui.Secondary)),
                new HorizontalStackLayout { Children = { Ui.Chip(action, tapped, selected: true, symbol: "gearshape.fill") } }
            }
        }, new Thickness(14, 12));

    /// <summary>A line in place of a list: loading, nothing there, or why it couldn't be read.</summary>
    public static View Message(string text)
        => Ui.Card(Wrapped(Ui.Label(text, 12, color: Ui.Secondary).Centered()), new Thickness(12, 24));

    /// <summary>
    /// Chips across the top, scrolling sideways when there are many, then anything else asked for and the way
    /// to Settings at the end.
    /// </summary>
    public static View Header(IReadOnlyList<FeedChip> chips, string? selected, Action<string> pick, Action openSettings, View? extra = null)
    {
        var strip = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var chip in chips)
        {
            var key = chip.Key;
            strip.Children.Add(Ui.Chip(chip.Name, () => pick(key), key == selected));
        }

        var right = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (extra != null)
            right.Children.Add(extra);
        right.Children.Add(Ui.SymbolButton("square.and.pencil", openSettings, 13, Ui.Secondary, L.ChooseInSettings, Ui.Raised, new Thickness(7, 5)));

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new ScrollView
                {
                    Orientation = ScrollOrientation.Horizontal,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                    Content = strip
                }.At(column: 0),
                right.At(column: 1)
            }
        };
    }

    /// <summary>
    /// A scrolling list in a card: the first rows built now, the rest a batch at a time once the tab is
    /// showing (see ClipboardTab), so a long list doesn't hold up the notch opening.
    /// </summary>
    public static View List<T>(View owner, IReadOnlyList<T> items, Func<T, View> row, double height, int first = 7, int batch = 8)
    {
        var rows = new VerticalStackLayout { Spacing = 2 };
        foreach (var item in items.Take(first))
            rows.Children.Add(row(item));

        var rest = items.Skip(first).ToList();
        void AddRest(int from)
        {
            // Switched away before the list was all in.
            if (!owner.IsLoaded)
                return;
            foreach (var item in rest.Skip(from).Take(batch))
                rows.Children.Add(row(item));
            if (from + batch < rest.Count)
                owner.Dispatcher.Dispatch(() => AddRest(from + batch));
        }
        void OnLoaded(object? sender, EventArgs e)
        {
            owner.Loaded -= OnLoaded;
            owner.Dispatcher.Dispatch(() => AddRest(0));
        }
        if (rest.Count > 0)
            owner.Loaded += OnLoaded;

        // It grows when the panel is dragged taller, up to its whole content (see GrowingList).
        return Ui.Card(GrowingList.Attach(owner, rows, height), new Thickness(6, 6));
    }

    /// <summary>A row of a list that opens something when clicked: lightens on hover, like every button here.</summary>
    public static Border Row(View content, Action tapped, string description)
    {
        var row = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(8, 6),
            Content = content
        }.Pressable(tapped);
        SemanticProperties.SetDescription(row, description);
        return row;
    }

    /// <summary>
    /// A round picture off the web, the <paramref name="fallback"/> letters on a tinted circle until it
    /// arrives (and for good when there isn't one).
    /// </summary>
    public static View Avatar(RemoteImages images, string? url, string fallback, double size, Color tint)
    {
        var image = new Image { WidthRequest = size, HeightRequest = size, Aspect = Aspect.AspectFill };
        var circle = Circle(size, tint, fallback, image);
        if (url != null)
        {
            if (images.Cached(url) is { } cached)
                image.Source = FromBytes(cached);
            else
                Load(images, url, image);
        }
        return circle;
    }

    /// <summary>A circle with letters on it, and a picture over them when <paramref name="image"/> has one.</summary>
    public static Border Circle(double size, Color tint, string letters, Image? image = null)
    {
        var initials = Ui.Label(letters, Math.Round(size * 0.38), bold: true, color: Ui.Text).Centered();
        initials.VerticalTextAlignment = TextAlignment.Center;
        var grid = new Grid { WidthRequest = size, HeightRequest = size, Children = { initials } };
        if (image != null)
            grid.Children.Add(image);
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Ellipse(),
            BackgroundColor = tint.WithAlpha(0.45f),
            WidthRequest = size,
            HeightRequest = size,
            VerticalOptions = LayoutOptions.Start,
            Content = grid
        };
    }

    static async void Load(RemoteImages images, string url, Image image)
    {
        var bytes = await images.GetAsync(url);
        if (bytes != null)
            image.Source = FromBytes(bytes);
    }

    public static ImageSource FromBytes(byte[] bytes) => ImageSource.FromStream(() => new MemoryStream(bytes));

    /// <summary>A label that wraps instead of being cut off, up to <paramref name="lines"/> lines.</summary>
    public static Label Wrapped(Label label, int lines = 3)
    {
        label.MaxLines = lines;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }

    public static string Age(TimeSpan ago) => ago switch
    {
        { TotalMinutes: < 1 } => L.JustNow,
        { TotalHours: < 1 } => L.MinutesAgoFormat((int)ago.TotalMinutes),
        { TotalDays: < 1 } => L.HoursAgoFormat((int)ago.TotalHours),
        { TotalDays: < 30 } => L.DaysAgoFormat((int)ago.TotalDays),
        _ => L.MonthsAgoFormat((int)(ago.TotalDays / 30))
    };

    /// <summary>1234 as 1.2K, 1234567 as 1.2M.</summary>
    public static string Count(int n) => n switch
    {
        >= 1_000_000 => L.MillionsFormat((n / 1_000_000d).ToString("0.#")),
        >= 1_000 => L.ThousandsFormat((n / 1_000d).ToString("0.#")),
        _ => n.ToString()
    };

    /// <summary>Opens a link with the head's launcher (taken from the container, never MAUI's static one, which a head may not set).</summary>
    public static void Open(ILauncher launcher, string link)
    {
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri))
            _ = launcher.OpenAsync(uri);
    }
}
