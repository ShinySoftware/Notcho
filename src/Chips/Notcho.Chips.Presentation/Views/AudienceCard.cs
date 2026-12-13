using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Shiny.Maui.Controls.Barcodes;
using Shiny.Net.HttpServer.Ssh;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Views;

/// <summary>
/// The Presentation tab's audience card: the audience view's switch, the address and its code with the code on the slides
/// and the public link, the poll (made, opened, closed, its results on screen) and the questions as they come (each to
/// put on screen, mark answered or dismiss). The presenter window has the same questions and poll during a show.
/// </summary>
/// <remarks>Built again whole with the tab when <see cref="AudienceService.Changed"/> says so (a few times a second at most).</remarks>
sealed class AudienceCard
{
    const double CodeSize = 112;

    /// <summary>The questions listed at most; the rest are counted.</summary>
    const int ListedQuestions = 8;

    // Not static only because its strings are looked up by this type.
    AudienceCard()
    {
    }

    public static View Build(AudienceService audience, PollEntry polls, AudienceCardLocalized l)
    {
        var body = new VerticalStackLayout { Spacing = 10 };
        body.Children.Add(Header(audience, l));
        if (audience.IsRunning)
        {
            body.Children.Add(Joining(audience, l));
            body.Children.Add(Poll(audience.Room, polls, l));
            body.Children.Add(Questions(audience.Room, l));
        }
        return Ui.Card(body, background: Ui.Raised);
    }

    static View Header(AudienceService audience, AudienceCardLocalized l)
    {
        var on = audience.IsRunning;
        var title = Ui.Label(l.AudienceView, 15, bold: true);
        var about = Wrapped(audience.Error is { } error ? l.CouldntStartFormat(error) : on ? l.OnAbout : l.OffAbout, audience.Error != null ? Ui.Orange : Ui.Secondary);
        var toggle = Ui.Chip(on ? l.Stop : l.Start, () => _ = audience.ToggleAsync(), selected: on, tint: Ui.Green,
            symbol: on ? "stop.fill" : "person.3.fill", id: "AudienceToggle");
        toggle.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new VerticalStackLayout { Spacing = 2, Children = { title, about } }.At(column: 0),
                toggle.At(column: 1)
            }
        };
    }

    /// <summary>The address and its code, the code on the slides, the public link and the questions switch.</summary>
    static View Joining(AudienceService audience, AudienceCardLocalized l)
    {
        var join = audience.JoinUrl ?? "";
        var code = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Colors.White,
            Padding = 6,
            VerticalOptions = LayoutOptions.Start,
            Content = new QRCodeView { Value = join, Size = (int)CodeSize, WidthRequest = CodeSize, HeightRequest = CodeSize, BackgroundColor = Colors.White }
        };

        var info = new VerticalStackLayout { Spacing = 6 };
        info.Children.Add(Ui.Caption(audience.PublicUrl != null ? l.PublicAddress : l.ThisNetwork));
        var address = Ui.Label(AudienceOverlay.Short(join), 17, bold: true, color: Ui.Yellow);
        address.LineBreakMode = LineBreakMode.CharacterWrap;
        address.MaxLines = 2;
        info.Children.Add(address);

        var chips = new List<View>();
        if (audience.ShowRuns)
            chips.Add(Ui.Chip(l.CodeOnScreen, () => _ = audience.ToggleCodeAsync(), selected: audience.Room.Screen == AudienceScreen.Code, tint: Ui.Yellow, symbol: "qrcode", id: "AudienceCode"));
        var tunnel = audience.TunnelState;
        var linkOn = tunnel is not (QuickTunnelState.Stopped or QuickTunnelState.Failed);
        chips.Add(Ui.Chip(l.PublicLink, audience.ToggleTunnel, selected: linkOn, tint: Ui.Blue, symbol: "globe", id: "AudiencePublic"));
        chips.Add(Ui.Chip(l.TakeQuestions, () => audience.QuestionsOn = !audience.QuestionsOn, selected: audience.QuestionsOn, tint: Ui.Green, symbol: "questionmark.bubble"));
        info.Children.Add(ChipRows(chips, SettingsKit.WindowWidth - CodeSize - 80));

        if (linkOn && tunnel != QuickTunnelState.Connected)
            info.Children.Add(Wrapped(l.PublicOpening, Ui.Secondary));
        else if (tunnel == QuickTunnelState.Failed)
            info.Children.Add(Wrapped(l.PublicFailedFormat(audience.TunnelError ?? ""), Ui.Orange));
        else if (tunnel == QuickTunnelState.Connected)
            info.Children.Add(Wrapped(l.PublicAbout, Ui.Secondary));
        if (!audience.ShowRuns)
            info.Children.Add(Wrapped(l.CodeWhenShowRuns, Ui.Tertiary));

        return new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { code.At(column: 0), info.At(column: 1) }
        };
    }

    /// <summary>The poll: New poll… when there's none; else its question, each option's votes, and what can be done with it.</summary>
    static View Poll(AudienceRoom room, PollEntry polls, AudienceCardLocalized l)
    {
        var section = new VerticalStackLayout { Spacing = 4 };
        section.Children.Add(Ui.Caption(l.Poll));
        if (room.Poll is not { } poll)
        {
            section.Children.Add(ChipRows([Ui.Chip(l.NewPoll, polls.Show, symbol: "chart.bar.fill", id: "AudienceNewPoll")]));
            return section;
        }

        section.Children.Add(Wrapped(poll.Question, Ui.Text, 14, bold: true));
        foreach (var (option, i) in poll.Options.Select((o, i) => (o, i)))
            section.Children.Add(Ui.Label(OptionLine(option, poll.Counts[i], poll.Total, l), 12, color: Ui.Secondary));
        var state = poll.State switch
        {
            PollState.Ready => l.PollReady,
            PollState.Open => l.PollOpen,
            _ => l.PollClosed
        };
        section.Children.Add(Ui.Label($"{state} · {(poll.Total == 1 ? l.OneVote : l.VotesFormat(poll.Total))}", 12, color: poll.State == PollState.Open ? Ui.Green : Ui.Tertiary));

        var chips = new List<View>
        {
            poll.State == PollState.Open
                ? Ui.Chip(l.ClosePoll, room.ClosePoll, selected: true, tint: Ui.Orange, symbol: "stop.fill")
                : Ui.Chip(l.OpenPoll, room.OpenPoll, tint: Ui.Green, symbol: "play.fill"),
            Ui.Chip(l.ResultsOnScreen, room.TogglePollOnScreen, selected: room.Screen == AudienceScreen.Poll, tint: Ui.Yellow, symbol: "chart.bar.fill"),
            Ui.Chip(l.NewPoll, polls.Show, symbol: "plus"),
            Ui.Chip(l.ClearPoll, room.ClearPoll, symbol: "trash")
        };
        section.Children.Add(ChipRows(chips));
        return section;
    }

    static string OptionLine(string option, int count, int total, AudienceCardLocalized l)
    {
        var share = total > 0 ? (double)count / total : 0;
        return $"{option}: {(count == 1 ? l.OneVote : l.VotesFormat(count))} ({share:P0})";
    }

    /// <summary>The questions, newest first: each to put on screen, mark answered or dismiss.</summary>
    static View Questions(AudienceRoom room, AudienceCardLocalized l)
    {
        var section = new VerticalStackLayout { Spacing = 6 };
        var questions = room.Questions;
        var fresh = room.NewQuestions;
        section.Children.Add(Ui.Caption(fresh > 0 ? l.QuestionsNewFormat(fresh) : l.Questions));
        if (questions.Count == 0)
        {
            section.Children.Add(Wrapped(room.QuestionsOn ? l.NoQuestions : l.QuestionsOff, Ui.Tertiary));
            return section;
        }

        var shown = room.ShownQuestion?.Id;
        foreach (var question in questions.Reverse().Take(ListedQuestions))
            section.Children.Add(Row(room, question, question.Id == shown, l));
        if (questions.Count > ListedQuestions)
            section.Children.Add(Wrapped(l.MoreFormat(questions.Count - ListedQuestions), Ui.Tertiary));
        section.Children.Add(ChipRows([Ui.Chip(l.ClearQuestions, room.ClearQuestions, symbol: "trash")]));
        return section;
    }

    static View Row(AudienceRoom room, AudienceQuestion question, bool onScreen, AudienceCardLocalized l)
    {
        var answered = question.State == QuestionState.Answered;
        var text = Wrapped(question.Text, answered ? Ui.Tertiary : Ui.Text, 13);
        var who = Ui.Label($"{question.Name ?? l.Anonymous} · {question.Asked.ToLocalTime():t}", 11, color: Ui.Tertiary);
        var chips = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                onScreen
                    ? Ui.Chip(l.OffScreen, room.Hide, selected: true, tint: Ui.Yellow, symbol: "eye.slash")
                    : Ui.Chip(l.OnScreen, () => room.ShowQuestion(question.Id), symbol: "play.rectangle.fill"),
                Ui.Chip(answered ? l.NotAnswered : l.Answered, () => room.Answer(question.Id), selected: answered, tint: Ui.Green, symbol: "checkmark"),
                Ui.Chip(l.Dismiss, () => room.Dismiss(question.Id), symbol: "xmark")
            }
        };
        return new VerticalStackLayout { Spacing = 3, Children = { text, who, chips } };
    }

    static Label Wrapped(string text, Color color, double size = 12, bool bold = false)
    {
        var label = Ui.Label(text, size, bold: bold, color: color);
        label.MaxLines = 6;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }
}
