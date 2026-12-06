using Notcho.Services.Deck;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Screenshots and screen recordings. Along the top, what to take (a screenshot, or a recording as a movie or a GIF)
/// and the delay; then one tile for each thing it can be of (an area, a window, a screen), which takes it at once; then
/// the options; and the latest captures, with what can be done with the one picked. Built again whenever anything
/// changes; the recording's length ticks in place.
/// </summary>
sealed class CaptureTab : VerticalStackLayout, ILiveView
{
    const int RecentShown = 6;
    const double ThumbnailHeight = 54;

    /// <summary>Each scope, its symbol, and its name in English for its automation id.</summary>
    static readonly (CaptureScope Scope, string Symbol, string Id)[] Scopes =
    [
        (CaptureScope.Area, "rectangle.dashed", "Area"),
        (CaptureScope.Window, "macwindow", "Window"),
        (CaptureScope.Screen, "display", "Screen")
    ];

    readonly CaptureService capture;
    readonly CaptureTabLocalized l;
    Label? elapsed;

    /// <param name="foldAway">Folds the panel back to the peek, before anything is picked or captured.</param>
    /// <param name="openTab">Opens another tab: the Converter, once a capture is handed to it.</param>
    public CaptureTab(CaptureService capture, Action foldAway, Action<string> openTab, CaptureTabLocalized l)
    {
        this.capture = capture;
        this.l = l;
        this.Spacing = 10;

        var mode = capture.Mode;
        this.Children.Add(this.Header(mode));

        if (capture.IsBusy)
            this.Children.Add(this.Busy());
        else if (capture.WindowList is { } windows)
            this.Children.Add(this.WindowList(windows, foldAway));
        else
            this.Children.Add(this.Tiles(mode, foldAway));

        if (!capture.IsBusy)
        {
            this.Children.Add(this.Options(mode));
            if (capture.Permission == CapturePermission.Denied)
                this.Children.Add(this.PermissionCard());
            var note = capture.Message ?? capture.Note;
            if (note != null)
                this.Children.Add(TabParts.Wrapped(Ui.Label(note, 11, color: capture.Message != null ? Ui.Orange : Ui.Tertiary), 2));
        }

        this.Children.Add(this.Recent(openTab));
    }

    public void Tick()
    {
        if (this.elapsed != null && this.capture.State == CaptureState.Recording)
            this.elapsed.Text = this.l.RecordingElapsedFormat(Durations.Elapsed(this.capture.Elapsed));
    }

    // ---------------------------------------------------------------------------------------------
    // What to take
    // ---------------------------------------------------------------------------------------------

    View Header(CaptureMode mode)
    {
        var busy = this.capture.IsBusy;
        var left = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        left.Children.Add(this.ModeChip(this.l.Screenshot, "camera.fill", mode == CaptureMode.Screenshot, busy, () => this.capture.Mode = CaptureMode.Screenshot));
        left.Children.Add(this.ModeChip(this.l.Record, "record.circle", mode == CaptureMode.Record, busy, () => this.capture.Mode = CaptureMode.Record));
        if (mode == CaptureMode.Record && this.capture.CanMakeGif)
        {
            var output = this.capture.Output;
            left.Children.Add(new BoxView { WidthRequest = 1, HeightRequest = 16, Color = Ui.Separator, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(2, 0) });
            left.Children.Add(this.ModeChip(this.l.Movie, "film", output == CaptureOutput.Movie, busy, () => this.capture.Output = CaptureOutput.Movie));
            left.Children.Add(this.ModeChip(this.l.Gif, "photo.stack", output == CaptureOutput.Gif, busy, () => this.capture.Output = CaptureOutput.Gif));
        }

        var delay = this.capture.Delay;
        var delayChip = Ui.Chip(delay == 0 ? this.l.NoDelay : this.l.DelayFormat(delay), this.capture.NextDelay, selected: delay > 0, tint: Ui.Orange, symbol: "timer");
        delayChip.IsEnabled = !busy;

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                left.At(column: 0),
                delayChip.At(column: 1)
            }
        };
    }

    View ModeChip(string name, string symbol, bool selected, bool busy, Action tapped)
    {
        var chip = Ui.Chip(name, tapped, selected, symbol: symbol);
        chip.IsEnabled = !busy;
        return chip;
    }

    /// <summary>One tile for each scope; one this desktop can't do for the mode is dimmed and says so.</summary>
    View Tiles(CaptureMode mode, Action foldAway)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        var tint = mode == CaptureMode.Screenshot ? Ui.Blue : Ui.Red;
        for (var i = 0; i < Scopes.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var (scope, symbol, id) = Scopes[i];
            var supported = this.capture.Supports(mode, scope);
            var detail = supported ? this.TileDetail(mode, scope) : this.l.NotOnThisDesktop;
            grid.Children.Add(this.Tile(scope, symbol, id, detail, tint, supported, () => this.Go(scope, foldAway)).At(column: i));
        }
        return grid;
    }

    string TileDetail(CaptureMode mode, CaptureScope scope) => scope switch
    {
        CaptureScope.Area => this.l.DragRectangle,
        CaptureScope.Window => this.capture.ChoosesWindowsOnScreen ? this.l.ClickWindow : this.l.PickFromList,
        _ => this.capture.Displays.Count > 1 && this.capture.Display is { } display ? display.Name : mode == CaptureMode.Screenshot ? this.l.WholeScreen : this.l.EverythingOnIt
    };

    void Go(CaptureScope scope, Action foldAway)
    {
        if (scope == CaptureScope.Window && !this.capture.ChoosesWindowsOnScreen)
            _ = this.capture.ListWindowsAsync();
        else
            _ = this.capture.StartAsync(scope, foldAway);
    }

    /// <param name="id">The scope's name in English, for its automation id.</param>
    View Tile(CaptureScope scope, string symbol, string id, string detail, Color tint, bool enabled, Action tapped)
    {
        var (name, hint) = scope switch
        {
            CaptureScope.Area => (this.l.Area, this.l.CaptureArea),
            CaptureScope.Window => (this.l.Window, this.l.CaptureWindow),
            _ => (this.l.Screen, this.l.CaptureScreen)
        };
        var icon = Ui.Symbol(symbol, 22, enabled ? tint : Ui.Tertiary);
        icon.HorizontalOptions = LayoutOptions.Center;
        var tile = Ui.Card(new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                icon,
                Ui.Label(name, 12, bold: true, color: enabled ? Ui.Text : Ui.Tertiary).Centered(),
                Ui.Label(detail, 10, color: Ui.Tertiary).Centered()
            }
        }, new Thickness(4, 12, 4, 10), radius: 12);
        tile.AutomationId = $"Capture {id}";
        SemanticProperties.SetDescription(tile, hint);
        if (!enabled)
        {
            tile.Opacity = 0.6;
            return tile;
        }
        return tile.Pressable(tapped);
    }

    /// <summary>The windows to pick from, on a head that lists them rather than picking on screen.</summary>
    View WindowList(IReadOnlyList<CaptureWindow> windows, Action foldAway)
    {
        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(this.l.PickWindow).At(column: 0),
                Ui.SymbolButton("xmark", this.capture.CloseWindowList, 11, Ui.Secondary, this.l.Back).At(column: 1)
            }
        };
        if (windows.Count == 0)
            return new VerticalStackLayout { Spacing = 6, Children = { header, TabParts.Message(this.l.NoWindows) } };

        View Row(CaptureWindow window)
        {
            var text = window.Application is { Length: > 0 } app && app != window.Title ? $"{window.Title} · {app}" : window.Title;
            var content = new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol("macwindow", 12, Ui.Secondary), Ui.Label(text, 12) } };
            return TabParts.Row(content, () => _ = this.capture.StartAsync(CaptureScope.Window, foldAway, window), this.l.CaptureNamedFormat(window.Title));
        }
        return new VerticalStackLayout { Spacing = 6, Children = { header, TabParts.List(this, windows, Row, 150) } };
    }

    // ---------------------------------------------------------------------------------------------
    // Options
    // ---------------------------------------------------------------------------------------------

    View Options(CaptureMode mode)
    {
        var extras = this.capture.Extras(mode);
        var left = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (extras.HasFlag(CaptureExtras.Cursor))
            left.Children.Add(Toggle(this.l.Pointer, "cursorarrow", this.capture.ShowCursor, v => this.capture.ShowCursor = v));

        // Sound is for movies: a GIF has none.
        var sound = mode == CaptureMode.Record && this.capture.Output == CaptureOutput.Movie;
        if (sound && extras.HasFlag(CaptureExtras.SystemAudio))
            left.Children.Add(Toggle(this.l.Sound, "speaker.wave.2.fill", this.capture.SystemAudio, v => this.capture.SystemAudio = v));
        if (sound && extras.HasFlag(CaptureExtras.Microphone))
            left.Children.Add(Toggle(this.l.Mic, "mic.fill", this.capture.Microphone, v => this.capture.Microphone = v));
        if (this.capture.Displays.Count > 1 && this.capture.Display is { } display)
            left.Children.Add(Ui.Chip(display.Name, this.capture.NextDisplay, symbol: "display"));

        var folder = Ui.Chip(CaptureFiles.FolderName(this.capture.Folder), () => _ = this.capture.ChooseFolderAsync(), symbol: "folder.fill");
        SemanticProperties.SetDescription(folder, this.l.SavingToFormat(this.capture.Folder));
        var right = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { folder } };
        if (this.capture.HasChosenFolder)
            right.Children.Add(Ui.SymbolButton("arrow.uturn.backward", this.capture.UseSystemFolder, 11, Ui.Secondary, this.l.UseSystemFolder));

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
                    Content = left
                }.At(column: 0),
                right.At(column: 1)
            }
        };
    }

    static View Toggle(string name, string symbol, bool on, Action<bool> set)
        => Ui.Chip(name, () => set(!on), selected: on, tint: Ui.Teal, symbol: symbol);

    /// <summary>Why nothing can be captured yet, and the way to the system setting that allows it.</summary>
    View PermissionCard()
    {
        var where = this.capture.PermissionSettingsName;
        var text = where != null
            ? this.l.NeedsPermissionFormat(where)
            : this.l.Denied;
        var buttons = new HorizontalStackLayout { Spacing = 6 };
        buttons.Children.Add(Ui.Chip(this.l.AskAgain, () => _ = this.capture.RequestPermissionAsync(), symbol: "hand.raised.fill"));
        if (where != null)
            buttons.Children.Add(Ui.Chip(this.l.OpenSettings, this.capture.OpenPermissionSettings, selected: true, symbol: "gearshape.fill"));

        return Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol("lock.shield.fill", 14, Ui.Orange), Ui.Label(this.l.ScreenRecordingOff, 13, bold: true) } },
                TabParts.Wrapped(Ui.Label(text, 11, color: Ui.Secondary)),
                buttons
            }
        }, new Thickness(12, 10));
    }

    // ---------------------------------------------------------------------------------------------
    // While it's taking one
    // ---------------------------------------------------------------------------------------------

    View Busy()
    {
        var state = this.capture.State;
        var (symbol, tint, text) = state switch
        {
            CaptureState.Choosing => ("rectangle.dashed", Ui.Blue, this.l.Choosing),
            CaptureState.Ready => ("record.circle", Ui.Red, this.l.Ready),
            CaptureState.CountingDown => ("timer", Ui.Orange, this.l.CapturingInFormat(this.capture.CountdownLeft)),
            CaptureState.Capturing => ("camera.fill", Ui.Blue, this.l.SavingScreenshot),
            CaptureState.Recording => ("record.circle.fill", Ui.Red, this.l.RecordingElapsedFormat(Durations.Elapsed(this.capture.Elapsed))),
            _ => ("hourglass", Ui.Purple, this.capture.Progress is { } p ? this.l.MakingGifFormat((p * 100).ToString("0")) : this.l.Finishing)
        };

        var label = Ui.Label(text, 13, bold: true);
        if (state == CaptureState.Recording)
            this.elapsed = label;

        var row = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol(symbol, 18, tint).At(column: 0),
                label.At(column: 1)
            }
        };
        if (state == CaptureState.Recording)
            row.Children.Add(Ui.Chip(this.l.Stop, () => _ = this.capture.StopAsync(), selected: true, tint: Ui.Red, symbol: "stop.fill").At(column: 2));
        else if (state is CaptureState.Choosing or CaptureState.Ready or CaptureState.CountingDown)
            row.Children.Add(Ui.Chip(this.l.Cancel, () => _ = this.capture.StopAsync(), symbol: "xmark").At(column: 2));

        var content = new VerticalStackLayout { Spacing = 8, Children = { row } };
        if (state == CaptureState.Finishing && this.capture.Progress is { } progress)
            content.Children.Add(ProgressBar(progress));
        if (state == CaptureState.Recording)
            content.Children.Add(Ui.Label(this.l.ClickRedDot, 11, color: Ui.Tertiary));
        return Ui.Card(content, new Thickness(14, 14));
    }

    static View ProgressBar(double progress)
    {
        const double height = 4;
        var done = Math.Clamp(progress, 0, 1);
        var fill = new Grid { ColumnDefinitions = [new ColumnDefinition(new GridLength(Math.Max(done, 0.001), GridUnitType.Star)), new ColumnDefinition(new GridLength(Math.Max(1 - done, 0.001), GridUnitType.Star))] };
        fill.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Purple }.At(column: 0));
        return new Grid
        {
            HeightRequest = height,
            Children =
            {
                new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Separator },
                fill
            }
        };
    }

    // ---------------------------------------------------------------------------------------------
    // The latest captures
    // ---------------------------------------------------------------------------------------------

    View Recent(Action<string> openTab)
    {
        var recent = this.capture.Recent;
        var section = new VerticalStackLayout { Spacing = 8, Children = { Ui.Caption(this.l.Recent) } };
        if (recent.Count == 0)
        {
            section.Children.Add(Ui.Card(Ui.Label(this.l.RecentEmpty, 12, color: Ui.Secondary).Centered(), new Thickness(12, 18)));
            return section;
        }

        var selected = this.capture.SelectedFile;
        var strip = new Grid { ColumnSpacing = 8 };
        for (var i = 0; i < RecentShown; i++)
            strip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var shown = recent.Take(RecentShown).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            var file = shown[i];
            strip.Children.Add(this.Thumbnail(file, file.Path == selected?.Path).At(column: i));
        }
        section.Children.Add(strip);
        if (selected != null)
            section.Children.Add(this.Actions(selected, openTab));
        return section;
    }

    View Thumbnail(CaptureFile file, bool selected)
    {
        var png = this.capture.Thumbnail(file);
        var picture = new Grid();
        if (png != null)
            picture.Children.Add(new Image { Source = TabParts.FromBytes(png), Aspect = Aspect.AspectFill });
        else
            picture.Children.Add(Centre(Ui.Symbol(file.Kind == CaptureKind.Screenshot ? "photo" : "film", 16, Ui.Tertiary)));
        if (file.Kind != CaptureKind.Screenshot)
            picture.Children.Add(Corner(file.Kind == CaptureKind.Gif ? "GIF" : "▶"));

        var tile = new Border
        {
            StrokeThickness = selected ? 2 : 0,
            Stroke = Ui.Blue,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Ui.Surface,
            HeightRequest = ThumbnailHeight,
            Content = picture,
            AutomationId = $"Capture {file.Name}"
        };
        SemanticProperties.SetDescription(tile, file.Name);
        return tile.Pressable(() => this.capture.Select(file));
    }

    /// <summary>What kind of capture a thumbnail is, in its corner: a GIF, or a movie.</summary>
    static View Corner(string text)
    {
        var label = Ui.Label(text, 8, bold: true);
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 4 },
            BackgroundColor = Colors.Black.WithAlpha(0.6f),
            Padding = new Thickness(4, 1),
            Margin = new Thickness(4),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.End,
            InputTransparent = true,
            Content = label
        };
    }

    View Actions(CaptureFile file, Action<string> openTab)
    {
        var name = Ui.Label(file.Name, 12, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;

        var copyHint = file.Kind == CaptureKind.Screenshot ? this.l.CopyPicture : this.l.CopyFile;
        var buttons = new HorizontalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton("doc.on.doc", () => this.capture.Copy(file), 13, Ui.Secondary, copyHint),
                Ui.SymbolButton("folder", () => this.capture.Reveal(file), 13, Ui.Secondary, this.l.ShowInFormat(this.capture.FileManagerName)),
                Ui.SymbolButton("arrow.up.forward.app", () => this.capture.Open(file), 13, Ui.Secondary, this.l.Open),
                Ui.SymbolButton("tray.and.arrow.down.fill", () => this.capture.AddToTray(file), 13, Ui.Secondary, this.l.PutInTray),
                Ui.SymbolButton("xmark", () => this.capture.Forget(file), 11, Ui.Tertiary, this.l.TakeOffList),
                Ui.Chip(this.l.Convert, () =>

                {
                    this.capture.Convert(file);
                    openTab("Converter");
                }, selected: true, tint: Ui.Purple, symbol: "arrow.triangle.2.circlepath")
            }
        };

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                name.At(column: 0),
                buttons.At(column: 1)
            }
        };
    }

    static View Centre(View view)
    {
        view.HorizontalOptions = LayoutOptions.Center;
        view.VerticalOptions = LayoutOptions.Center;
        return view;
    }
}
