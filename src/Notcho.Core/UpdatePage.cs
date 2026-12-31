using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.Markdown;
using Notcho.Services;
using Notcho.Views;

namespace Notcho;

/// <summary>
/// "A new version is available": a header with the app's icon, the new version and its title, the notes of every
/// release since the one running, and Install and Later. Shown in a window of its own when a check finds a
/// release, and from Settings' Update section.
/// </summary>
/// <remarks>
/// "Don't show again" skips this release only, and takes effect however the window closes (Later, Install
/// failing, the close button). The progress and the error line are on the page from the start and only
/// shown when needed: the AppKit head never realises views added to a page that is already on screen.
/// </remarks>
public sealed class UpdatePage : ContentPage
{
    readonly ILauncher launcher;
    readonly UpdateService updates;
    readonly AppRelease release;
    readonly CheckBox dontShow;
    readonly CapsuleDrawable progress = new() { Fill = Ui.Blue, Track = Ui.Separator };
    readonly GraphicsView progressBar;
    readonly Label status;
    readonly View buttons;
    /// <summary>Shown once an install fails: the release's page in the browser, to download and install it by hand.</summary>
    readonly Border download;
    /// <summary>
    /// The footer's row, a fixed height: a GraphicsView (the progress bar) measures far taller than it draws on the
    /// AppKit head, hidden or not, so an Auto row grows. Taller while installing, for the progress and status.
    /// </summary>
    readonly RowDefinition footerRow = new(new GridLength(FooterHeight));
    /// <summary>The page's strings, in the language Notcho shows.</summary>
    readonly UpdatePageLocalized l;
    bool installing;

    // Fixed, for the same reason as the footer: the header's washes are GraphicsViews.
    const double HeaderHeight = 180;
    const double FooterHeight = 64;
    const double InstallingFooterHeight = 104;

    public UpdatePage(UpdateService updates, AppRelease release, UpdatePageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.l = l;
        this.updates = updates;
        this.release = release;
        this.Title = l.WindowTitle;
        this.BackgroundColor = Ui.Surface;

        this.dontShow = new CheckBox { Color = Ui.Blue, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(-4, 0, 2, 0) };
        this.progressBar = new GraphicsView { Drawable = this.progress, HeightRequest = 6, IsVisible = false };
        this.status = Ui.Label("", 12, color: Ui.Secondary);
        this.status.IsVisible = false;
        this.download = this.Button(l.DownloadInBrowser, "arrow.down.circle", Ui.Raised, Ui.Text, () => _ = this.launcher.OpenAsync(this.release.Page));
        this.download.IsVisible = false;
        this.buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                this.download,
                Button(l.Later, null, Ui.Raised, Ui.Text, this.Close),
                // Where the head doesn't install (Windows, Linux), the button is the release's download in the browser.
                updates.OpensDownload
                    ? Button(l.DownloadInBrowser, "arrow.down.circle.fill", Ui.Blue, Colors.White, () => _ = this.OpenDownloadAsync())
                    : Button(l.InstallAndRestart, "arrow.down.circle.fill", Ui.Blue, Colors.White, () => _ = this.InstallAsync())
            }
        };

        this.Content = new Grid
        {
            RowDefinitions = [new RowDefinition(new GridLength(HeaderHeight)), new RowDefinition(GridLength.Star), this.footerRow],
            Children =
            {
                this.Header().At(row: 0),
                this.Notes().At(row: 1),
                this.Footer().At(row: 2)
            }
        };

        // The AppKit head lays the page out at the window's size before the title bar is taken off it, and doesn't do it
        // again until something changes, so the footer's buttons sat half below the window's edge until it was resized.
        // Measured again once the window is up, the rows fit what's really there.
        this.Loaded += (_, _) => this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(60), this.Relayout);
        this.SizeChanged += (_, _) => this.Dispatcher.Dispatch(this.Relayout);
    }

    void Relayout()
    {
        if (this.Content is IView content)
            content.InvalidateMeasure();
        ((IView)this).InvalidateMeasure();
    }

    /// <summary>The icon on a wash of colour, "Update available", the version and its title, and what you have.</summary>
    View Header()
    {
        var icon = new Image
        {
            Source = ImageSource.FromStream(() => typeof(UpdatePage).Assembly.GetManifestResourceStream("Notcho.AppIcon.png")!),
            WidthRequest = 76,
            HeightRequest = 76,
            VerticalOptions = LayoutOptions.Center
        };

        var title = Ui.Label($"Notcho {ShortVersion(this.release.Version)}", 26, bold: true);
        var headline = this.release.Headline;

        var text = new VerticalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Caption(this.l.UpdateAvailable, Ui.Teal), title }
        };
        if (headline.Length > 0)
            text.Children.Add(Ui.Label(headline, 15, color: Ui.Secondary));

        var facts = new HorizontalStackLayout
        {
            Spacing = 6,
            Margin = new Thickness(0, 6, 0, 0),
            Children =
            {
                Pill(this.release.DisplayVersion, Ui.Blue, Colors.White),
                Pill(this.l.YouHaveFormat(this.updates.CurrentVersion), Ui.Raised, Ui.Secondary),
                Ui.Label(this.l.ReleasedFormat(this.release.PublishedAt.LocalDateTime.ToString("D")), 11, color: Ui.Tertiary).CenteredVertically()
            }
        };
        text.Children.Add(facts);

        var row = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 18,
            Padding = new Thickness(28, 0),
            VerticalOptions = LayoutOptions.Center,
            Children = { icon.At(column: 0), text.At(column: 1) }
        };

        // Two washes, blue from the top-left and purple from the top-right, the way the website's hero glows.
        return new Grid
        {
            Children =
            {
                new GraphicsView { Drawable = new WashDrawable(Ui.Blue.WithAlpha(0.32f), 0.9f), InputTransparent = true },
                new GraphicsView { Drawable = new MirroredWash(Ui.Purple.WithAlpha(0.22f)), InputTransparent = true },
                row,
                new BoxView { Color = Ui.Separator, HeightRequest = 1, VerticalOptions = LayoutOptions.End }
            }
        };
    }

    /// <summary>The notes, scrolling: one release's, or each missed release's under its version.</summary>
    View Notes()
    {
        var missed = this.release.Missed.Count > 0
            ? this.release.Missed
            : [new ReleaseNotes(this.release.Version, this.release.Headline, this.release.Notes, this.release.PublishedAt)];

        var stack = new VerticalStackLayout { Spacing = 18, Padding = new Thickness(28, 20, 28, 24) };
        stack.Children.Add(Ui.Caption(missed.Count > 1 ? this.l.WhatsNewSinceFormat(this.updates.CurrentVersion) : this.l.WhatsNew));

        foreach (var notes in missed)
        {
            var body = new VerticalStackLayout { Spacing = 8 };
            if (missed.Count > 1)
            {
                var heading = new HorizontalStackLayout
                {
                    Spacing = 8,
                    Children = { Pill(notes.Version, notes.Version == this.release.Version ? Ui.Blue : Ui.Raised, notes.Version == this.release.Version ? Colors.White : Ui.Text) }
                };
                if (notes.Headline.Length > 0)
                    heading.Children.Add(Ui.Label(notes.Headline, 14, bold: true).CenteredVertically());
                body.Children.Add(heading);
            }

            body.Children.Add(new MarkdownView
            {
                Markdown = notes.Notes.Length > 0 ? notes.Notes : this.l.NoReleaseNotes,
                IsScrollEnabled = false,
                Theme = Theme
            });
            stack.Children.Add(Ui.Card(body, new Thickness(18, 14), Ui.Raised));
        }

        return new ScrollView { Content = stack };
    }

    /// <summary>Don't show again and View on GitHub on the left, Later and Install on the right; the progress over them.</summary>
    View Footer()
    {
        var dontShowLabel = Ui.Label(this.l.DontShowAgain, 12, color: Ui.Secondary).CenteredVertically();
        dontShowLabel.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
        {
            Breadcrumbs.Tapped("update.dont-show");
            this.dontShow.IsChecked = !this.dontShow.IsChecked;
        }) });

        var gitHub = Ui.Label(this.l.ViewOnGitHub, 12, color: Ui.Blue).CenteredVertically();
        gitHub.Margin = new Thickness(14, 0, 0, 0);
        gitHub.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
        {
            Breadcrumbs.Tapped("update.github");
            _ = this.launcher.OpenAsync(this.release.Page);
        }) });

        var row = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                this.dontShow.At(column: 0),
                dontShowLabel.At(column: 1),
                gitHub.At(column: 2),
                this.buttons.At(column: 3)
            }
        };

        return new Grid
        {
            BackgroundColor = Color.FromArgb("#161618"),
            Children =
            {
                new BoxView { Color = Ui.Separator, HeightRequest = 1, VerticalOptions = LayoutOptions.Start },
                new VerticalStackLayout
                {
                    Spacing = 10,
                    Padding = new Thickness(28, 14, 28, 16),
                    Children = { this.progressBar, this.status, row }
                }
            }
        };
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (this.dontShow.IsChecked)
            this.updates.Skip(this.release);
    }

    async Task InstallAsync()
    {
        if (this.installing)
            return;

        this.SetInstalling(true);
        this.footerRow.Height = new GridLength(InstallingFooterHeight);
        this.progress.Value = 0;
        this.progressBar.Invalidate();
        this.progressBar.IsVisible = true;
        this.status.TextColor = Ui.Secondary;
        this.status.Text = this.l.Downloading;
        this.status.IsVisible = true;
        try
        {
            await this.updates.InstallAsync(new Progress<double>(p =>
            {
                this.progress.Value = p;
                this.progressBar.Invalidate();
                if (p >= 1)
                    this.status.Text = this.l.Installing;
            }));
            // Installed: the app is quitting to come back as the new version.
        }
        catch (Exception ex)
        {
            this.progressBar.IsVisible = false;
            this.status.TextColor = Ui.Red;
            this.status.Text = this.l.InstallFailedFormat(ex.Message);
            // Whatever went wrong here, the release's page has the download to install by hand.
            this.download.IsVisible = true;
            this.SetInstalling(false);
        }
    }

    /// <summary>
    /// Opens the release's download in the browser, for the person to install, and closes the window: there's nothing
    /// more to wait for here. A failure stays on the page with the release's page to try instead.
    /// </summary>
    async Task OpenDownloadAsync()
    {
        try
        {
            await this.updates.InstallAsync(new Progress<double>(_ => { }));
            this.Close();
        }
        catch (Exception ex)
        {
            this.footerRow.Height = new GridLength(InstallingFooterHeight);
            this.status.TextColor = Ui.Red;
            this.status.Text = this.l.InstallFailedFormat(ex.Message);
            this.status.IsVisible = true;
        }
    }

    /// <summary>Later and Install dim and ignore clicks while installing.</summary>
    void SetInstalling(bool installing)
    {
        this.installing = installing;
        this.buttons.Opacity = installing ? 0.4 : 1;
    }

    Border Button(string text, string? symbol, Color background, Color ink, Action tapped)
    {
        var row = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
        if (symbol != null)
            row.Children.Add(Ui.Symbol(symbol, 13, ink).CenteredVertically());
        row.Children.Add(Ui.Label(text, 13, bold: true, color: ink).CenteredVertically());

        return new Border
        {
            AutomationId = text,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            BackgroundColor = background,
            HeightRequest = 34,
            Padding = new Thickness(18, 0),
            Content = row
        }.Pressable(() =>
        {
            if (!this.installing)
                tapped();
        });
    }

    static Border Pill(string text, Color background, Color ink) => new()
    {
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 9 },
        BackgroundColor = background,
        HeightRequest = 20,
        Padding = new Thickness(9, 0),
        VerticalOptions = LayoutOptions.Center,
        Content = Ui.Label(text, 11, bold: true, color: ink).CenteredVertically()
    };

    /// <summary>"4.0" for 4.0.0, the whole version otherwise: the big title reads like the release, not the tag.</summary>
    static string ShortVersion(string version) => version.EndsWith(".0", StringComparison.Ordinal) && version.Count(c => c == '.') == 2 ? version[..^2] : version;

    static readonly MarkdownTheme Theme = new()
    {
        TextColor = Ui.Text,
        MutedTextColor = Ui.Secondary,
        LinkColor = Ui.Blue,
        BaseFontSize = 13,
        H1FontSize = 18,
        H2FontSize = 15,
        H3FontSize = 13,
        BlockSpacing = 8,
        ListIndent = 14,
        HorizontalRuleColor = Ui.Separator,
        CodeBackgroundColor = Ui.Surface,
        CodeTextColor = Ui.Text,
        CodeBlockBackgroundColor = Ui.Surface,
        CodeBlockTextColor = Ui.Text,
        BlockquoteBackgroundColor = Ui.Surface,
        BlockquoteBorderColor = Ui.Blue,
        TableBorderColor = Ui.Separator,
        TableHeaderBackgroundColor = Ui.Surface
    };

    void Close()
    {
        if (this.Window is { } window)
            Application.Current?.CloseWindow(window);
    }

    /// <summary>A wash from the top-right corner: <see cref="WashDrawable"/>, mirrored.</summary>
    sealed class MirroredWash(Color color) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
            canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, color), new PaintGradientStop(0.75f, color.WithAlpha(0))], new Point(1, 0), new Point(0.4, 1)), rect);
            canvas.FillRectangle(rect);
        }
    }
}
