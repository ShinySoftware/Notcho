using AGUI.Abstractions;
using Notcho.Platform;
using Notcho.Services;
using Shiny.AiConversation.AgUi;
using Shiny.Controls.AgentUI;
using Shiny.Maui.Controls.Themes;
using RoundRectangle = Microsoft.Maui.Controls.Shapes.RoundRectangle;

namespace Notcho.Views;

/// <summary>A file as a bubble or the strip shows it: its name, its type, and its bytes when there are any to show.</summary>
sealed record ShownFile(string Name, string MediaType, byte[]? Data)
{
    public bool IsImage => AttachmentFiles.IsImage(this.MediaType) && this.Data is { Length: > 0 };

    /// <summary>The symbol for a file that isn't shown as a picture.</summary>
    public string Symbol => this.MediaType switch
    {
        "application/pdf" => "doc.richtext",
        _ when AttachmentFiles.IsImage(this.MediaType) => "photo",
        _ => "doc.text"
    };

    /// <summary>The files in a message's parts: its images and documents, with their names.</summary>
    public static IReadOnlyList<ShownFile> In(AGUIContent content) => content
        .OfType<AGUIMediaInputContent>()
        .Select(p => new ShownFile(
            AgUiAttachments.FileNameOf(p) ?? "",
            (p.Source as AGUIInputContentDataSource)?.MimeType ?? "",
            AgUiAttachments.DataOf(p)?.Data))
        .ToList();

    public static ShownFile Of(AssistantAttachment a) => new(a.Name, a.MediaType, a.Data);

    /// <summary>A picture of it, or its symbol.</summary>
    public View Picture(double size)
    {
        if (!this.IsImage)
        {
            var symbol = Ui.Symbol(this.Symbol, size * 0.5, Ui.Secondary);
            symbol.HorizontalOptions = LayoutOptions.Center;
            symbol.VerticalOptions = LayoutOptions.Center;
            return new Border
            {
                StrokeThickness = 0,
                BackgroundColor = Ui.Separator,
                StrokeShape = new RoundRectangle { CornerRadius = 6 },
                WidthRequest = size,
                HeightRequest = size,
                Content = symbol
            };
        }
        var data = this.Data!;
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            WidthRequest = size,
            HeightRequest = size,
            Content = new Image { Source = ImageSource.FromStream(() => new MemoryStream(data)), Aspect = Aspect.AspectFill }
        };
    }
}

/// <summary>
/// The files waiting to go with the next message, above the conversation: a picture and name each, with a button to take
/// it off, and why the last file couldn't be added. Hidden while nothing waits. Drawn again in place as the files change,
/// never by building the tab again (the conversation would lose what's typed).
/// </summary>
sealed class AssistantWaitingStrip : VerticalStackLayout
{
    const double Thumb = 34;

    readonly AssistantAttachments attachments;
    readonly AssistantTabLocalized l;
    readonly HorizontalStackLayout files = new() { Spacing = 6 };
    readonly Label problem;

    public AssistantWaitingStrip(AssistantAttachments attachments, AssistantTabLocalized l)
    {
        this.attachments = attachments;
        this.l = l;
        this.Spacing = 4;
        this.problem = Ui.Label("", 11, color: Ui.Orange);
        this.problem.LineBreakMode = LineBreakMode.WordWrap;
        this.problem.MaxLines = 2;
        this.problem.WidthRequest = Ui.ContentWidth;
        this.Children.Add(new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = this.files
        });
        this.Children.Add(this.problem);
        this.Show();
        EventHandler changed = (_, _) => this.Show();
        this.Loaded += (_, _) => attachments.Changed += changed;
        this.Unloaded += (_, _) => attachments.Changed -= changed;
    }

    void Show()
    {
        var waiting = this.attachments.Waiting;
        this.files.Children.Clear();
        foreach (var attachment in waiting)
            this.files.Children.Add(this.File(attachment));
        this.files.IsVisible = waiting.Count > 0;
        this.problem.Text = this.attachments.LastProblem is { } last ? this.Why(last.Name, last.Problem) : "";
        this.problem.IsVisible = this.problem.Text.Length > 0;
        this.IsVisible = this.files.IsVisible || this.problem.IsVisible;
    }

    View File(AssistantAttachment attachment)
    {
        var name = Ui.Label(attachment.Name, 11);
        name.MaxLines = 1;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.MaximumWidthRequest = 110;
        name.VerticalOptions = LayoutOptions.Center;
        var remove = Ui.SymbolButton("xmark.circle.fill", () => this.attachments.Remove(attachment.Id), 13, Ui.Secondary, this.l.RemoveAttachment, id: $"Assistant remove {attachment.Name}");
        remove.VerticalOptions = LayoutOptions.Center;
        var picture = ShownFile.Of(attachment).Picture(Thumb);
        picture.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(4, 4, 6, 4),
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = new HorizontalStackLayout { Spacing = 6, Children = { picture, name, remove } }
        };
    }

    string Why(string name, AttachmentProblem problem) => problem switch
    {
        AttachmentProblem.Folder => this.l.ProblemFolderFormat(name),
        AttachmentProblem.TooBig => this.l.ProblemTooBigFormat(name),
        AttachmentProblem.NotSupported => this.l.ProblemNotSupportedFormat(name),
        _ => this.l.ProblemUnreadableFormat(name)
    };
}

/// <summary>
/// Where files come from, under the header while it's open: choose files, a photo from each source there is now (a selfie
/// on the Mirror where there's a camera, a phone on the Deck's Scan page), the File Tray's files and the latest
/// screenshots, a tap each to attach. Read again each time it opens.
/// </summary>
sealed class AssistantAttachPanel : Border
{
    /// <summary>The most screenshots shown.</summary>
    const int ScreenshotsShown = 6;
    const double Thumb = 56;

    readonly AssistantAttachments attachments;
    readonly FileTrayService tray;
    readonly CaptureShelf shelf;
    readonly AssistantTabLocalized l;
    readonly IReadOnlyList<IPhotoSource> photoSources;
    readonly Action<IPhotoSource> askPhoto;
    readonly IFileDialogs dialogs;
    readonly HorizontalStackLayout sources = new() { Spacing = 6 };
    readonly HorizontalStackLayout trayRow = new() { Spacing = 6 };
    readonly HorizontalStackLayout shotsRow = new() { Spacing = 6 };
    readonly Label trayEmpty;
    readonly Label shotsEmpty;

    public AssistantAttachPanel(
        AssistantAttachments attachments,
        FileTrayService tray,
        CaptureShelf shelf,
        IFileDialogs dialogs,
        IReadOnlyList<IPhotoSource> photoSources,
        Action<IPhotoSource> askPhoto,
        AssistantTabLocalized l)
    {
        this.attachments = attachments;
        this.photoSources = photoSources;
        this.askPhoto = askPhoto;
        this.dialogs = dialogs;
        this.tray = tray;
        this.shelf = shelf;
        this.l = l;
        this.StrokeThickness = 0;
        this.BackgroundColor = Ui.Surface;
        this.Padding = new Thickness(12, 10);
        this.StrokeShape = new RoundRectangle { CornerRadius = 12 };
        this.IsVisible = false;

        this.trayEmpty = Ui.Label(l.TrayEmpty, 11, color: Ui.Tertiary);
        this.shotsEmpty = Ui.Label(l.NoScreenshots, 11, color: Ui.Tertiary);
        this.Content = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Row(this.sources),
                Ui.Caption(l.FromTray),
                Row(this.trayRow),
                this.trayEmpty,
                Ui.Caption(l.Screenshots),
                Row(this.shotsRow),
                this.shotsEmpty
            }
        };
    }

    static ScrollView Row(View row) => new()
    {
        Orientation = ScrollOrientation.Horizontal,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
        Content = row
    };

    /// <summary>Opens it, with the tray and the screenshots as they are now; or closes it.</summary>
    public void Toggle()
    {
        if (!this.IsVisible)
            this.Fill();
        this.IsVisible = !this.IsVisible;
    }

    void Fill()
    {
        // The photo sources as they are now: a phone is one only while it's on the Scan page.
        this.sources.Children.Clear();
        this.sources.Children.Add(Ui.Chip(this.l.ChooseFiles, () => _ = this.ChooseAsync(this.dialogs), symbol: "folder", id: "Assistant choose files"));
        foreach (var source in this.photoSources.Where(s => s.IsAvailable))
            this.sources.Children.Add(Ui.Chip(source.Title, () => this.AskPhoto(source), symbol: source.Symbol, id: $"Assistant photo {source.Symbol}"));

        this.trayRow.Children.Clear();
        foreach (var path in this.tray.Files.Where(File.Exists))
            this.trayRow.Children.Add(this.TrayFile(path));
        this.trayEmpty.IsVisible = this.trayRow.Children.Count == 0;

        this.shotsRow.Children.Clear();
        foreach (var path in this.LatestScreenshots())
            this.shotsRow.Children.Add(this.Screenshot(path));
        this.shotsEmpty.IsVisible = this.shotsRow.Children.Count == 0;
    }

    View TrayFile(string path)
    {
        var name = Path.GetFileName(path);
        var symbol = AttachmentFiles.MediaTypeOf(path) is { } type && AttachmentFiles.IsImage(type) ? "photo" : "doc";
        return Ui.Chip(name, () => this.Attach(path), symbol: symbol, id: $"Assistant tray {name}");
    }

    View Screenshot(string path)
    {
        var picture = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            WidthRequest = Thumb * 16 / 10,
            HeightRequest = Thumb,
            AutomationId = $"Assistant screenshot {Path.GetFileName(path)}",
            Content = new Image { Source = ImageSource.FromFile(path), Aspect = Aspect.AspectFill }
        };
        SemanticProperties.SetDescription(picture, Path.GetFileNameWithoutExtension(path));
        ToolTipProperties.SetText(picture, Path.GetFileNameWithoutExtension(path));
        return picture.Pressable(() => this.Attach(path));
    }

    /// <summary>Notcho's latest captures and the screenshots in the folder they're saved to, newest first.</summary>
    IReadOnlyList<string> LatestScreenshots()
    {
        var files = new List<(string, DateTime, bool)>();
        foreach (var capture in this.shelf.Recent)
            files.Add((capture.Path, File.GetLastWriteTimeUtc(capture.Path), true));
        try
        {
            var folder = new DirectoryInfo(this.shelf.Folder);
            if (folder.Exists)
                files.AddRange(folder.EnumerateFiles().Select(f => (f.FullName, f.LastWriteTimeUtc, false)));
        }
        catch (Exception)
        {
            // A folder that can't be read: Notcho's own captures only.
        }
        return AttachmentFiles.Screenshots(files, ScreenshotsShown);
    }

    async Task ChooseAsync(IFileDialogs dialogs)
    {
        var paths = await dialogs.PickFilesAsync(this.l.ChooseFilesTitle);
        if (paths.Count > 0)
        {
            this.IsVisible = false;
            await this.attachments.AddAsync(paths);
        }
    }

    /// <summary>A photo asked of a source: the panel closes, and the photo waits with the rest once it comes.</summary>
    void AskPhoto(IPhotoSource source)
    {
        this.IsVisible = false;
        this.askPhoto(source);
    }

    void Attach(string path)
    {
        this.IsVisible = false;
        _ = this.attachments.AddAsync([path]);
    }
}

/// <summary>
/// The person's message in the conversation, as the AgentView's own bubble draws it, with the files it went with above
/// the words: pictures as pictures, other files by name. The files come from the message's parts (a message read back
/// from the store), or from <see cref="AssistantAttachments.SentWith"/> for one sent from here, which the bubble is made
/// before: the runner adds the message, then takes the files as it sends, so the bubble listens until they're taken. A
/// message's files never change once shown.
/// </summary>
sealed class AssistantUserBubble : VerticalStackLayout
{
    const double Picture = 120;

    readonly AssistantAttachments attachments;
    readonly Label text;
    readonly Border bubble;
    AgentMessageItem? item;
    bool filesShown;

    public AssistantUserBubble(AssistantAttachments attachments)
    {
        this.attachments = attachments;
        this.Spacing = 4;
        this.HorizontalOptions = LayoutOptions.End;
        this.Margin = new Thickness(48, 0, 0, 0);
        this.text = new Label { LineBreakMode = LineBreakMode.WordWrap };
        this.text.SetDynamicResource(Label.FontSizeProperty, ShinyThemeKeys.Type.BodyLargeSize);
        this.text.SetDynamicResource(Label.TextColorProperty, ShinyThemeKeys.Color.OnPrimaryContainer);
        var corner = new RoundRectangle();
        corner.SetDynamicResource(RoundRectangle.CornerRadiusProperty, ShinyThemeKeys.Shape.CornerLargeRadius);
        this.bubble = new Border
        {
            Padding = new Thickness(14, 10),
            StrokeThickness = 0,
            HorizontalOptions = LayoutOptions.End,
            StrokeShape = corner,
            Content = this.text
        };
        this.bubble.SetDynamicResource(BackgroundColorProperty, ShinyThemeKeys.Color.PrimaryContainer);
        this.Children.Add(this.bubble);

        EventHandler taken = (_, _) => this.ShowFiles();
        this.Loaded += (_, _) => attachments.Changed += taken;
        this.Unloaded += (_, _) => attachments.Changed -= taken;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (this.BindingContext is not AgentMessageItem item)
            return;
        this.item = item;
        this.text.Text = item.Text;
        this.bubble.IsVisible = item.Text.Length > 0;
        SemanticProperties.SetDescription(this, item.Text);
        this.ShowFiles();
    }

    /// <summary>The message's files above its words, once they're known.</summary>
    void ShowFiles()
    {
        if (this.filesShown || this.item is not { } item)
            return;
        var files = item.Content is { } content
            ? ShownFile.In(content)
            : this.attachments.SentWith(item.Id)?.Select(ShownFile.Of).ToList();
        if (files is not { Count: > 0 })
            return;
        this.filesShown = true;
        for (var i = 0; i < files.Count; i++)
            this.Children.Insert(i, Shown(files[i]));
    }

    static View Shown(ShownFile file)
    {
        if (file.IsImage)
        {
            var picture = file.Picture(Picture);
            picture.HorizontalOptions = LayoutOptions.End;
            ToolTipProperties.SetText(picture, file.Name);
            return picture;
        }
        var name = Ui.Label(file.Name, 12);
        name.MaxLines = 1;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.VerticalOptions = LayoutOptions.Center;
        var symbol = Ui.Symbol(file.Symbol, 14, Ui.Secondary);
        symbol.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(10, 6),
            HorizontalOptions = LayoutOptions.End,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new HorizontalStackLayout { Spacing = 6, Children = { symbol, name } }
        };
    }
}
