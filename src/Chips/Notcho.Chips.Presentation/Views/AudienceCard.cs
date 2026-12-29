using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Shiny.Maui.Controls.Barcodes;
using Shiny.Net.HttpServer.Ssh;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Views;

/// <summary>
/// The Presentation tab's audience card: the audience view's switch, the address and its code with the code on the slides
/// and the public link, the poll (made, opened, closed, its results on screen; or one of the polls saved before the talk
/// loaded, or the next of them) and the questions as they come, the most upvoted first (each to put on screen or on On
/// air's lower third, mark answered or dismiss). The presenter window has the same questions and poll during a show.
/// </summary>
/// <remarks>Built again whole with the tab when <see cref="AudienceService.Changed"/> says so (a few times a second at most).</remarks>
sealed class AudienceCard
{
    const double CodeSize = 112;

    /// <summary>The questions listed at most; the rest are counted.</summary>
    const int ListedQuestions = 8;

    /// <summary>How much of a saved poll's question its chip shows.</summary>
    const int SavedLength = 32;

    // Not static only because its strings are looked up by this type.
    AudienceCard()
    {
    }

    /// <param name="invite">The invite screen, its switch and displays under the rest; null where there's none.</param>
    public static View Build(AudienceService audience, AudienceCardLocalized l, InviteScreens? invite = null)
    {
        var body = new VerticalStackLayout { Spacing = 10 };
        body.Children.Add(Header(audience, l));
        if (audience.IsRunning)
        {
            body.Children.Add(Joining(audience, l));
            body.Children.Add(Questions(audience, l));
        }
        // The invite screen: the code and address big on displays of their own, show or no show.
        if (invite is { IsAvailable: true })
            body.Children.Add(InviteRow.Build(invite, Ui.ContentWidth - 32));
        return Ui.Card(body, background: Ui.Raised);
    }

    /// <summary>
    /// The polls' own card, there whether or not the audience view is on, so there's somewhere to write them before a talk.
    /// While it's on, the poll in the room is here too, and a saved one is asked with a click; until then a click edits them.
    /// </summary>
    /// <param name="library">The polls saved before the talk.</param>
    /// <param name="polls">The poll editor's window, where they're written.</param>
    public static View Polls(AudienceService audience, PollEditor polls, PollLibrary library, AudienceCardLocalized l)
    {
        var body = new VerticalStackLayout { Spacing = 10, Children = { Ui.Label(l.Polls, 15, bold: true) } };
        if (audience.IsRunning)
        {
            body.Children.Add(Poll(audience.Room, polls, library, l));
            return Ui.Card(body, background: Ui.Raised);
        }
        body.Children.Add(Wrapped(l.PollsAbout, Ui.Secondary));
        var chips = library.Ready.Select((p, i) => Ui.Chip($"{i + 1}. {Short(p.Title)}", () => polls.Show(p.Id))).ToList();
        chips.Add(Ui.Chip(library.Polls.Count > 0 ? l.EditPolls : l.MakePolls, () => polls.Show(), tint: Ui.Blue, symbol: "list.number", id: "PresentationPolls"));
        body.Children.Add(ChipRows(chips));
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
        chips.Add(Ui.Chip(l.QuestionList, () => audience.QuestionListOn = !audience.QuestionListOn, selected: audience.QuestionListOn, tint: Ui.Green, symbol: "hand.thumbsup"));
        if (audience.CanCaption)
            chips.Add(Ui.Chip(l.CaptionsOnPhones, () => audience.CaptionsOn = !audience.CaptionsOn, selected: audience.CaptionsOn, tint: Ui.Yellow, symbol: "captions.bubble"));
        if (audience.CanShowReactions)
            chips.Add(Ui.Chip(l.TakeReactions, () => audience.ReactionsOn = !audience.ReactionsOn, selected: audience.ReactionsOn, tint: Ui.Pink, symbol: "heart"));
        info.Children.Add(ChipRows(chips, Ui.ContentWidth - CodeSize - 52));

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

    /// <summary>
    /// The poll: New poll… when there's none; else its question, each option's votes, and what can be done with it. Under
    /// it, the saved polls to load in its place.
    /// </summary>
    static View Poll(AudienceRoom room, PollEditor polls, PollLibrary library, AudienceCardLocalized l)
    {
        var section = new VerticalStackLayout { Spacing = 4 };
        section.Children.Add(Ui.Caption(l.Poll));
        if (room.Poll is not { } poll)
        {
            section.Children.Add(ChipRows([Ui.Chip(l.NewPoll, polls.New, symbol: "chart.bar.fill", id: "AudienceNewPoll")]));
            section.Children.Add(Saved(room, library, polls, l));
            return section;
        }

        section.Children.Add(Wrapped(poll.Question, Ui.Text, 14, bold: true));
        // The presenter sees the counts even while the room doesn't: only the slides and the phones wait for them.
        var correct = poll.Rules.Correct;
        foreach (var (option, i) in poll.Options.Select((o, i) => (o, i)))
        {
            var name = correct == i ? $"✓ {option}" : option;
            section.Children.Add(Ui.Label(OptionLine(name, poll.Counts[i], poll.Total, l), 12, color: correct == i ? Ui.Green : Ui.Secondary));
        }
        var state = poll.State switch
        {
            PollState.Ready => l.PollReady,
            PollState.Open => l.PollOpen,
            _ => l.PollClosed
        };
        section.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Label($"{state} · {(poll.Total == 1 ? l.OneVote : l.VotesFormat(poll.Total))}", 12, color: poll.State == PollState.Open ? Ui.Green : Ui.Tertiary),
                new PollCountdown(room)
            }
        });
        if (RulesLine(poll.Rules, l) is { Length: > 0 } rules)
            section.Children.Add(Ui.Label(rules, 11, color: Ui.Tertiary));

        var chips = new List<View>
        {
            poll.State == PollState.Open
                ? Ui.Chip(l.ClosePoll, room.ClosePoll, selected: true, tint: Ui.Orange, symbol: "stop.fill")
                : Ui.Chip(l.OpenPoll, room.OpenPoll, tint: Ui.Green, symbol: "play.fill")
        };
        if (poll is { State: PollState.Open, ClosesAt: not null })
            chips.Add(Ui.Chip(l.AddTime, () => room.AddTime(TimeSpan.FromSeconds(30)), symbol: "plus.circle.fill"));
        chips.Add(Ui.Chip(l.ResultsOnScreen, room.TogglePollOnScreen, selected: room.Screen == AudienceScreen.Poll, tint: Ui.Yellow, symbol: "chart.bar.fill"));
        chips.Add(Ui.Chip(l.NewPoll, polls.New, symbol: "plus"));
        chips.Add(Ui.Chip(l.ClearPoll, room.ClearPoll, symbol: "trash"));
        section.Children.Add(ChipRows(chips));
        section.Children.Add(Saved(room, library, polls, l));
        return section;
    }

    /// <summary>What's different about how the poll runs, in a line: "1:00 · Up to 2 · Results hidden · Quiz"; empty for a plain one.</summary>
    static string RulesLine(PollRules rules, AudienceCardLocalized l)
    {
        var parts = new List<string>();
        if (rules.TimeLimit > 0)
            parts.Add(PollClock.Format(rules.TimeLimit));
        if (rules.MostPicks > 1)
            parts.Add(l.UpToFormat(rules.MostPicks));
        if (rules.ChangeVote)
            parts.Add(l.CanChange);
        if (rules.HideResults)
            parts.Add(l.ResultsHidden);
        if (rules.IsQuiz)
            parts.Add(l.Quiz);
        return String.Join(" · ", parts);
    }

    /// <summary>
    /// The polls saved before the talk, a chip each (the one in the room picked), to load in place of the poll there is,
    /// ready to open and with no votes; Next poll, the one after the last loaded; and Edit polls, in the poll editor.
    /// </summary>
    static View Saved(AudienceRoom room, PollLibrary library, PollEditor polls, AudienceCardLocalized l)
    {
        var section = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(0, 6, 0, 0) };
        var ready = library.Ready;
        section.Children.Add(Ui.Caption(l.SavedPolls));
        var loaded = room.Poll?.SavedId;
        var chips = ready.Select((p, i) => Ui.Chip($"{i + 1}. {Short(p.Title)}", () => library.Use(p.Id), selected: p.Id == loaded, tint: Ui.Green)).ToList();
        if (ready.Count > 0)
        {
            chips.Add(library.Next != null
                ? Ui.Chip(l.NextPoll, () => library.UseNext(), symbol: "forward.fill", id: "AudienceNextPoll")
                : Ui.Chip(l.NoMorePolls, () => { }, symbol: "checkmark"));
        }
        chips.Add(Ui.Chip(ready.Count > 0 ? l.EditPolls : l.MakePolls, () => polls.Show(), symbol: "list.number"));
        section.Children.Add(ChipRows(chips));
        if (ready.Count == 0)
            section.Children.Add(Wrapped(l.NoSavedPolls, Ui.Tertiary));
        return section;
    }

    static string Short(string text) => text.Length > SavedLength ? text[..(SavedLength - 1)].TrimEnd() + "…" : text;

    static string OptionLine(string option, int count, int total, AudienceCardLocalized l)
    {
        var share = total > 0 ? (double)count / total : 0;
        return $"{option}: {(count == 1 ? l.OneVote : l.VotesFormat(count))} ({share:P0})";
    }

    /// <summary>
    /// The questions, as <see cref="AudienceRoom.Ranked"/> puts them (waiting before answered, the most upvoted first, then
    /// the newest): each to put on screen or on the lower third, mark answered or dismiss.
    /// </summary>
    static View Questions(AudienceService audience, AudienceCardLocalized l)
    {
        var room = audience.Room;
        var section = new VerticalStackLayout { Spacing = 6 };
        var questions = room.Ranked;
        var fresh = room.NewQuestions;
        section.Children.Add(Ui.Caption(fresh > 0 ? l.QuestionsNewFormat(fresh) : l.Questions));
        if (questions.Count == 0)
        {
            section.Children.Add(Wrapped(room.QuestionsOn ? l.NoQuestions : l.QuestionsOff, Ui.Tertiary));
            return section;
        }

        var shown = room.ShownQuestion?.Id;
        var lowerThird = audience.LowerThirdQuestion;
        foreach (var question in questions.Take(ListedQuestions))
            section.Children.Add(Row(audience, question, question.Id == shown, question.Id == lowerThird, l));
        if (questions.Count > ListedQuestions)
            section.Children.Add(Wrapped(l.MoreFormat(questions.Count - ListedQuestions), Ui.Tertiary));
        section.Children.Add(ChipRows([Ui.Chip(l.ClearQuestions, room.ClearQuestions, symbol: "trash")]));
        return section;
    }

    static View Row(AudienceService audience, AudienceQuestion question, bool onScreen, bool onLowerThird, AudienceCardLocalized l)
    {
        var room = audience.Room;
        var answered = question.State == QuestionState.Answered;
        var text = Wrapped(question.Text, answered ? Ui.Tertiary : Ui.Text, 13);
        var votes = question.Votes > 0 ? $"{(question.Votes == 1 ? l.OneUpvote : l.UpvotesFormat(question.Votes))} · " : "";
        var who = Ui.Label($"{votes}{question.Name ?? l.Anonymous} · {question.Asked.ToLocalTime():t}", 11, color: question.Votes > 0 ? Ui.Secondary : Ui.Tertiary);
        var chips = new List<View>
        {
            onScreen
                ? Ui.Chip(l.OffScreen, room.Hide, selected: true, tint: Ui.Yellow, symbol: "eye.slash")
                : Ui.Chip(l.OnScreen, () => room.ShowQuestion(question.Id), symbol: "play.rectangle.fill")
        };
        if (audience.CanShowLowerThird)
            chips.Add(Ui.Chip(l.LowerThird, () => audience.ToggleLowerThird(question, l.FromTheAudience), selected: onLowerThird, tint: Ui.Pink, symbol: "rectangle.bottomthird.inset.filled"));
        chips.Add(Ui.Chip(answered ? l.NotAnswered : l.Answered, () => room.Answer(question.Id), selected: answered, tint: Ui.Green, symbol: "checkmark"));
        chips.Add(Ui.Chip(l.Dismiss, () => room.Dismiss(question.Id), symbol: "xmark"));
        return new VerticalStackLayout { Spacing = 3, Children = { text, who, ChipRows(chips) } };
    }

    static Label Wrapped(string text, Color color, double size = 12, bool bold = false)
    {
        var label = Ui.Label(text, size, bold: bold, color: color);
        label.MaxLines = 6;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }
}
