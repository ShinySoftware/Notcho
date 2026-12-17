using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Episode tab: recordings and links in a queue, transcribed and written one at a time, and the list of those done,
/// each opened in full to copy its titles, descriptions, chapters, tags and transcript, save it as Markdown or subtitles,
/// or delete it (asked first). Built again whenever anything changes but how far the one under way has got, which moves in
/// place (<see cref="ShowProgress"/>). What it shows (the open episode, the delete being asked) is the service's, as the
/// tab is built again often.
/// </summary>
sealed class EpisodeTab : VerticalStackLayout
{
    const double ListHeight = 300;
    const double DetailHeight = 330;
    const double TranscriptPreview = 700;

    readonly EpisodeService episodes;
    readonly EpisodeTabLocalized l;
    /// <summary>The rows under way: their status line and bar, moved on in place.</summary>
    readonly List<(EpisodeItem Item, Label Status, Grid Fill)> moving = [];

    public EpisodeTab(EpisodeService episodes, EpisodeLinkEntry links, IFileDialogs dialogs, EpisodeTabLocalized l)
    {
        this.episodes = episodes;
        this.l = l;
        this.Spacing = 10;

        if (episodes.Open is { } open)
        {
            this.Detail(open);
            return;
        }

        this.Children.Add(this.Header(links, dialogs));
        foreach (var note in this.Notes())
            this.Children.Add(note);

        var queue = episodes.Queue;
        var done = episodes.Done;
        if (queue.Count == 0 && done.Count == 0)
        {
            this.Children.Add(this.Empty());
            return;
        }

        var list = new VerticalStackLayout { Spacing = 6 };
        if (queue.Count > 0)
        {
            list.Children.Add(SectionHeader(l.QueueFormat(queue.Count), queue.Count > 1 ? Ui.Chip(l.ClearQueue, episodes.ClearQueue, symbol: "xmark") : null));
            foreach (var item in queue)
                list.Children.Add(this.QueueRow(item));
        }
        if (done.Count > 0)
        {
            list.Children.Add(SectionHeader(l.TranscribedFormat(done.Count), done.Count > 1 ? Ui.Chip(l.ExportAll, () => _ = episodes.ExportAllAsync(), symbol: "folder") : null));
            foreach (var item in done)
                list.Children.Add(this.DoneRow(item));
        }
        this.Children.Add(queue.Count + done.Count > 4 ? GrowingList.Attach(this, list, ListHeight) : list);
    }

    /// <summary>How far the one under way has got, on its bar and status line.</summary>
    public void ShowProgress()
    {
        foreach (var (item, status, fill) in this.moving)
        {
            status.Text = this.StatusText(item);
            SetFill(fill, item.Progress);
        }
    }

    View Header(EpisodeLinkEntry links, IFileDialogs dialogs)
    {
        var lead = Ui.Label(this.l.Lead, 11, color: Ui.Secondary);
        lead.MaxLines = 2;
        lead.LineBreakMode = LineBreakMode.WordWrap;
        lead.VerticalOptions = LayoutOptions.Center;
        var buttons = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Chip(this.l.AddFiles, () => _ = this.PickAsync(dialogs), symbol: "plus"),
                Ui.Chip(this.l.AddLinks, links.Show, selected: true, tint: Ui.Pink, symbol: "link")
            }
        };
        return new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { lead.At(column: 0), buttons.At(column: 1) }
        };
    }

    async Task PickAsync(IFileDialogs dialogs)
    {
        var paths = await dialogs.PickFilesAsync(this.l.AddFiles);
        this.episodes.AddFiles(paths);
    }

    /// <summary>What's missing, and how to get it: Whisper's model, a way to read recordings (Linux without GStreamer), an AI service.</summary>
    IEnumerable<View> Notes()
    {
        if (!this.episodes.CanTranscribe)
            yield return Note(this.l.NeedsWhisper, Ui.Orange, Ui.Chip(this.l.Settings, () => SpeechNote.OpenSettings?.Invoke(), tint: Ui.Orange, symbol: "waveform"));
        if (!this.episodes.CanExtract)
            yield return Note(this.l.NoDecoders, Ui.Orange, null);
        if (this.episodes.Writer == null)
            yield return Note(this.l.NoWriter, Ui.Secondary, null);
    }

    static View Note(string text, Color color, View? action)
    {
        var label = Ui.Label(text, 11, color: color);
        label.MaxLines = 4;
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.VerticalOptions = LayoutOptions.Center;
        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { label.At(column: 0) }
        };
        if (action != null)
            grid.Children.Add(action.CenteredVertically().At(column: 1));
        return Ui.Card(grid, new Thickness(10, 6));
    }

    View Empty()
    {
        var symbol = Ui.Symbol("captions.bubble", 24, Ui.Pink);
        symbol.HorizontalOptions = LayoutOptions.Center;
        var detail = Ui.Label(this.l.DropDetail, 11, color: Ui.Secondary).Centered();
        detail.MaxLines = 2;
        detail.LineBreakMode = LineBreakMode.WordWrap;
        return new Border
        {
            Stroke = Ui.Separator,
            StrokeThickness = 1.5,
            StrokeDashArray = [5, 4],
            StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius },
            BackgroundColor = Ui.Surface.WithAlpha(0.5f),
            MinimumHeightRequest = 112,
            Padding = new Thickness(16, 14),
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children = { symbol, Ui.Label(this.l.Drop, 13, bold: true).Centered(), detail }
            }
        };
    }

    static View SectionHeader(string text, View? action)
    {
        var caption = Ui.Caption(text);
        caption.VerticalOptions = LayoutOptions.Center;
        var grid = new Grid
        {
            Margin = new Thickness(0, 4, 0, 0),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { caption.At(column: 0) }
        };
        if (action != null)
            grid.Children.Add(action.At(column: 1));
        return grid;
    }

    View QueueRow(EpisodeItem item)
    {
        var name = OneLine(item.Name, 12, bold: true);
        var status = OneLine(this.StatusText(item), 11, color: item.State == EpisodeState.Failed ? Ui.Red : item.IsWorking ? Ui.Pink : Ui.Secondary);
        if (item.State == EpisodeState.Failed)
        {
            status.MaxLines = 3;
            status.LineBreakMode = LineBreakMode.WordWrap;
        }
        var info = new VerticalStackLayout { Spacing = 3, Children = { name, status } };
        if (item.IsWorking)
        {
            var bar = ProgressBar(item.Progress, out var fill);
            info.Children.Add(bar);
            this.moving.Add((item, status, fill));
        }

        var actions = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (item.State == EpisodeState.Failed)
            actions.Children.Add(Ui.Chip(this.l.TryAgain, () => this.episodes.Retry(item.Id), symbol: "arrow.clockwise"));
        actions.Children.Add(Ui.SymbolButton("xmark", () => this.episodes.Remove(item.Id), 11, Ui.Tertiary, item.IsWorking ? this.l.Stop : this.l.Remove));

        return Ui.Card(Row(Ui.Symbol(item.IsLink ? "link" : "waveform", 14, item.IsWorking ? Ui.Pink : Ui.Secondary), info, actions), new Thickness(10, 7));
    }

    View DoneRow(EpisodeItem item)
    {
        var name = OneLine(item.Name, 12, bold: true);
        var summary = OneLine(item.WriteProblem ?? this.Summary(item), 11, color: item.WriteProblem != null ? Ui.Orange : Ui.Secondary);
        var info = new VerticalStackLayout { Spacing = 3, Children = { name, summary } };

        var actions = new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                this.CopyButton(item.Id + "/markdown", () => this.episodes.Markdown(item), this.l.CopyMarkdown),
                Ui.SymbolButton("chevron.right", () => this.episodes.Show(item.Id), 11, Ui.Secondary, this.l.Show)
            }
        };
        var card = Ui.Card(Row(Ui.Symbol("captions.bubble", 14, Ui.Green), info, actions), new Thickness(10, 7));
        card.AutomationId = "episode " + item.Name;
        return card;
    }

    static Grid Row(View icon, View info, View actions)
    {
        icon.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), info.At(column: 1), actions.At(column: 2) }
        };
    }

    /// <summary>"1:02:03 · 5 titles · 7 chapters", what it has.</summary>
    string Summary(EpisodeItem item)
    {
        var parts = new List<string> { EpisodeText.Time(item.Duration) };
        if (item.Titles.Count > 0)
            parts.Add(item.Titles.Count == 1 ? this.l.OneTitle : this.l.TitlesCountFormat(item.Titles.Count));
        if (item.Chapters.Count > 0)
            parts.Add(item.Chapters.Count == 1 ? this.l.OneChapter : this.l.ChaptersCountFormat(item.Chapters.Count));
        if (item.Finished is { } finished)
            parts.Add(finished.LocalDateTime.ToString("d"));
        return String.Join(" · ", parts);
    }

    string StatusText(EpisodeItem item)
    {
        var percent = item.Progress is { } p ? " " + p.ToString("P0") : "";
        return item.State switch
        {
            EpisodeState.Waiting when item.Lines.Count > 0 => this.l.WaitingToWrite,
            EpisodeState.Waiting when !this.episodes.CanTranscribe => this.l.WaitingForWhisper,
            EpisodeState.Waiting => this.l.Waiting,
            EpisodeState.Fetching => this.l.Downloading + percent,
            EpisodeState.Preparing => this.l.Preparing,
            EpisodeState.Transcribing => this.l.Transcribing + percent,
            EpisodeState.Writing => this.l.WritingFormat(this.episodes.Writer?.ServiceName ?? ""),
            EpisodeState.Failed => item.Error ?? "",
            _ => ""
        };
    }

    /// <summary>A thin bar: filled as far as it's got, or empty while the step doesn't say.</summary>
    static View ProgressBar(double? progress, out Grid fill)
    {
        const double height = 4;
        var track = new Grid { HeightRequest = height, Margin = new Thickness(0, 2, 0, 0) };
        track.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Separator });
        fill = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)] };
        fill.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Pink }.At(column: 0));
        SetFill(fill, progress);
        track.Children.Add(fill);
        return track;
    }

    static void SetFill(Grid fill, double? progress)
    {
        var done = Math.Clamp(progress ?? 0, 0, 1);
        fill.ColumnDefinitions[0].Width = new GridLength(Math.Max(done, 0.001), GridUnitType.Star);
        fill.ColumnDefinitions[1].Width = new GridLength(Math.Max(1 - done, 0.001), GridUnitType.Star);
    }

    /// <summary>One episode in full: what's written from it, each part with its copy button, and the transcript.</summary>
    void Detail(EpisodeItem item)
    {
        var back = Ui.SymbolButton("chevron.left", () => this.episodes.Show(null), 13, Ui.Text, this.l.Back);
        back.VerticalOptions = LayoutOptions.Start;
        var name = Ui.Label(item.Name, 14, bold: true);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.MaxLines = 2;
        var meta = OneLine(this.Meta(item), 11, color: Ui.Secondary);
        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { back.At(column: 0), new VerticalStackLayout { Spacing = 2, Children = { name, meta } }.At(column: 1) }
        });

        if (this.episodes.ConfirmingDelete == item.Id)
            this.Children.Add(this.ConfirmDelete(item));
        else
            this.Children.Add(this.DetailActions(item));

        if (item.WriteProblem != null)
            this.Children.Add(Note(this.l.NotWrittenFormat(item.WriteProblem), Ui.Orange, this.episodes.Writer != null ? Ui.Chip(this.l.Write, () => this.episodes.Retry(item.Id), tint: Ui.Pink, symbol: "sparkles") : null));

        var sections = new VerticalStackLayout { Spacing = 12 };
        if (item.Titles.Count > 0)
        {
            var titles = new VerticalStackLayout { Spacing = 4 };
            for (var i = 0; i < item.Titles.Count; i++)
            {
                var title = item.Titles[i];
                var text = Ui.Label(title, 12);
                text.MaxLines = 2;
                text.LineBreakMode = LineBreakMode.WordWrap;
                text.VerticalOptions = LayoutOptions.Center;
                titles.Children.Add(new Grid
                {
                    ColumnSpacing = 6,
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children = { text.At(column: 0), this.CopyButton($"{item.Id}/title/{i}", title).At(column: 1) }
                });
            }
            sections.Children.Add(this.Section(this.l.Titles, $"{item.Id}/titles", String.Join('\n', item.Titles), titles));
        }
        if (item.Description is { } description)
            sections.Children.Add(this.Section(this.l.Description, $"{item.Id}/description", description, Body(description)));
        if (item.ShortDescription is { } shortDescription)
            sections.Children.Add(this.Section(this.l.ShortDescription, $"{item.Id}/short", shortDescription, Body(shortDescription)));
        if (item.Chapters.Count > 0)
        {
            var chapters = EpisodeText.ChapterList(item.Chapters);
            sections.Children.Add(this.Section(this.l.Chapters, $"{item.Id}/chapters", chapters, Body(chapters)));
        }
        if (item.Tags.Count > 0)
        {
            var tags = String.Join(", ", item.Tags);
            sections.Children.Add(this.Section(this.l.Tags, $"{item.Id}/tags", tags, Body(tags)));
        }
        var transcript = EpisodeText.Transcript(item.Lines);
        var preview = transcript.Length > TranscriptPreview ? transcript[..(int)TranscriptPreview].TrimEnd() + "…" : transcript;
        sections.Children.Add(this.Section(this.l.Transcript, $"{item.Id}/transcript", transcript, Body(preview, Ui.Secondary)));

        this.Children.Add(GrowingList.Attach(this, sections, DetailHeight));
    }

    /// <summary>"1:02:03 · EN · written by Claude · talk.mp4".</summary>
    string Meta(EpisodeItem item)
    {
        var parts = new List<string> { EpisodeText.Time(item.Duration) };
        if (item.Language is { Length: > 0 } language && language != "auto")
            parts.Add(language.ToUpperInvariant());
        if (item.WrittenBy is { Length: > 0 } by)
            parts.Add(this.l.WrittenByFormat(by));
        parts.Add(item.IsLink ? item.Source : System.IO.Path.GetFileName(item.Source));
        return String.Join(" · ", parts);
    }

    View DetailActions(EpisodeItem item)
    {
        var copied = this.episodes.Copied == item.Id + "/markdown";
        return new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Chip(copied ? this.l.Copied : this.l.CopyMarkdown, () => this.episodes.Copy(item.Id + "/markdown", this.episodes.Markdown(item)), selected: true, tint: Ui.Pink, symbol: copied ? "checkmark" : "doc.on.doc"),
                Ui.Chip(this.l.SaveMarkdown, () => _ = this.episodes.SaveMarkdownAsync(item.Id), symbol: "doc.text"),
                Ui.Chip(this.l.SaveSubtitles, () => _ = this.episodes.SaveSubtitlesAsync(item.Id), symbol: "captions.bubble"),
                Ui.Chip(this.l.Delete, () => this.episodes.AskToDelete(item.Id), tint: Ui.Red, symbol: "trash", id: "Episode delete")
            }
        };
    }

    /// <summary>Asked before a transcript is deleted: it can't be had back without transcribing it again.</summary>
    View ConfirmDelete(EpisodeItem item)
    {
        var question = Ui.Label(this.l.DeleteQuestionFormat(item.Name), 12, bold: true);
        question.MaxLines = 3;
        question.LineBreakMode = LineBreakMode.WordWrap;
        var detail = Ui.Label(this.l.DeleteDetail, 11, color: Ui.Secondary);
        detail.MaxLines = 2;
        detail.LineBreakMode = LineBreakMode.WordWrap;
        var buttons = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Cancel, () => this.episodes.AskToDelete(null)),
                Ui.Chip(this.l.Delete, () => this.episodes.Delete(item.Id), selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Episode confirm delete")
            }
        };
        return Ui.Card(new VerticalStackLayout { Spacing = 6, Children = { question, detail, buttons } }, new Thickness(12, 10), wash: Ui.Red);
    }

    View Section(string heading, string key, string copy, View body)
    {
        var caption = Ui.Caption(heading);
        caption.VerticalOptions = LayoutOptions.Center;
        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { caption.At(column: 0), this.CopyButton(key, copy, this.l.CopySectionFormat(heading)).At(column: 1) }
        };
        return new VerticalStackLayout { Spacing = 4, Children = { header, body } };
    }

    static Label Body(string text, Color? color = null)
    {
        var label = Ui.Label(text, 12, color: color ?? Ui.Text);
        label.MaxLines = 60;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }

    /// <summary>A copy button, ticked for a moment once pressed.</summary>
    View CopyButton(string key, string text, string? hint = null) => this.CopyButton(key, () => text, hint);

    View CopyButton(string key, Func<string> text, string? hint = null)
    {
        var copied = this.episodes.Copied == key;
        return Ui.SymbolButton(copied ? "checkmark" : "doc.on.doc", () => this.episodes.Copy(key, text()), 11, copied ? Ui.Green : Ui.Secondary, hint ?? this.l.Copy, padding: new Thickness(4));
    }

    static Label OneLine(string text, double size, bool bold = false, Color? color = null)
    {
        var label = Ui.Label(text, size, bold: bold, color: color);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }
}
