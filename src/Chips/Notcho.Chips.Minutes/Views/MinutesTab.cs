using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Meeting minutes tab: the big Record button with the time and a level while it records, a reminder to tell the
/// others, what's missing to transcribe or write, then the meetings on their way and those done, each opened in full to
/// copy its summary, action items and transcript, put the action items on the task list, save it as Markdown, or delete it
/// (asked first). Built again whenever anything changes but the recording's time and level and how far the one under way
/// has got, which move in place (<see cref="ShowLive"/>). What it shows is the service's, as the tab is built again often.
/// </summary>
sealed class MinutesTab : VerticalStackLayout
{
    const double ListHeight = 260;
    const double DetailHeight = 330;
    const double TranscriptPreview = 700;
    const double ButtonSize = 52;

    readonly MinutesService minutes;
    readonly INotches notches;
    readonly MinutesTabLocalized l;
    /// <summary>The rows under way: their status line and bar, moved on in place.</summary>
    readonly List<(MinutesMeeting Meeting, Label Status, Grid Fill)> moving = [];
    Label? elapsed;
    Grid? level;

    public MinutesTab(MinutesService minutes, INotches notches, MinutesTabLocalized l)
    {
        this.minutes = minutes;
        this.notches = notches;
        this.l = l;
        this.Spacing = 10;

        if (minutes.Open is { } open)
        {
            this.Detail(open);
            return;
        }

        this.Children.Add(this.Recorder());
        foreach (var note in this.Notes())
            this.Children.Add(note);

        var queue = minutes.Queue;
        var done = minutes.Done;
        if (queue.Count == 0 && done.Count == 0)
            return;

        var list = new VerticalStackLayout { Spacing = 6 };
        if (queue.Count > 0)
        {
            list.Children.Add(Ui.Caption(l.OnTheirWayFormat(queue.Count)));
            foreach (var meeting in queue)
                list.Children.Add(this.QueueRow(meeting));
        }
        if (done.Count > 0)
        {
            list.Children.Add(Ui.Caption(l.MeetingsFormat(done.Count)));
            foreach (var meeting in done)
                list.Children.Add(this.DoneRow(meeting));
        }
        this.Children.Add(queue.Count + done.Count > 3 ? GrowingList.Attach(this, list, ListHeight) : list);
    }

    /// <summary>The recording's time and level, and how far the one under way has got, moved on in place.</summary>
    public void ShowLive()
    {
        this.elapsed?.Text = this.minutes.ElapsedText;
        if (this.level != null)
            SetFill(this.level, this.minutes.Level);
        foreach (var (meeting, status, fill) in this.moving)
        {
            status.Text = this.StatusText(meeting);
            SetFill(fill, meeting.Progress);
        }
    }

    /// <summary>The big button, what it's recording and for how long, a level, and the reminder to say so.</summary>
    View Recorder()
    {
        var recording = this.minutes.IsRecording;
        var button = new Border
        {
            WidthRequest = ButtonSize,
            HeightRequest = ButtonSize,
            StrokeThickness = recording ? 0 : 3,
            Stroke = Ui.Red,
            StrokeShape = new RoundRectangle { CornerRadius = ButtonSize / 2 },
            BackgroundColor = recording ? Ui.Red : Ui.Red.WithAlpha(0.15f),
            VerticalOptions = LayoutOptions.Center,
            AutomationId = "Minutes record",
            Content = Ui.Symbol(recording ? "stop.fill" : "record.circle.fill", recording ? 20 : 26, recording ? Ui.Text : Ui.Red).CenteredVertically()
        }.Pressable(() => _ = this.minutes.ToggleAsync());
        SemanticProperties.SetDescription(button, recording ? this.l.Stop : this.l.Record);
        button.IsEnabled = this.minutes.IsSupported;

        var title = Ui.Label(recording ? this.minutes.Current?.Name ?? this.l.Recording : this.l.Record, 14, bold: true);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.MaxLines = 1;
        var lines = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { title } };
        if (recording)
        {
            this.elapsed = Ui.Label(this.minutes.ElapsedText, 20, bold: true, color: Ui.Red);
            this.elapsed.FontFamily = "Menlo";
            lines.Children.Add(this.elapsed);
            lines.Children.Add(Bar(this.minutes.Level, Ui.Red, out var fill));
            this.level = fill;
        }
        else
        {
            var lead = Ui.Label(this.l.Lead, 11, color: Ui.Secondary);
            lead.MaxLines = 3;
            lead.LineBreakMode = LineBreakMode.WordWrap;
            lines.Children.Add(lead);
        }

        var tell = Ui.Label(this.l.TellOthers, 11, color: recording ? Ui.Red : Ui.Orange);
        tell.MaxLines = 2;
        tell.LineBreakMode = LineBreakMode.WordWrap;
        var row = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { button.At(column: 0), lines.At(column: 1) }
        };
        return Ui.Card(new VerticalStackLayout { Spacing = 8, Children = { row, tell } }, new Thickness(12, 10), wash: recording ? Ui.Red : null);
    }

    /// <summary>What's missing, and where to get it: this computer can't, permissions, a transcriber, an AI service, a recording that stopped.</summary>
    IEnumerable<View> Notes()
    {
        if (!this.minutes.IsSupported)
        {
            yield return Note(this.minutes.Unsupported ?? this.l.NotHere, Ui.Orange, null);
            yield break;
        }
        if (this.minutes.Problem is { } problem)
            yield return Note(problem, Ui.Orange, null);
        if (this.minutes.NeedsComputerPermission || this.minutes.NeedsMicrophonePermission)
            yield return Note(this.l.NeedsPermission, Ui.Orange, Ui.Chip(this.l.Settings, () => this.notches.OpenSettings(MinutesService.TabId), tint: Ui.Orange, symbol: "lock.shield.fill"));
        if (this.minutes.Transcriber is not { } transcriber)
            yield return Note(this.l.NoTranscriber, Ui.Orange, null);
        else if (!transcriber.CanTranscribe)
            yield return Note(transcriber.WhyNot ?? this.l.NoTranscriber, Ui.Orange, transcriber.SettingsPage is { } page ? Ui.Chip(this.l.Settings, () => this.notches.OpenSettings(page), tint: Ui.Orange, symbol: "waveform") : null);
        if (this.minutes.Writer == null)
            yield return Note(this.minutes.HasAssistant ? this.l.NoWriter : this.l.NoAssistant, Ui.Secondary, null);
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

    View QueueRow(MinutesMeeting meeting)
    {
        var name = OneLine(meeting.Name, 12, bold: true);
        var failed = meeting.State == MinutesState.Failed;
        var status = OneLine(this.StatusText(meeting), 11, color: failed ? Ui.Red : meeting.IsWorking ? Ui.Pink : Ui.Secondary);
        if (failed)
        {
            status.MaxLines = 3;
            status.LineBreakMode = LineBreakMode.WordWrap;
        }
        var info = new VerticalStackLayout { Spacing = 3, Children = { name, status } };
        if (meeting.IsWorking)
        {
            info.Children.Add(Bar(meeting.Progress, Ui.Pink, out var fill));
            this.moving.Add((meeting, status, fill));
        }

        var actions = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (failed && meeting.Recording != null)
            actions.Children.Add(Ui.Chip(this.l.TryAgain, () => this.minutes.Retry(meeting.Id), symbol: "arrow.clockwise"));
        if (this.minutes.ConfirmingDelete == meeting.Id)
            actions.Children.Add(Ui.Chip(this.l.Delete, () => this.minutes.Delete(meeting.Id), selected: true, tint: Ui.Red, symbol: "trash.fill"));
        else
            actions.Children.Add(Ui.SymbolButton("trash", () => this.minutes.AskToDelete(meeting.Id), 11, Ui.Tertiary, this.l.Delete));

        return Ui.Card(Row(Ui.Symbol("waveform", 14, meeting.IsWorking ? Ui.Pink : Ui.Secondary), info, actions), new Thickness(10, 7));
    }

    View DoneRow(MinutesMeeting meeting)
    {
        var name = OneLine(meeting.Name, 12, bold: true);
        var summary = OneLine(meeting.WriteProblem ?? this.Summary(meeting), 11, color: meeting.WriteProblem != null ? Ui.Orange : Ui.Secondary);
        var info = new VerticalStackLayout { Spacing = 3, Children = { name, summary } };
        var actions = new HorizontalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                this.CopyButton(meeting.Id + "/markdown", () => this.minutes.Markdown(meeting), this.l.CopyMarkdown),
                Ui.SymbolButton("chevron.right", () => this.minutes.Show(meeting.Id), 11, Ui.Secondary, this.l.Show)
            }
        };
        var card = Ui.Card(Row(Ui.Symbol("person.2.wave.2.fill", 14, Ui.Green), info, actions), new Thickness(10, 7));
        card.AutomationId = "minutes meeting";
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

    /// <summary>"42:10 · 3 action items · 12/18/2026", what it has.</summary>
    string Summary(MinutesMeeting meeting)
    {
        var parts = new List<string> { MinutesText.Time(meeting.Duration) };
        if (meeting.Actions.Count > 0)
            parts.Add(meeting.Actions.Count == 1 ? this.l.OneAction : this.l.ActionsCountFormat(meeting.Actions.Count));
        parts.Add(meeting.Started.LocalDateTime.ToString("d"));
        return String.Join(" · ", parts);
    }

    string StatusText(MinutesMeeting meeting)
    {
        var percent = meeting.Progress is { } p ? " " + p.ToString("P0") : "";
        return meeting.State switch
        {
            MinutesState.Waiting when meeting.Lines.Count > 0 => this.l.WaitingToWrite,
            MinutesState.Waiting when !this.minutes.CanTranscribe => this.l.WaitingForTranscriber,
            MinutesState.Waiting => this.l.Waiting,
            MinutesState.Transcribing => this.l.Transcribing + percent,
            MinutesState.Writing => this.l.WritingFormat(this.minutes.Writer?.ServiceName ?? ""),
            MinutesState.Failed => meeting.Error ?? "",
            _ => ""
        };
    }

    /// <summary>A thin bar: filled as far as it's got (or as loud as it is), or empty while it doesn't say.</summary>
    static View Bar(double? amount, Color color, out Grid fill)
    {
        const double height = 4;
        var track = new Grid { HeightRequest = height, Margin = new Thickness(0, 2, 0, 0) };
        track.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = Ui.Separator });
        fill = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)] };
        fill.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = height / 2 }, BackgroundColor = color }.At(column: 0));
        SetFill(fill, amount);
        track.Children.Add(fill);
        return track;
    }

    static void SetFill(Grid fill, double? amount)
    {
        var done = Math.Clamp(amount ?? 0, 0, 1);
        fill.ColumnDefinitions[0].Width = new GridLength(Math.Max(done, 0.001), GridUnitType.Star);
        fill.ColumnDefinitions[1].Width = new GridLength(Math.Max(1 - done, 0.001), GridUnitType.Star);
    }

    /// <summary>One meeting in full: its summary, its action items (each to the task list), and the transcript.</summary>
    void Detail(MinutesMeeting meeting)
    {
        var back = Ui.SymbolButton("chevron.left", () => this.minutes.Show(null), 13, Ui.Text, this.l.Back);
        back.VerticalOptions = LayoutOptions.Start;
        var name = Ui.Label(meeting.Name, 14, bold: true);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.MaxLines = 2;
        var meta = OneLine(this.Meta(meeting), 11, color: Ui.Secondary);
        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { back.At(column: 0), new VerticalStackLayout { Spacing = 2, Children = { name, meta } }.At(column: 1) }
        });

        this.Children.Add(this.minutes.ConfirmingDelete == meeting.Id ? this.ConfirmDelete(meeting) : this.DetailActions(meeting));

        if (meeting.Interrupted)
            this.Children.Add(Note(this.l.Interrupted, Ui.Secondary, null));
        if (meeting.WriteProblem != null)
            this.Children.Add(Note(this.l.NotWrittenFormat(meeting.WriteProblem), Ui.Orange, this.minutes.Writer != null ? Ui.Chip(this.l.Write, () => this.minutes.Retry(meeting.Id), tint: Ui.Pink, symbol: "sparkles") : null));

        var sections = new VerticalStackLayout { Spacing = 12 };
        if (meeting.Summary is { } summary)
            sections.Children.Add(this.Section(this.l.Summary, $"{meeting.Id}/summary", summary, Body(summary)));
        if (meeting.Actions.Count > 0)
            sections.Children.Add(this.ActionsSection(meeting));
        var transcript = MinutesText.Transcript(meeting.Lines);
        if (transcript.Length > 0)
        {
            var preview = transcript.Length > TranscriptPreview ? transcript[..(int)TranscriptPreview].TrimEnd() + "…" : transcript;
            sections.Children.Add(this.Section(this.l.Transcript, $"{meeting.Id}/transcript", transcript, Body(preview, Ui.Secondary)));
        }
        this.Children.Add(GrowingList.Attach(this, sections, DetailHeight));
    }

    /// <summary>The action items, each with its own Add to Tasks (or ticked once there), and one to add them all.</summary>
    View ActionsSection(MinutesMeeting meeting)
    {
        var tasks = this.minutes.Tasks;
        var items = new VerticalStackLayout { Spacing = 4 };
        for (var i = 0; i < meeting.Actions.Count; i++)
        {
            var index = i;
            var action = meeting.Actions[i];
            var text = Ui.Label(action.Text, 12);
            text.MaxLines = 3;
            text.LineBreakMode = LineBreakMode.WordWrap;
            text.VerticalOptions = LayoutOptions.Center;
            var row = new Grid
            {
                ColumnSpacing = 6,
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { Ui.Symbol(action.AddedToTasks ? "checkmark.circle.fill" : "circle", 12, action.AddedToTasks ? Ui.Green : Ui.Secondary).CenteredVertically().At(column: 0), text.At(column: 1) }
            };
            if (action.AddedToTasks)
                row.Children.Add(OneLine(this.l.AddedToTasksFormat(tasks?.Name ?? ""), 10, color: Ui.Green).CenteredVertically().At(column: 2));
            else if (tasks != null)
                row.Children.Add(Ui.Chip(this.l.AddToFormat(tasks.Name), () => this.minutes.AddToTasks(meeting.Id, index), symbol: "plus").At(column: 2));
            items.Children.Add(row);
        }
        var list = String.Join('\n', meeting.Actions.Select(a => "- " + a.Text));
        var caption = Ui.Caption(this.l.ActionItems);
        caption.VerticalOptions = LayoutOptions.Center;
        var buttons = new HorizontalStackLayout { Spacing = 4 };
        if (tasks != null && meeting.Actions.Any(a => !a.AddedToTasks))
            buttons.Children.Add(Ui.Chip(this.l.AddAllToFormat(tasks.Name), () => this.minutes.AddAllToTasks(meeting.Id), tint: Ui.Orange, symbol: "checklist"));
        buttons.Children.Add(this.CopyButton($"{meeting.Id}/actions", list, this.l.CopySectionFormat(this.l.ActionItems)));
        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { caption.At(column: 0), buttons.At(column: 1) }
        };
        return new VerticalStackLayout { Spacing = 4, Children = { header, items } };
    }

    /// <summary>"42:10 · EN · written by Claude · Thursday, December 18, 2026 10:00".</summary>
    string Meta(MinutesMeeting meeting)
    {
        var parts = new List<string> { MinutesText.Time(meeting.Duration) };
        if (meeting.Language is { Length: > 0 } language && language != "auto")
            parts.Add(language.ToUpperInvariant());
        if (meeting.WrittenBy is { Length: > 0 } by)
            parts.Add(this.l.WrittenByFormat(by));
        parts.Add(meeting.Started.LocalDateTime.ToString("f"));
        return String.Join(" · ", parts);
    }

    View DetailActions(MinutesMeeting meeting)
    {
        var copied = this.minutes.Copied == meeting.Id + "/markdown";
        var row = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Chip(copied ? this.l.Copied : this.l.CopyMarkdown, () => this.minutes.Copy(meeting.Id + "/markdown", this.minutes.Markdown(meeting)), selected: true, tint: Ui.Pink, symbol: copied ? "checkmark" : "doc.on.doc"),
                Ui.Chip(this.l.SaveMarkdown, () => _ = this.minutes.SaveMarkdownAsync(meeting.Id), symbol: "doc.text")
            }
        };
        if (meeting.Recording != null)
            row.Children.Add(Ui.Chip(this.l.SaveRecording, () => _ = this.minutes.SaveRecordingAsync(meeting.Id), symbol: "waveform"));
        row.Children.Add(Ui.Chip(this.l.Delete, () => this.minutes.AskToDelete(meeting.Id), tint: Ui.Red, symbol: "trash", id: "Minutes delete"));
        return row;
    }

    /// <summary>Asked before a meeting is deleted: its minutes can't be had back.</summary>
    View ConfirmDelete(MinutesMeeting meeting)
    {
        var question = Ui.Label(this.l.DeleteQuestionFormat(meeting.Name), 12, bold: true);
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
                Ui.Chip(this.l.Cancel, () => this.minutes.AskToDelete(null)),
                Ui.Chip(this.l.Delete, () => this.minutes.Delete(meeting.Id), selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Minutes confirm delete")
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
        var copied = this.minutes.Copied == key;
        return Ui.SymbolButton(copied ? "checkmark" : "doc.on.doc", () => this.minutes.Copy(key, text()), 11, copied ? Ui.Green : Ui.Secondary, hint ?? this.l.Copy, padding: new Thickness(4));
    }

    static Label OneLine(string text, double size, bool bold = false, Color? color = null)
    {
        var label = Ui.Label(text, size, bold: bold, color: color);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }
}
