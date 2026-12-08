using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Files to convert, one row each: what it is, the formats it can become, a size for pictures and movies,
/// and how its conversion is going. Files dropped on the notch land here (or in the tray, which offers the
/// converter too). Built again whenever anything changes, except a movie's progress, which moves in place
/// (see <see cref="ShowProgress"/>).
/// </summary>
sealed class ConverterTab : VerticalStackLayout, IDisposable
{
    const int MaxShown = 4;
    const double DropHeight = 112;
    const double RowHeight = 86;

    readonly ConverterTabLocalized l;
    readonly ConverterService converter;
    /// <summary>The rows converting: their status line and, for a movie, its filled bar, moved on in place.</summary>
    readonly List<(ConvertItem Item, Label Status, Grid? Fill)> converting = [];
    /// <summary>The sliding bars of rows still reading or waiting: stopped on Dispose, as Unloaded can't be counted on.</summary>
    readonly List<View> sliders = [];
    bool disposed;

    public ConverterTab(ConverterService converter, FileTrayService tray, MetadataEntry editor, ConverterTabLocalized l)
    {
        this.l = l;
        this.converter = converter;
        this.Spacing = 10;
        this.Shape = ShapeOf(converter);
        var items = converter.Items;

        if (items.Count == 0)
        {
            this.Children.Add(this.Empty(converter));
            return;
        }

        var rows = new VerticalStackLayout { Spacing = 8 };
        foreach (var item in items)
            rows.Children.Add(this.Row(converter, tray, editor, item));
        // A long list scrolls rather than growing the notch down the screen, unless the panel is dragged taller.
        this.Children.Add(items.Count > MaxShown
            ? GrowingList.Attach(this, rows, MaxShown * (RowHeight + 8))
            : rows);

        var ready = items.Count(i => i.State == ConvertState.Ready);
        var working = items.Count(i => i.State == ConvertState.Converting);
        var buttons = new HorizontalStackLayout { Spacing = 6 };
        if (ready > 1)
            buttons.Children.Add(Ui.Chip(l.ConvertAllFormat(ready), () => _ = converter.ConvertAllAsync(), selected: true, tint: Ui.Purple, symbol: "arrow.triangle.2.circlepath"));
        var done = items.Where(i => i.OutputPath != null).Select(i => i.OutputPath!).ToList();
        if (done.Count > 0)
            buttons.Children.Add(Ui.Chip(l.Reveal, () => tray.Actions.Reveal(done), symbol: "folder.fill"));
        buttons.Children.Add(Ui.Chip(l.Clear, converter.Clear, tint: Ui.Red, symbol: "trash.fill"));

        var count = items.Count == 1 ? l.OneFile : l.FilesFormat(items.Count);
        this.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Label(working > 0 ? l.CountConvertingFormat(count) : l.CountDropMoreFormat(count), 11, color: Ui.Secondary).At(column: 0),
                buttons.At(column: 1)
            }
        });
    }

    /// <summary>What the tab was built from: <see cref="ShapeOf"/> when it was made.</summary>
    public string Shape { get; }

    /// <summary>
    /// Everything the tab is built from but a movie's progress, which <see cref="ShowProgress"/> moves in place.
    /// The same shape as when it was built: only the progress changed, and the tab needn't be built again.
    /// </summary>
    public static string ShapeOf(ConverterService converter) => String.Join('/', converter.Items.Select(i => String.Join('|',
        i.Id, i.Kind, i.Format, i.Details, String.Join(',', i.Targets.Select(t => t.Id)), i.Target?.Id, i.Size, i.Quality, i.Width, i.Height,
        i.SourceBytes, i.OutputBytes, i.State, i.Started != null, i.Progress != null, i.OutputPath, i.Error,
        i.Metadata is { } m ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m) : 0,
        i.EditedMetadata is { } e ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e) : 0,
        i.MetadataChoice, String.Join(',', i.MetadataChoices))));

    /// <summary>A movie's percentage, time left and bar, as far as it has got now.</summary>
    public void ShowProgress()
    {
        foreach (var (item, status, fill) in this.converting)
        {
            var (text, color) = this.StatusText(this.converter, item);
            status.Text = text;
            status.TextColor = color;
            if (fill != null && item.Progress is { } p)
            {
                var done = Math.Clamp(p, 0, 1);
                fill.ColumnDefinitions[0].Width = new GridLength(Math.Max(done, 0.001), GridUnitType.Star);
                fill.ColumnDefinitions[1].Width = new GridLength(Math.Max(1 - done, 0.001), GridUnitType.Star);
            }
        }
    }

    View Empty(ConverterService converter)
    {
        var reads = new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                Ui.Label(this.l.ReadsPicturesFormat(converter.ReadsImages), 10, color: Ui.Tertiary).Centered(),
                Ui.Label(this.l.ReadsDocumentsFormat(converter.ReadsDocuments), 10, color: Ui.Tertiary).Centered(),
                Ui.Label(this.l.ReadsMoviesFormat(converter.ReadsMovies), 10, color: Ui.Tertiary).Centered()
            }
        };
        var symbol = Ui.Symbol("arrow.triangle.2.circlepath", 24, Ui.Purple);
        symbol.HorizontalOptions = LayoutOptions.Center;
        return new Border
        {
            Stroke = Ui.Separator,
            StrokeThickness = 1.5,
            StrokeDashArray = [5, 4],
            StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius },
            BackgroundColor = Ui.Surface.WithAlpha(0.5f),
            MinimumHeightRequest = DropHeight,
            Padding = new Thickness(12, 14),
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    symbol,
                    Ui.Label(this.l.DropToConvert, 13, bold: true).Centered(),
                    Ui.Label(this.l.DropToConvertDetail, 11, color: Ui.Secondary).Centered(),
                    reads
                }
            }
        };
    }

    View Row(ConverterService converter, FileTrayService tray, MetadataEntry editor, ConvertItem item)
    {
        var png = Ui.Platform.FileIcon(item.Path, 64);
        var icon = new Image
        {
            Source = png == null ? null : ImageSource.FromStream(() => new MemoryStream(png)),
            WidthRequest = 36,
            HeightRequest = 36,
            Aspect = Aspect.AspectFit,
            VerticalOptions = LayoutOptions.Start
        };

        var name = Ui.Label(item.Name, 13, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.MaxLines = 1;

        var status = this.Status(converter, item);
        var info = new VerticalStackLayout { Spacing = 4, Children = { name, status } };
        var saving = Saving(item);
        if (saving != null)
            info.Children.Add(saving);
        if (item.State == ConvertState.Converting)
        {
            info.Children.Add(this.ProgressBar(item, out var fill));
            this.converting.Add((item, status, fill));
        }
        var choices = this.Choices(converter, item);
        if (choices != null)
            info.Children.Add(choices);
        var sizing = SizeAndQuality(converter, item);
        if (sizing != null)
            info.Children.Add(sizing);
        var metadata = this.Metadata(converter, editor, item);
        if (metadata != null)
            info.Children.Add(metadata);

        var grid = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(36), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                icon.At(column: 0),
                info.At(column: 1),
                this.Actions(converter, tray, item).At(column: 2)
            }
        };
        return Ui.Card(grid, new Thickness(10, 8));
    }

    /// <summary>What it is, or how the conversion went.</summary>
    Label Status(ConverterService converter, ConvertItem item)
    {
        var (text, color) = this.StatusText(converter, item);
        var label = Ui.Label(text, 11, color: color);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }

    (string Text, Color Color) StatusText(ConverterService converter, ConvertItem item)
        => item.State switch
        {
            ConvertState.Reading => (this.l.LookingAtIt, Ui.Secondary),
            ConvertState.Converting when item.Started == null => (this.l.WaitingToConvertFormat(item.Target?.Name ?? ""), Ui.Secondary),
            ConvertState.Converting => (this.Progress(item, converter.Now) is { } progress ? this.l.ConvertingToFormat(item.Target?.Name ?? "", progress) : this.l.ConvertingToNoProgressFormat(item.Target?.Name ?? ""), Ui.Purple),
            ConvertState.Done => (this.l.SavedAsFormat(System.IO.Path.GetFileName(item.OutputPath) ?? ""), Ui.Green),
            ConvertState.Failed => (this.l.CouldNotConvertFormat(item.Error ?? ""), Ui.Red),
            ConvertState.Unsupported => (Join(item.Format, item.Details ?? this.l.NothingConverts), Ui.Orange),
            _ => (Join(item.Format, item.Details), Ui.Secondary)
        };

    /// <summary>"42% · about 1:10 left", as much as is known; null when nothing is.</summary>
    string? Progress(ConvertItem item, DateTimeOffset now)
    {
        if (item.Progress is not { } p)
            return null;
        var percent = p.ToString("P0");
        return item.Remaining(now) is { } r
            ? this.l.ProgressLeftFormat(percent, r.TotalMinutes >= 1 ? this.l.AboutMinutesLeftFormat((int)r.TotalMinutes, r.Seconds.ToString("00")) : this.l.AboutSecondsLeftFormat(Math.Max(1, (int)Math.Ceiling(r.TotalSeconds))))
            : percent;
    }

    /// <summary>
    /// A thin bar under the status: filled as far as a movie has got, or a segment sliding back and forth
    /// while a picture or document converts (they don't say how far along they are).
    /// </summary>
    /// <param name="fill">A movie's filled part, to move on in place; null for the sliding segment.</param>
    View ProgressBar(ConvertItem item, out Grid? fill)
    {
        const double height = 4;
        var track = new Grid { HeightRequest = height, Margin = new Thickness(0, 2, 0, 0) };
        track.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Separator });

        if (item.Progress is { } p)
        {
            var done = Math.Clamp(p, 0, 1);
            fill = new Grid { ColumnDefinitions = [new ColumnDefinition(new GridLength(Math.Max(done, 0.001), GridUnitType.Star)), new ColumnDefinition(new GridLength(Math.Max(1 - done, 0.001), GridUnitType.Star))] };
            fill.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Purple }.At(column: 0));
            track.Children.Add(fill);
            return track;
        }

        fill = null;
        var segment = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = height / 2 },
            BackgroundColor = Ui.Purple,
            WidthRequest = 60,
            HorizontalOptions = LayoutOptions.Start
        };
        track.Children.Add(segment);
        this.sliders.Add(segment);
        // Slides while on screen, from the first moment the track has a width (it can have none yet when it's
        // loaded), and again when it comes back on screen. One loop at a time.
        var shown = false;
        var sliding = false;
        async Task SlideAsync()
        {
            if (sliding || !shown || this.disposed || track.Width <= segment.WidthRequest)
                return;
            sliding = true;
            try
            {
                while (shown && !this.disposed && track.Width > segment.WidthRequest)
                {
                    await segment.TranslateToAsync(track.Width - segment.WidthRequest, 0, 700, Easing.CubicInOut);
                    if (shown && !this.disposed)
                        await segment.TranslateToAsync(0, 0, 700, Easing.CubicInOut);
                }
            }
            finally
            {
                sliding = false;
            }
        }
        track.Loaded += (_, _) =>
        {
            shown = true;
            _ = SlideAsync();
        };
        track.Unloaded += (_, _) => shown = false;
        track.SizeChanged += (_, _) => _ = SlideAsync();
        return track;
    }

    static string Join(string? format, string? details) => String.Join(" · ", new[] { format, details }.Where(s => !String.IsNullOrEmpty(s)));

    /// <summary>The formats it can become: chips, the chosen one filled.</summary>
    View? Choices(ConverterService converter, ConvertItem item)
    {
        if (item.Targets.Count == 0 || item.State is ConvertState.Reading or ConvertState.Unsupported or ConvertState.Converting)
            return null;

        // In rows that fit beside the buttons, as many to a row as fit: a single row ran on under Convert once a
        // picture also offered its own format twice ("PNG (resized)", "PNG (same)"). Not a wrapping layout, which
        // doesn't measure right on the AppKit head; each chip's width is worked out from its text.
        const double spacing = 5;
        var rows = new VerticalStackLayout { Spacing = 4 };
        var row = new HorizontalStackLayout { Spacing = spacing };
        var to = Ui.Label(this.l.To, 11, color: Ui.Tertiary);
        to.VerticalOptions = LayoutOptions.Center;
        row.Children.Add(to);
        rows.Children.Add(row);
        var used = Ui.Platform.TextWidth(this.l.To, 11, false);
        foreach (var target in item.Targets)
        {
            var width = Ui.Platform.TextWidth(target.Name, 11, true) + 16;
            if (used + spacing + width > ChoicesWidth)
            {
                // The next row starts under the first chip, past "to".
                row = new HorizontalStackLayout { Spacing = spacing, Margin = new Thickness(Ui.Platform.TextWidth(this.l.To, 11, false) + spacing, 0, 0, 0) };
                rows.Children.Add(row);
                used = Ui.Platform.TextWidth(this.l.To, 11, false);
            }
            row.Children.Add(Small(target.Name, item.Target == target, Ui.Purple, () => converter.Choose(item.Id, target)));
            used += spacing + width;
        }
        return rows;
    }

    /// <summary>The room a row of format chips has: the card less its icon, the buttons beside it, and the gaps.</summary>
    const double ChoicesWidth = Ui.ContentWidth - 20 - 36 - 150 - 20;

    /// <summary>
    /// Its size and quality, on a line of their own under the formats: one chip each that steps through the
    /// choices, rather than a row more of chips. The size offers only what makes it smaller; the quality shows
    /// only where the chosen format gives up detail for it (not PNG, say).
    /// </summary>
    static View? SizeAndQuality(ConverterService converter, ConvertItem item)
    {
        if (item.Targets.Count == 0 || item.State is ConvertState.Reading or ConvertState.Unsupported or ConvertState.Converting)
            return null;

        var row = new HorizontalStackLayout { Spacing = 5 };
        var sizes = item.CanResize ? item.Sizes : [];
        if (sizes.Count > 1)
        {
            var next = ConverterService.NextSize(sizes, item.Size);
            row.Children.Add(Small(ConverterService.SizeName(item.Size, item.Kind, item.Width, item.Height), item.Size != ConvertSize.Original, Ui.Teal, () => converter.Choose(item.Id, next), "arrow.up.left.and.arrow.down.right"));
        }
        if (item.CanChooseQuality)
        {
            var next = (ConvertQuality)(((int)item.Quality + 1) % Enum.GetValues<ConvertQuality>().Length);
            row.Children.Add(Small(ConverterService.QualityName(item.Quality), item.Quality != ConvertQuality.High, Ui.Orange, () => converter.Choose(item.Id, next), "dial.medium"));
        }
        return row.Children.Count == 0 ? null : row;
    }

    /// <summary>Once converted, how big the result came out against the original: "1.2 MB, 73% smaller".</summary>
    static View? Saving(ConvertItem item)
    {
        if (item.State != ConvertState.Done || item.OutputBytes is not { } after || item.SourceBytes is not { } before)
            return null;
        var label = Ui.Label(ConverterService.Saving(before, after), 11, color: Ui.Secondary);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }

    /// <summary>
    /// What metadata it has, whether it records where it was taken above all, and what to do with it: keep it, take
    /// the location out, remove it all, or edit the main fields (in the quick entry popup, since the notch never
    /// takes the keyboard).
    /// </summary>
    View? Metadata(ConverterService converter, MetadataEntry editor, ConvertItem item)
    {
        if (item.Metadata is not { } metadata || item.State is ConvertState.Reading or ConvertState.Unsupported or ConvertState.Converting)
            return null;

        var color = metadata.HasLocation ? Ui.Orange : Ui.Tertiary;
        var summary = new HorizontalStackLayout { Spacing = 4 };
        if (metadata.HasLocation)
            summary.Children.Add(Ui.Symbol("location.fill", 9, color).CenteredVertically());
        summary.Children.Add(Ui.Label(ConverterMetadata.Summary(metadata, item.Kind), 10, color: color));

        var row = new HorizontalStackLayout { Spacing = 5 };
        row.Children.Add(Ui.Label(this.l.Metadata, 11, color: Ui.Tertiary));
        foreach (var choice in converter.MetadataChoices(item))
        {
            void Tapped()
            {
                if (choice == MetadataChoice.Edit)
                    editor.Show(item);
                else
                    converter.Choose(item.Id, choice);
            }
            row.Children.Add(Small(ConverterMetadata.Name(choice), item.MetadataChoice == choice, Ui.Yellow, Tapped, choice == MetadataChoice.Edit ? "pencil" : null));
        }
        foreach (var label in row.Children.OfType<Label>())
            label.VerticalOptions = LayoutOptions.Center;

        return new VerticalStackLayout { Spacing = 4, Children = { summary, row } };
    }

    /// <summary>A chip a size down from <see cref="Ui.Chip"/>: rows carry several.</summary>
    static View Small(string text, bool selected, Color tint, Action tapped, string? symbol = null)
    {
        var ink = selected ? Colors.Black : Ui.Text;
        var content = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (symbol != null)
            content.Children.Add(Ui.Symbol(symbol, 9, ink));
        content.Children.Add(new Label { Text = text, FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = ink, VerticalTextAlignment = TextAlignment.Center });
        return new Border
        {
            AutomationId = text,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = selected ? tint : Ui.Separator,
            HeightRequest = 20,
            Padding = new Thickness(8, 0),
            Content = content
        }.Pressable(tapped);
    }

    View Actions(ConverterService converter, FileTrayService tray, ConvertItem item)
    {
        var stack = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        switch (item.State)
        {
            case ConvertState.Ready:
            case ConvertState.Failed:
                stack.Children.Add(Ui.Chip(item.State == ConvertState.Failed ? this.l.TryAgain : this.l.Convert, () => _ = converter.ConvertAsync(item.Id), selected: true, tint: Ui.Purple));
                break;

            case ConvertState.Converting:
            case ConvertState.Reading:
                stack.Children.Add(new ActivityIndicator { IsRunning = true, Color = Ui.Purple, WidthRequest = 18, HeightRequest = 18 });
                break;

            case ConvertState.Done when item.OutputPath is { } output:
                stack.Children.Add(Ui.SymbolButton("arrow.up.forward.app", () => tray.Actions.Open(output), 13, Ui.Text, this.l.Open));
                stack.Children.Add(Ui.SymbolButton("folder.fill", () => tray.Actions.Reveal([output]), 13, Ui.Text, this.l.Reveal));
                stack.Children.Add(Ui.SymbolButton("tray.and.arrow.down.fill", () => tray.Add([output]), 13, Ui.Teal, this.l.AddToTray));
                break;
        }
        if (item.State != ConvertState.Converting)
            stack.Children.Add(Ui.SymbolButton("xmark", () => converter.Remove(item.Id), 11, Ui.Tertiary, this.l.Remove));

        return stack;
    }

    /// <summary>The panel replaced this body: the bars stop sliding, whether or not Unloaded comes.</summary>
    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        foreach (var slider in this.sliders)
            slider.CancelAnimations();
    }
}
