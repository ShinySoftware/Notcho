using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Shiny.AiConversation;
using Shiny.Maui.Controls.Agents;

namespace Notcho.Views;

/// <summary>
/// The Assistant tab: the conversations, newest first, with a button for a new one; opening one shows it in an
/// AgentView (Shiny's chat over AG-UI, where replies stream, tool calls show as cards and the model can draw A2UI
/// surfaces), with the way back to the list. Along the top, which AI service answers, chosen among those set up in
/// Settings ▸ Assistant; without one, the tab says to set one up there. In a conversation, a paperclip opens where files
/// come from (<see cref="AssistantAttachPanel"/>), and the files waiting to go with the next message show above it
/// (<see cref="AssistantWaitingStrip"/>); a message's files show in its bubble (<see cref="AssistantUserBubble"/>).
/// </summary>
/// <remarks>
/// The open conversation is the service's (<see cref="AssistantService.Runner"/>), so a view built again shows it where it
/// was, a reply still streaming included. Built again only when the conversation opens or closes or the list changes.
/// </remarks>
sealed class AssistantTab : VerticalStackLayout
{
    const double RowHeight = 40;
    /// <summary>Rows shown before the list scrolls.</summary>
    const int RowsShown = 7;
    /// <summary>The conversation's height: room for a few exchanges and a surface the model draws.</summary>
    const double ConversationHeight = 440;
    /// <summary>How much taller a conversation gets when the panel has the room: there's always more of one to show.</summary>
    const double ConversationGrows = 400;

    readonly AssistantService assistant;
    readonly AssistantSettings settings;
    readonly AiClients clients;
    readonly AssistantVoice voice;
    readonly ChipTabHost host;
    readonly AssistantTabLocalized l;
    readonly AssistantAttachments attachments;
    readonly AssistantAttachPanel? attachPanel;
    readonly ILogger logger;
    readonly IClipboard clipboard;
    readonly AssistantSearchEntry searchEntry;
    /// <summary>Asks before a tool set to Ask first runs, drawn in the conversation as a card.</summary>
    readonly AssistantApprovals approvals;

    public AssistantTab(
        AssistantService assistant,
        AssistantSettings settings,
        AiClients clients,
        AssistantVoice voice,
        AssistantAttachments attachments,
        FileTrayService tray,
        CaptureShelf shelf,
        PhotoRequests photos,
        IEnumerable<IPhotoSource> photoSources,
        IFileDialogs dialogs,
        ChipTabHost host,
        AssistantTabLocalized l,
        ILogger<AssistantTab> logger,
        AssistantSearchEntry searchEntry,
        AssistantApprovals approvals,
        IClipboard clipboard)
    {
        this.approvals = approvals;
        this.clipboard = clipboard;
        this.logger = logger;
        this.searchEntry = searchEntry;
        this.attachments = attachments;
        this.voice = voice;
        this.assistant = assistant;
        this.settings = settings;
        this.clients = clients;
        this.host = host;
        this.l = l;
        this.Spacing = 8;

        var providers = settings.AssistantProviders;
        if (providers.Count == 0)
        {
            this.Children.Add(this.SetUp());
            return;
        }
        if (assistant.Runner != null)
        {
            // A photo is taken wherever one can be (a selfie on the Mirror's tab, a phone on the Deck's Scan page), which
            // hands it back here (PhotoRequests); each source is offered by its own name, while it's there.
            void Ask(IPhotoSource source)
            {
                photos.Ask(new PhotoRequest(l.ForAssistant, AssistantChip.TabId, path => _ = attachments.AddAsync([path])));
                if (source.TabId is { } tab)
                    host.OpenTab(tab);
            }
            this.attachPanel = new AssistantAttachPanel(attachments, tray, shelf, dialogs, photoSources.ToList(), Ask, l);
        }
        this.Children.Add(this.Header(providers));
        if (settings.AssistantVoiceOn && voice.IsSupported)
            this.Children.Add(this.Heard());
        if (assistant.Runner is { } runner)
            this.Children.Add(this.Conversation(runner));
        else
            this.Children.Add(this.List());
    }

    /// <summary>No service yet: what the tab is for, and the way to Settings.</summary>
    View SetUp()
    {
        var words = Ui.Label(this.l.SetUpHint, 12, color: Ui.Secondary);
        words.LineBreakMode = LineBreakMode.WordWrap;
        words.MaxLines = 4;
        // A width to wrap at: in a stack it's measured unbounded and runs on in one line. Inside the card's padding.
        words.WidthRequest = Ui.ContentWidth - 28;
        var button = Ui.Chip(this.l.SetUp, () => this.host.OpenSettings(), selected: true, tint: Ui.Blue, symbol: "gearshape.fill", id: "Assistant set up");
        button.HorizontalOptions = LayoutOptions.Start;
        return Ui.Card(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { Ui.Caption(this.l.Assistant), words, button }
        }, new Thickness(14, 12));
    }

    /// <summary>
    /// Back (in a conversation) and its title, or the list's caption; the service answering, a chip for each when there
    /// are several; a new conversation; Settings.
    /// </summary>
    View Header(IReadOnlyList<AiProvider> providers)
    {
        var grid = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)]
        };
        if (this.assistant.OpenSession is { } session)
        {
            var back = Ui.SymbolButton("chevron.left", () => _ = this.assistant.CloseAsync(), 13, Ui.Secondary, this.l.Back, Ui.Raised, new Thickness(7, 5), id: "Assistant back");
            back.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(back.At(column: 0));
            var title = Ui.Label(this.TitleOf(session.Title), 13, bold: true);
            title.MaxLines = 1;
            title.LineBreakMode = LineBreakMode.TailTruncation;
            title.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(title.At(column: 1));
        }
        else
        {
            var caption = Ui.Caption(this.l.Conversations);
            caption.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(caption.At(column: 0));
        }

        grid.Children.Add(this.Providers(providers).At(column: 2));
        if (this.attachPanel is { } panel)
        {
            var attach = Ui.SymbolButton("paperclip", panel.Toggle, 13, Ui.Secondary, this.l.Attach, Ui.Raised, new Thickness(7, 5), id: "Assistant attach");
            attach.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(attach.At(column: 3));
        }
        var add = Ui.SymbolButton("square.and.pencil", () => _ = this.assistant.StartAsync(), 13, Ui.Blue, this.l.NewConversation, Ui.Raised, new Thickness(7, 5), id: "Assistant new");
        add.VerticalOptions = LayoutOptions.Center;
        grid.Children.Add(add.At(column: 4));
        if (this.settings.AssistantVoiceOn && this.voice.IsSupported)
            grid.Children.Add(this.Microphone().At(column: 5));
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        gear.VerticalOptions = LayoutOptions.Center;
        grid.Children.Add(gear.At(column: 6));
        return grid;
    }

    /// <summary>
    /// Talking, as the key does: purple while it listens, orange while it works the answer out or reads it. Coloured in
    /// place as the voice changes, never by building the tab again (the conversation would lose what's typed).
    /// </summary>
    View Microphone()
    {
        var icon = Ui.Symbol("mic.fill", 13, this.MicrophoneColour());
        var button = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(8, 5),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            VerticalOptions = LayoutOptions.Center,
            AutomationId = "Assistant talk",
            Content = icon
        };
        SemanticProperties.SetDescription(button, this.l.Talk);
        ToolTipProperties.SetText(button, this.l.Talk);
        EventHandler changed = (_, _) => icon.Source = Ui.SymbolSource("mic.fill", 13, this.MicrophoneColour());
        button.Loaded += (_, _) => this.voice.Changed += changed;
        button.Unloaded += (_, _) => this.voice.Changed -= changed;
        return button.Pressable(() => _ = this.voice.TalkAsync());
    }

    Color MicrophoneColour() => this.voice.State switch
    {
        Shiny.AiConversation.Voice.VoiceState.Listening or Shiny.AiConversation.Voice.VoiceState.FollowUp => Ui.Purple,
        Shiny.AiConversation.Voice.VoiceState.Thinking or Shiny.AiConversation.Voice.VoiceState.Speaking => Ui.Orange,
        _ => Ui.Secondary
    };

    /// <summary>What's being heard while talking, under the header; empty (and no height) otherwise. Changed in place.</summary>
    View Heard()
    {
        var label = Ui.Label(this.voice.Heard, 11, color: Ui.Purple);
        label.MaxLines = 2;
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.IsVisible = this.voice.Heard.Length > 0;
        EventHandler changed = (_, _) =>
        {
            label.Text = this.voice.Heard;
            label.IsVisible = this.voice.Heard.Length > 0;
        };
        label.Loaded += (_, _) => this.voice.Changed += changed;
        label.Unloaded += (_, _) => this.voice.Changed -= changed;
        return label;
    }

    /// <summary>The service answering: a chip each to choose among them, or its name alone when it's the only one.</summary>
    View Providers(IReadOnlyList<AiProvider> providers)
    {
        var current = this.settings.CurrentProvider();
        var row = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (providers.Count == 1)
        {
            row.Children.Add(Ui.Label(providers[0].Name, 11, color: Ui.Secondary).CenteredVertically());
            return row;
        }
        foreach (var provider in providers)
        {
            var problem = this.clients.Problem(provider);
            row.Children.Add(Ui.Chip(
                provider.Name,
                () => this.settings.AssistantProvider = provider.Id,
                selected: provider.Id == current?.Id,
                tint: problem == null ? Ui.Blue : Ui.Orange,
                id: $"Assistant provider {provider.Id}"));
        }
        return row;
    }

    /// <summary>
    /// The open conversation, drawn by the AgentView over the shared runner, the person's messages with their files; above
    /// it, where files come from (while open) and the files waiting. The conversation is shorter while either shows, so
    /// the tab keeps its height.
    /// </summary>
    View Conversation(Shiny.Controls.AgentUI.AgentRunner runner)
    {
        var view = new AgentView
        {
            // Before the runner, so a card already waiting (the tab built again mid-turn) is drawn as one: a tool set to Ask
            // first waits on it for the person's Allow or Don't.
            ActivityTemplates = new AgentTemplateDictionary
            {
                [AssistantApprovals.ActivityType] = new DataTemplate(() => new AssistantApprovalCard(this.approvals, this.l))
            },
            Runner = runner,
            HeightRequest = ConversationHeight,
            PlaceholderText = this.l.Placeholder,
            UserMessageTemplate = new DataTemplate(() => new AssistantUserBubble(this.attachments)),
            AutomationId = "Assistant conversation"
        };
        var strip = new AssistantWaitingStrip(this.attachments, this.l);
        // The saved prompts, offered over the box while a slash and a name are typed in it.
        var prompts = new AssistantPromptPicker(this.settings, this.clipboard, this.logger, this.l.Prompts);
        var grown = 0d;
        void Fit()
        {
            var waiting = this.attachments.Waiting.Count > 0;
            view.PlaceholderText = waiting ? this.l.PlaceholderWithFiles : this.l.Placeholder;
            var taken = (strip.IsVisible ? 56 : 0) + (this.attachPanel?.IsVisible == true ? 190 : 0) + (prompts.IsVisible ? 30 : 0);
            view.HeightRequest = ConversationHeight + grown - taken;
        }
        Fit();
        GrowingList.Attach(this, () => ConversationGrows, extra =>
        {
            grown = extra;
            Fit();
            return extra;
        });
        EventHandler changed = (_, _) => Fit();
        prompts.ShownChanged += changed;
        PropertyChangedEventHandler panelShown = (_, e) =>
        {
            if (e.PropertyName == nameof(IsVisible))
                Fit();
        };
        view.Loaded += (_, _) =>
        {
            this.attachments.Changed += changed;
            if (this.attachPanel != null)
                this.attachPanel.PropertyChanged += panelShown;
        };
        view.Unloaded += (_, _) =>
        {
            this.attachments.Changed -= changed;
            if (this.attachPanel != null)
                this.attachPanel.PropertyChanged -= panelShown;
        };
        // The notch's window never takes the keyboard on its own (so it doesn't take it from the app in front): the
        // conversation asks for it while it shows, as Post's and Translation's boxes do, and lets it go when it's gone or
        // another app is clicked. While its box has the keyboard the notch stays open.
        view.Loaded += (_, _) =>
        {
            Ui.Platform.AllowTyping(view, true, () =>
            {
                view.Unfocus();
                this.assistant.SetTyping(false);
            });
            foreach (var box in view.GetVisualTreeDescendants().OfType<InputView>())
            {
                box.Focused += (_, _) => this.assistant.SetTyping(true);
                box.Unfocused += (_, _) => this.assistant.SetTyping(false);
            }
            // The AgentView's own message box, by the id it gives it.
            var composer = view.GetVisualTreeDescendants().OfType<Editor>().FirstOrDefault(e => e.AutomationId == "AgentViewComposer");
            if (composer != null)
                prompts.Follow(composer);
        };
        view.Unloaded += (_, _) =>
        {
            Ui.Platform.AllowTyping(view, false);
            this.assistant.SetTyping(false);
            prompts.Leave();
        };
        var stack = new VerticalStackLayout { Spacing = 6 };
        if (this.settings.CurrentProvider() is { } provider && this.clients.Problem(provider) is { } problem)
            stack.Children.Add(this.Note(problem, Ui.Orange));
        if (this.attachPanel != null)
            stack.Children.Add(this.attachPanel);
        stack.Children.Add(strip);
        stack.Children.Add(prompts);
        stack.Children.Add(view);
        return stack;
    }

    /// <summary>The search over the conversations, then what it found, or the conversations themselves.</summary>
    View List()
    {
        if (this.assistant.Error is { } error)
            return this.Note(error, Ui.Red);
        var sessions = this.assistant.Sessions;
        var found = this.assistant.Found;
        if (sessions.Count == 0 && found == null)
            return this.Note(this.assistant.Loading ? this.l.Loading : this.l.NoConversations, Ui.Tertiary);
        var stack = new VerticalStackLayout { Spacing = 6 };
        stack.Children.Add(this.SearchRow());
        stack.Children.Add(found != null ? this.Results(found) : this.Conversations(sessions));
        return stack;
    }

    /// <summary>
    /// The search: a box typed in on the tab where the panel can be, else a row that opens the quick entry popup with it;
    /// with a search shown, a cross to put the list back.
    /// </summary>
    View SearchRow()
    {
        var grid = new Grid { ColumnSpacing = 6, ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
        if (Ui.Platform.CanTypeInPanel)
        {
            grid.Children.Add(new AssistantSearchBox(this.assistant, this.l.SearchPlaceholder) { HeightRequest = 28 }.At(column: 0));
        }
        else
        {
            var typed = this.assistant.SearchText;
            var words = Ui.Label(typed.Length > 0 ? typed : this.l.SearchPlaceholder, 12, color: typed.Length > 0 ? Ui.Text : Ui.Tertiary);
            words.MaxLines = 1;
            words.LineBreakMode = LineBreakMode.TailTruncation;
            var row = new Border
            {
                StrokeThickness = 0,
                BackgroundColor = Ui.Raised,
                Padding = new Thickness(8, 6),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                Content = new HorizontalStackLayout { Spacing = 6, Children = { Ui.Symbol("magnifyingglass", 12, Ui.Secondary).CenteredVertically(), words.CenteredVertically() } }
            };
            row.Named("assistant.search");
            SemanticProperties.SetDescription(row, this.l.SearchPlaceholder);
            grid.Children.Add(row.Pressable(this.searchEntry.Show).At(column: 0));
        }
        if (this.assistant.SearchText.Length > 0)
        {
            var clear = Ui.SymbolButton("xmark.circle.fill", this.assistant.ClearSearch, 13, Ui.Secondary, this.l.ClearSearch, id: "Assistant clear search");
            clear.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(clear.At(column: 1));
        }
        return grid;
    }

    /// <summary>What a search found: each conversation with the words that matched in it, a tap opening it.</summary>
    View Results(IReadOnlyList<AssistantSearchHit> found)
    {
        if (found.Count == 0)
            return this.Note(this.l.NothingFound, Ui.Tertiary);
        var list = new VerticalStackLayout { Spacing = 0 };
        foreach (var hit in found)
            list.Children.Add(this.Result(hit));
        var scroller = GrowingList.Attach(this, list, Math.Min(found.Count, RowsShown) * ResultHeight);
        return Ui.Card(scroller, new Thickness(12, 4, 8, 4));
    }

    const double ResultHeight = 52;

    View Result(AssistantSearchHit hit)
    {
        var icon = Ui.Symbol("bubble.left.and.bubble.right", 14, Ui.Blue);
        icon.VerticalOptions = LayoutOptions.Center;
        var title = Ui.Label(this.TitleOf(hit.Title), 12);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var words = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title } };
        if (hit.Snippet is { Length: > 0 } snippet)
        {
            var said = Ui.Label(snippet.ReplaceLineEndings(" "), 11, color: Ui.Secondary);
            said.MaxLines = 1;
            said.LineBreakMode = LineBreakMode.TailTruncation;
            words.Children.Add(said);
        }
        var when = Ui.Label(hit.When.ToLocalTime().ToString("g"), 10, color: Ui.Tertiary);
        when.MaxLines = 1;
        words.Children.Add(when);
        var row = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = ResultHeight,
            AutomationId = $"Assistant found {hit.SessionId}",
            Content = new Grid
            {
                ColumnSpacing = 8,
                // Clear of the scroll bar.
                Padding = new Thickness(0, 0, 10, 0),
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star)],
                Children = { icon.At(column: 0), words.At(column: 1) }
            }
        };
        SemanticProperties.SetDescription(row, this.TitleOf(hit.Title));
        return row.Pressable(() => _ = this.assistant.OpenFoundAsync(hit.SessionId));
    }

    /// <summary>The conversations, newest first: a tap opens one, its bin deletes it.</summary>
    View Conversations(IReadOnlyList<AiSessionDocument> sessions)
    {
        var list = new VerticalStackLayout { Spacing = 0 };
        foreach (var session in sessions)
            list.Children.Add(this.Row(session));
        var scroller = GrowingList.Attach(this, list, Math.Min(sessions.Count, RowsShown) * RowHeight);
        return Ui.Card(scroller, new Thickness(12, 4, 8, 4));
    }

    View Row(AiSessionDocument session)
    {
        var icon = Ui.Symbol("bubble.left.and.bubble.right", 14, Ui.Blue);
        icon.VerticalOptions = LayoutOptions.Center;
        var title = Ui.Label(this.TitleOf(session.Title), 12);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        // When, how many messages, and the tokens it took each way as its services reported them (none for a conversation from
        // before they were counted).
        var when = this.l.WhenFormat(session.LastActivity.ToLocalTime().ToString("g"), session.MessageCount);
        var usage = session.Usage;
        if (usage.InputTokens + usage.OutputTokens > 0)
            when += " · " + this.l.TokensFormat(AssistantCosts.Tokens(usage.InputTokens), AssistantCosts.Tokens(usage.OutputTokens));
        var detail = Ui.Label(when, 10, color: Ui.Tertiary);
        detail.MaxLines = 1;
        var words = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, detail } };
        var delete = Ui.SymbolButton("trash", () => _ = this.assistant.DeleteAsync(session.SessionId), 12, Ui.Secondary, this.l.Delete, id: $"Assistant delete {session.SessionId}");
        delete.VerticalOptions = LayoutOptions.Center;

        var row = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = RowHeight,
            AutomationId = $"Assistant {session.SessionId}",
            Content = new Grid
            {
                ColumnSpacing = 8,
                // Clear of the scroll bar.
                Padding = new Thickness(0, 0, 10, 0),
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { icon.At(column: 0), words.At(column: 1), delete.At(column: 2) }
            }
        };
        SemanticProperties.SetDescription(row, this.TitleOf(session.Title));
        return row.Pressable(() => _ = this.assistant.OpenAsync(session.SessionId));
    }

    string TitleOf(string? title) => String.IsNullOrWhiteSpace(title) ? this.l.Untitled : title;

    View Note(string words, Color color)
    {
        var label = Ui.Label(words, 11, color: color);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 4;
        label.WidthRequest = Ui.ContentWidth;
        label.Padding = new Thickness(0, 4);
        return label;
    }
}
