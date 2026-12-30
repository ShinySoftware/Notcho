using Notcho.Screen;
using Notcho.Services;
using Notcho.Views;
using Shiny.AiConversation;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Assistant: the AI services set up (each with its model, its address where it takes one, and its key or its
/// GitHub sign-in), which one answers, and another added from the kinds Notcho knows; then each chip's tools, on or off,
/// and whether the ones that change things are allowed; the screen's, with what they need allowed; then what the Assistant
/// remembers, to look over and forget.
/// </summary>
sealed class AssistantPage : ChipSettingsPage
{
    readonly AssistantSettings settings;
    readonly AiClients clients;
    readonly CopilotSignIn copilot;
    readonly Secrets secrets;
    readonly IEnumerable<IAiToolSource> sources;
    readonly IAiSessionManager manager;
    readonly AssistantVoice voice;
    /// <summary>Speech to text, for the microphone the voice listens to, which is picked with the engine.</summary>
    readonly SpeechToText speech;
    /// <summary>The speakers spoken replies play through, which are picked with the microphones.</summary>
    readonly SpeechOutput speakers;
    /// <summary>Where the microphones and speakers are picked (Dictation's page, or Speech to Text's).</summary>
    readonly SpeechSettingsPlace speechPlace;
    /// <summary>The screen's tools, which have a section of their own; null on a head that can't see the screen.</summary>
    readonly ScreenTools? screen;
    /// <summary>What the screen's tools need the system to allow, asked for in their section.</summary>
    readonly IReadOnlyList<IChipPermission> screenPermissions;
    readonly AssistantPageLocalized l;
    /// <summary>The person's own instructions and saved prompts.</summary>
    readonly AssistantPromptsSections prompts;
    /// <summary>This month's use of each service, and each service's prices.</summary>
    readonly AssistantCostsSection costs;
    SettingsPageHost page = null!;

    // Kept across rebuilds (as the Hosts page keeps its form): the service being edited, the models its service listed
    // (or why it couldn't), whether they're being asked for, the memories as last read, and a forget waiting on its
    // confirmation.
    static string? editing;
    static IReadOnlyList<string>? models;
    static string? modelsError;
    static bool loadingModels;
    static IReadOnlyList<AiMemoryDocument>? memories;
    static DateTimeOffset memoriesRead;
    static bool confirmingForget;
    // The service's form: what's typed in it is saved by Save, Return or Done, never as it's typed.
    static readonly SettingsForm form = new();

    public AssistantPage(
        AssistantSettings settings,
        AiClients clients,
        CopilotSignIn copilot,
        Secrets secrets,
        IEnumerable<IAiToolSource> sources,
        IAiSessionManager manager,
        AssistantVoice voice,
        SpeechToText speech,
        SpeechOutput speakers,
        SpeechSettingsPlace speechPlace,
        ScreenSeePermission seePermission,
        ScreenControlsPermission controlsPermission,
        AssistantPageLocalized l,
        AssistantPromptsSections prompts,
        AssistantCostsSection costs)
    {
        this.costs = costs;
        this.prompts = prompts;
        this.screen = sources.OfType<ScreenTools>().FirstOrDefault(s => s.IsSupported);
        this.screenPermissions = [seePermission, controlsPermission];
        this.speakers = speakers;
        this.speech = speech;
        this.speechPlace = speechPlace;
        this.voice = voice;
        this.settings = settings;
        this.clients = clients;
        this.copilot = copilot;
        this.secrets = secrets;
        this.sources = sources;
        this.manager = manager;
        this.l = l;
    }

    public override string Id => AssistantChip.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;

    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        this.copilot.Changed += this.OnSignInChanged;
        // A rebuild is a fresh page that appears again: the memories are read when Settings comes to the page, not then
        // (reading them rebuilds the page, which would read them again, for ever).
        if (memories == null || DateTimeOffset.UtcNow - memoriesRead > MemoriesKept)
            _ = this.LoadMemoriesAsync();
    }

    public override void Disappearing()
    {
        // Not where a confirmation is put away: every rebuild disappears too.
        this.copilot.Changed -= this.OnSignInChanged;
    }

    void OnSignInChanged(object? sender, string providerId) => this.page.Dispatcher.Dispatch(this.page.RebuildPage);

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // Accessibility may have been allowed since: watch for the key now if so.
        this.voice.Follow();
        form.Begin();
        var providers = this.settings.AssistantProviders;
        if (editing != null && providers.All(p => p.Id != editing))
            CloseForm();

        sections.Add(this.ServicesSection(providers));
        sections.Add(this.AddSection());
        sections.Add(this.costs.Build(providers));
        this.prompts.Build(sections, page);
        if (this.voice.IsSupported)
            sections.Add(this.VoiceSection());
        sections.Add(this.ToolsSection());
        if (this.screen is { } screen)
            this.AddScreen(sections, screen);
        sections.Add(this.MemorySection());
    }

    // ── services ────────────────────────────────────────────────────────────────

    /// <summary>Each service: whether it answers or what it still needs, then its form when it's being edited.</summary>
    TableSection ServicesSection(IReadOnlyList<AiProvider> providers)
    {
        var section = Section(this.l.Services, this.l.ServicesFooter);
        if (providers.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoServices, IsSelectable = false, TitleColor = Ui.Secondary });
        var current = this.settings.CurrentProvider();
        foreach (var provider in providers)
        {
            section.Cells.Add(this.ServiceRow(provider, provider.Id == current?.Id));
            if (editing == provider.Id)
                this.AddForm(section, provider);
        }
        return section;
    }

    CustomCell ServiceRow(AiProvider provider, bool answering)
    {
        var problem = this.clients.Problem(provider);
        var info = AiProviderInfo.For(provider.Kind);
        var about = $"{this.KindName(info)} · {(provider.Model.Length > 0 ? provider.Model : "—")}";
        if (problem != null)
            about += "\n" + problem;

        var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (answering)
            buttons.Children.Add(Ui.Label(this.l.Answering, 12, color: Ui.Green).CenteredVertically());
        else
            buttons.Children.Add(SmallButton(this.l.Use, () => this.settings.AssistantProvider = provider.Id));
        // Done saves what's typed (as Return does) and closes the form; Revert under it puts the typing back.
        buttons.Children.Add(SmallButton(editing == provider.Id ? this.l.Done : this.l.Edit, () =>
        {
            if (editing == provider.Id)
            {
                // Closed first, so saving's one rebuild shows it closed.
                CloseForm();
                form.Save();
            }
            else
            {
                this.Change(() => OpenForm(provider.Id));
            }
        }));
        buttons.Children.Add(SmallButton(this.l.Remove, () => this.Remove(provider)));

        return new CustomCell
        {
            Title = provider.Name,
            Description = about,
            IconSource = Ui.SymbolSource(problem == null ? "sparkles" : "exclamationmark.triangle.fill", 16, problem == null ? (answering ? Ui.Green : Ui.Blue) : Ui.Orange),
            IsSelectable = false,
            CustomContent = buttons
        };
    }

    /// <summary>
    /// A service's form: its name, its model (with the service's own list to pick from), its address where the kind
    /// takes one, and its key, or the GitHub sign-in for Copilot; then Save and Revert once anything's typed.
    /// </summary>
    void AddForm(TableSection section, AiProvider provider)
    {
        var info = AiProviderInfo.For(provider.Kind);
        section.Cells.Add(form.Entry(NameField(provider), this.l.Name, provider.Name, this.KindName(info), name => this.Update(provider.Id, p => p with { Name = name.Length > 0 ? name : this.KindName(info) })));
        if (info.EndpointEditable)
        {
            var placeholder = info.Endpoint ?? (provider.Kind == AiProviderKind.AzureOpenAi ? "https://<resource>.openai.azure.com" : "https://");
            section.Cells.Add(form.Entry(AddressField(provider), this.l.Address, provider.Endpoint ?? "", placeholder, address => this.Update(provider.Id, p => p with { Endpoint = address.Length > 0 ? address : null })));
        }

        if (provider.Kind == AiProviderKind.GitHubCopilot)
            this.AddSignIn(section, provider);
        else if (info.TakesKey)
            this.AddKey(section, provider, info);

        if (this.clients.About(provider) is { } about)
            section.Cells.Add(new LabelCell { Title = about, TitleColor = Ui.Secondary, IsSelectable = false });
        // The on-device model is the system's one: no model to pick.
        if (provider.Kind != AiProviderKind.OnDevice)
        {
            section.Cells.Add(form.Entry(ModelField(provider), this.l.Model, provider.Model, info.DefaultModel.Length > 0 ? info.DefaultModel : this.l.ModelPlaceholder, model => this.Update(provider.Id, p => p with { Model = model })));
            this.AddModels(section, provider);
        }
        this.costs.AddPriceFields(section, provider, form);
        form.AddSaveRow(section, this.page.RebuildPage);
    }

    static string NameField(AiProvider provider) => provider.Id + ".name";
    static string AddressField(AiProvider provider) => provider.Id + ".address";
    static string KeyField(AiProvider provider) => provider.Id + ".key";
    static string ModelField(AiProvider provider) => provider.Id + ".model";

    /// <summary>The key: saved (with a way to remove it), or a box to paste one in, saved with the form, with where to get one.</summary>
    void AddKey(TableSection section, AiProvider provider, AiProviderInfo info)
    {
        if (!String.IsNullOrEmpty(this.secrets.AssistantKey(provider.Id)))
        {
            section.Cells.Add(new CustomCell
            {
                Title = this.l.KeySaved,
                IconSource = Ui.SymbolSource("key.fill", 16, Ui.Yellow),
                IsSelectable = false,
                CustomContent = SmallButton(this.l.Remove, () => this.Change(() => this.secrets.SetAssistantKey(provider.Id, null)))
            });
            return;
        }

        section.Cells.Add(form.Entry(KeyField(provider), this.l.Key, "", info.NeedsKey ? this.l.KeyPlaceholder : this.l.KeyOptional, key =>
        {
            this.secrets.SetAssistantKey(provider.Id, key.Length > 0 ? key : null);
            models = null;
            modelsError = null;
        }, password: true));
        if (info.KeysUrl is { } url)
            section.Cells.Add(Button(this.l.GetKey, () => _ = Launcher.Default.OpenAsync(new Uri(url))));
    }

    /// <summary>Copilot's sign-in: signed in (with Sign out), the code to type while it's waited for, or Sign in.</summary>
    void AddSignIn(TableSection section, AiProvider provider)
    {
        var state = this.copilot.State(provider.Id);
        if (state.Waiting)
        {
            section.Cells.Add(new LabelCell
            {
                Title = this.l.CodeFormat(state.Code!),
                Description = this.l.CodeHint,
                IconSource = Ui.SymbolSource("person.badge.key.fill", 16, Ui.Blue),
                IsSelectable = false
            });
            section.Cells.Add(Button(this.l.OpenGitHub, () => _ = Launcher.Default.OpenAsync(new Uri(state.Url!))));
            section.Cells.Add(Button(this.l.Cancel, () => this.copilot.Cancel(provider.Id)));
            return;
        }
        if (state.Error is { } error)
            section.Cells.Add(new LabelCell { Title = error, TitleColor = Ui.Red, IsSelectable = false, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 14, Ui.Red) });
        if (this.copilot.IsSignedIn(provider.Id))
        {
            section.Cells.Add(new CustomCell
            {
                Title = this.l.SignedIn,
                IconSource = Ui.SymbolSource("checkmark.seal.fill", 16, Ui.Green),
                IsSelectable = false,
                CustomContent = SmallButton(this.l.SignOut, () => this.copilot.SignOut(provider.Id))
            });
            return;
        }
        var signIn = Button(this.l.SignIn, () => this.copilot.Start(provider.Id));
        section.Cells.Add(signIn);
        section.Cells.Add(new LabelCell { Title = this.l.SignInHint, TitleColor = Ui.Secondary, IsSelectable = false });
    }

    /// <summary>The models the service offers, as chips to pick from once asked for; asking also checks the key.</summary>
    void AddModels(TableSection section, AiProvider provider)
    {
        if (loadingModels)
        {
            section.Cells.Add(new LabelCell { Title = this.l.LoadingModels, TitleColor = Ui.Secondary, IsSelectable = false });
            return;
        }
        if (modelsError is { } error)
            section.Cells.Add(new LabelCell { Title = error, TitleColor = Ui.Red, IsSelectable = false, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 14, Ui.Red) });
        if (models is { Count: > 0 } list)
        {
            // A model picked goes in the Model box, saved with the rest of the form.
            var picked = form.Value(ModelField(provider), provider.Model).Trim();
            var chips = list.Select(m => Chip(m, () =>
            {
                form.Set(ModelField(provider), m);
                this.page.RebuildPage();
            }, selected: m == picked, tint: Ui.Blue));
            section.Cells.Add(Captioned(this.l.Models, ChipRows(chips)));
        }
        section.Cells.Add(Button(models == null ? this.l.LoadModels : this.l.ReloadModels, () => _ = this.LoadModelsAsync(provider)));
    }

    async Task LoadModelsAsync(AiProvider provider)
    {
        loadingModels = true;
        modelsError = null;
        this.page.RebuildPage();
        try
        {
            // Asked with what's typed in the form, so a key or an address can be tried before it's saved.
            var endpoint = form.Value(AddressField(provider), provider.Endpoint ?? "").Trim();
            var typed = provider with { Endpoint = endpoint.Length > 0 ? endpoint : null };
            models = await this.clients.ModelsAsync(typed, form.Value(KeyField(provider), ""));
            if (models.Count == 0)
                modelsError = this.l.NoModels;
        }
        catch (Exception ex)
        {
            models = null;
            modelsError = this.l.ModelsFailedFormat(ex.Message);
        }
        loadingModels = false;
        this.page.Dispatcher.Dispatch(this.page.RebuildPage);
    }

    /// <summary>Adding a service: a chip for each kind, which adds it with the kind's defaults and opens its form.</summary>
    TableSection AddSection()
    {
        var section = Section(this.l.AddService, this.l.AddServiceFooter);
        // Only the kinds this computer has (the on-device model only where the system has it).
        var chips = AiProviderInfo.All.Where(this.clients.Offers).Select(info => Chip(this.KindName(info), () => this.Add(info), symbol: "plus"));
        section.Cells.Add(Captioned(this.l.Kinds, ChipRows(chips)));
        return section;
    }

    void Add(AiProviderInfo info)
    {
        var provider = new AiProvider(Guid.NewGuid().ToString("N")[..12], info.Kind, info.DefaultModel, null, this.KindName(info));
        this.settings.AssistantProviders = [.. this.settings.AssistantProviders, provider];
        if (this.settings.AssistantProviders.Count == 1)
            this.settings.AssistantProvider = provider.Id;
        OpenForm(provider.Id);
        this.page.RebuildPage();
    }

    void Remove(AiProvider provider)
    {
        if (editing == provider.Id)
        {
            form.Discard();
            CloseForm();
        }
        this.copilot.Cancel(provider.Id);
        this.secrets.SetAssistantKey(provider.Id, null);
        this.settings.AssistantProviders = this.settings.AssistantProviders.Where(p => p.Id != provider.Id).ToList();
        if (this.settings.AssistantProvider == provider.Id)
            this.settings.AssistantProvider = this.settings.AssistantProviders.FirstOrDefault()?.Id;
        this.page.RebuildPage();
    }

    /// <summary>Saves a field of a service's form.</summary>
    void Update(string id, Func<AiProvider, AiProvider> change)
        => this.settings.AssistantProviders = this.settings.AssistantProviders.Select(p => p.Id == id ? change(p) : p).ToList();

    string KindName(AiProviderInfo info) => info.Name ?? this.l.OtherService;

    // ── voice ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Talking to the Assistant: on (alongside Dictation, each on its own key), the key, and whether replies are read
    /// aloud. Heard through Notcho's speech recognizer, so the engine is Settings ▸ Speech's.
    /// </summary>
    TableSection VoiceSection()
    {
        var section = Section(this.l.Voice, this.l.VoiceFooter);
        var on = Switch(this.l.VoiceOn, "mic.fill", Ui.Purple, this.settings.AssistantVoiceOn, value =>
        {
            this.settings.AssistantVoiceOn = value;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), this.page.RebuildPage);
        });
        on.Description = this.l.VoiceOnNote;
        section.Cells.Add(on);
        if (!this.settings.AssistantVoiceOn)
            return section;

        if (!this.voice.IsTrusted)
        {
            section.Cells.Add(new LabelCell { Title = this.l.VoiceNeedsAccessTitle, Description = this.l.VoiceNeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
            section.Cells.Add(Button(this.l.AllowAccess, () =>
            {
                this.voice.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), this.page.RebuildPage);
            }));
        }
        var mac = OperatingSystem.IsMacOS();
        var current = this.voice.Binding;
        var chips = this.voice.Bindings.Select(b => Chip(b.DisplayName(mac), () =>
        {
            this.settings.AssistantVoiceKey = b.Name;
            this.page.RebuildPage();
        }, b == current, Ui.Purple));
        section.Cells.Add(Captioned(this.l.VoiceKey, ChipRows(chips)));
        section.Cells.Add(Switch(this.l.VoiceSpeaks, "speaker.wave.2.fill", Ui.Blue, this.settings.AssistantVoiceSpeaks, value => this.settings.AssistantVoiceSpeaks = value));
        // One choice for everything that listens and everything that speaks, kept with the engine: shown here, picked there.
        if (this.speech.CanPickInput)
        {
            var input = this.speech.InputFollowsDefault ? null : this.speech.Input;
            section.Cells.Add(new LabelCell { Title = this.l.VoiceMic, Description = input?.Name ?? this.l.VoiceMicDefault, IconSource = Ui.SymbolSource("mic.fill", 16, Ui.Red), IsSelectable = false });
        }
        if (this.speakers.CanPick && this.settings.AssistantVoiceSpeaks)
            section.Cells.Add(new LabelCell { Title = this.l.VoiceSpeaker, Description = this.speakers.Output?.Name ?? this.l.VoiceMicDefault, IconSource = Ui.SymbolSource("speaker.wave.2.fill", 16, Ui.Blue), IsSelectable = false });
        if (this.speech.CanPickInput || this.speakers.CanPick)
            section.Cells.Add(Button(this.l.VoiceMicChoose, () => this.page.ShowPage(this.speechPlace.PageId)));
        return section;
    }

    // ── tools ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Each chip's tools: on or off, why they can't be used here, and whether the ones that change things may; then, folded
    /// away to start with, each tool's own choice (Allowed, Ask first, Never), the ones that read apart from the ones that
    /// change things, and for the Deck's every action one by one.
    /// </summary>
    TableSection ToolsSection()
    {
        var section = Section(this.l.Tools, this.l.ToolsFooter);
        var write = this.settings.AssistantToolsWrite.ToHashSet();
        // The screen's are in a section of their own, with what they need allowed.
        var all = this.sources.Where(s => s is not ScreenTools).OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();
        if (all.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoTools, IsSelectable = false, TitleColor = Ui.Secondary });
        foreach (var source in all)
        {
            var on = this.settings.ToolsOn(source);
            var row = Switch(source.Name, source.Symbol, source.Tint, on, value => this.SetTools(source, value));
            row.Description = source.IsAvailable ? source.Description : source.Unavailable ?? source.Description;
            section.Cells.Add(row);
            if (on && source.HasWriteTools)
            {
                var changes = Switch(this.l.AllowChanges, "pencil", Ui.Orange, write.Contains(source.Id), value => this.SetWrite(source.Id, value));
                changes.Description = this.l.AllowChangesNoteFormat(source.Name);
                section.Cells.Add(changes);
            }
            if (on)
                this.AddEachTool(section, source, write.Contains(source.Id));
        }
        return section;
    }

    // Kept across rebuilds: which sources have their tools unfolded (none to start with), and what's typed in the search
    // over the Deck's actions (a filter, never a setting, so it filters as it's typed).
    static readonly HashSet<string> unfolded = new(StringComparer.Ordinal);
    static string actionSearch = "";

    /// <summary>
    /// A source's tools, each with its choice, under a row that folds them away: the ones that only read, then the ones that
    /// change things (given only with Allow changes on, which the person is told while it's off).
    /// </summary>
    void AddEachTool(TableSection section, IAiToolSource source, bool writing)
    {
        var infos = AssistantToolRules.Infos(source);
        if (infos.Count == 0)
            return;
        var open = unfolded.Contains(source.Id);
        var fold = new CustomCell
        {
            Title = this.l.EachToolFormat(infos.Count),
            Description = this.l.EachToolNote,
            IconSource = Ui.SymbolSource(open ? "chevron.down" : "chevron.right", 14, Ui.Secondary),
            IsSelectable = false,
            CustomContent = SmallButton(open ? this.l.Hide : this.l.Show, () => this.Change(() =>
            {
                if (!unfolded.Remove(source.Id))
                    unfolded.Add(source.Id);
            }))
        };
        fold.Named("assistant.tools.fold");
        section.Cells.Add(fold);
        if (!open)
            return;

        var reads = infos.Where(i => !i.Writes).ToList();
        var writes = infos.Where(i => i.Writes).ToList();
        if (reads.Count > 0 && writes.Count > 0)
            section.Cells.Add(Heading(this.l.ToolsRead, null));
        foreach (var info in reads)
            this.AddTool(section, source, info);
        if (writes.Count == 0)
            return;
        section.Cells.Add(Heading(this.l.ToolsWrite, writing ? null : this.l.ToolsWriteOff));
        foreach (var info in writes)
            this.AddTool(section, source, info);
    }

    /// <summary>A heading over a group of tools or actions, with a note under it when there's something to say.</summary>
    static LabelCell Heading(string title, string? note)
    {
        var heading = new LabelCell { Title = title.ToUpperInvariant(), TitleColor = Ui.Secondary, IsSelectable = false };
        if (note != null)
            heading.Description = note;
        return heading;
    }

    /// <summary>The three choices, in the person's words, as a choice row offers them.</summary>
    IReadOnlyList<(AiToolChoice Value, string Text)> Choices() =>
    [
        (AiToolChoice.Allowed, this.l.ChoiceAllowed),
        (AiToolChoice.AskFirst, this.l.ChoiceAskFirst),
        (AiToolChoice.Never, this.l.ChoiceNever)
    ];

    /// <summary>One tool's choice, picked in place (the pills restyle themselves); then, for one with parts, each part's.</summary>
    void AddTool(TableSection section, IAiToolSource source, AiToolInfo info)
    {
        var row = ChoiceCell(info.Title, info.Writes ? "pencil" : "magnifyingglass", info.Writes ? Ui.Orange : Ui.Blue, this.Choices(),
            this.settings.ToolChoice(info.Name, null, info.Default),
            choice => this.settings.SetToolChoice(info.Name, null, choice, info.Default));
        row.Description = info.Description;
        section.Cells.Add(row);
        if (info.Parts != null)
            this.AddParts(section, source, info);
    }

    /// <summary>
    /// Every part of a tool (each Deck action under <c>run_action</c>) under its group, with a search over them: each row
    /// made once and shown or hidden in place as the search is typed, so the box keeps the keyboard. What the person can't
    /// choose for says why: only they do it, it's another tool's, or it needs a Deck key's editor.
    /// </summary>
    void AddParts(TableSection section, IAiToolSource source, AiToolInfo info)
    {
        IReadOnlyList<AiToolPart> parts;
        try
        {
            parts = info.Parts!();
        }
        catch (Exception)
        {
            parts = [];
        }
        if (parts.Count == 0)
            return;

        var box = new Entry
        {
            AutomationId = "AssistantActionSearch",
            Text = actionSearch,
            BackgroundColor = Colors.Transparent,
            Placeholder = this.l.ActionsSearch,
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center
        };
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
                ColumnSpacing = 10,
                Padding = new Thickness(14, 8),
                Children =
                {
                    new Image { Source = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary), WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center },
                    box.At(column: 1)
                }
            }
        });

        var rows = new List<(AiToolPart Part, Action<bool> Show)>();
        var headings = new List<(string Group, Action<bool> Show)>();
        foreach (var group in parts.GroupBy(p => p.Group))
        {
            var heading = Heading(group.Key, null);
            headings.Add((group.Key, Optional(heading, true)));
            section.Cells.Add(heading);
            foreach (var part in group)
            {
                var row = this.PartRow(source, info, part);
                rows.Add((part, Optional(row, true)));
                section.Cells.Add(row);
            }
        }
        var none = new LabelCell { Title = this.l.ActionsNoneFound, TitleColor = Ui.Secondary, IsSelectable = false };
        var showNone = Optional(none, false);
        section.Cells.Add(none);

        void Filter(string text)
        {
            var query = text.Trim();
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (part, show) in rows)
            {
                var matches = query.Length == 0 || Matches(part.Title, query) || Matches(part.Group, query) || Matches(part.Id, query);
                show(matches);
                if (matches)
                    found.Add(part.Group);
            }
            foreach (var (group, show) in headings)
                show(found.Contains(group));
            showNone(found.Count == 0);
        }
        Filter(actionSearch);

        var edits = 0;
        box.TextChanged += (_, e) =>
        {
            var edit = ++edits;
            var text = e.NewTextValue ?? "";
            actionSearch = text;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
            {
                if (edit == edits)
                    Filter(text);
            });
        };
    }

    /// <summary>Whether some text has the words typed, ignoring case and accents.</summary>
    static bool Matches(string text, string query)
        => System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    /// <summary>A part's row: its choice, or, where it has none, why (only the person, another tool's choice, a key's editor).</summary>
    Shiny.Maui.Controls.Cells.CellBase PartRow(IAiToolSource source, AiToolInfo info, AiToolPart part)
    {
        if (part.IsLocked)
        {
            var why = part.Rule switch
            {
                AiToolPartRule.PersonOnly => this.l.OnlyYou,
                AiToolPartRule.OwnTool => this.l.UsesToolFormat(this.TitleOf(part.OwnTool) ?? part.OwnTool ?? ""),
                _ => this.l.OnAKey
            };
            return new LabelCell
            {
                Title = part.Title,
                Description = why,
                IconSource = Ui.SymbolSource(part.Rule == AiToolPartRule.PersonOnly ? "hand.raised.fill" : "lock.fill", 14, Ui.Secondary),
                IsSelectable = false
            };
        }
        var row = ChoiceCell(part.Title, source.Symbol, source.Tint, this.Choices(),
            this.settings.ToolChoice(info.Name, part.Id, part.Default),
            choice => this.settings.SetToolChoice(info.Name, part.Id, choice, part.Default));
        if (part.Rule == AiToolPartRule.OnlyToStop)
            row.Description = this.l.OnlyToStop;
        return row;
    }

    /// <summary>What Settings calls a tool of any source, by its name; null when no source describes it.</summary>
    string? TitleOf(string? tool)
    {
        foreach (var source in this.sources)
        {
            try
            {
                var found = source.Describe().FirstOrDefault(i => i.Name == tool);
                if (found != null)
                    return found.Title;
            }
            catch (Exception)
            {
                // A source that can't say is passed over.
            }
        }
        return null;
    }

    void SetTools(IAiToolSource source, bool on)
    {
        this.settings.SetToolsOn(source, on);
        this.page.RebuildPage();
    }

    // ── screen ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// The screen's tools: the switch (off to start with), why they can't be used now, and while they're on, what they
    /// need the system to allow (seeing the screen, and reading apps' controls to name what they point at).
    /// </summary>
    void AddScreen(IList<TableSection> sections, ScreenTools screen)
    {
        var section = Section(this.l.Screen, this.l.ScreenFooter);
        var on = this.settings.ToolsOn(screen);
        var row = Switch(this.l.ScreenOn, screen.Symbol, screen.Tint, on, value => this.SetTools(screen, value));
        row.Description = on && !screen.IsAvailable && screen.Unavailable is { } why ? why : this.l.ScreenOnNote;
        section.Cells.Add(row);
        if (on)
            this.AddEachTool(section, screen, writing: false);
        sections.Add(section);
        if (on && this.screenPermissions.Any(p => p.IsSupported))
            sections.Add(PermissionsSection(this.screenPermissions, this.l.ScreenPermissionsFooter, () => this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), this.page.RebuildPage)));
    }

    void SetWrite(string id, bool on) => this.settings.AssistantToolsWrite = on
        ? [.. this.settings.AssistantToolsWrite, id]
        : this.settings.AssistantToolsWrite.Where(x => x != id).ToList();

    // ── memory ──────────────────────────────────────────────────────────────────

    /// <summary>What the Assistant noted to remember between conversations: each to delete, or all forgotten at once.</summary>
    TableSection MemorySection()
    {
        var section = Section(this.l.Memory, this.l.MemoryFooter);
        if (memories == null)
        {
            section.Cells.Add(new LabelCell { Title = this.l.Loading, IsSelectable = false, TitleColor = Ui.Secondary });
            return section;
        }
        if (memories.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NothingRemembered, IsSelectable = false, TitleColor = Ui.Secondary });
            return section;
        }
        foreach (var memory in memories)
        {
            section.Cells.Add(new CustomCell
            {
                Title = memory.Description ?? memory.Path,
                Description = memory.Content.Length > 160 ? memory.Content[..160] + "…" : memory.Content,
                IconSource = Ui.SymbolSource("brain", 16, Ui.Purple),
                IsSelectable = false,
                CustomContent = SmallButton(this.l.Forget, () => _ = this.ForgetAsync(memory))
            });
        }
        if (!confirmingForget)
        {
            section.Cells.Add(Button(this.l.ForgetAll, () => this.Change(() => confirmingForget = true)));
            return section;
        }
        section.Cells.Add(new LabelCell { Title = this.l.ForgetAllConfirm, TitleColor = Ui.Orange, IsSelectable = false });
        section.Cells.Add(new ButtonCell
        {
            Title = this.l.ForgetAllNow,
            ButtonTextColor = Ui.Red,
            Command = new Command(() =>
            {
                confirmingForget = false;
                _ = this.ForgetAllAsync();
            })
        });
        section.Cells.Add(Button(this.l.Cancel, () => this.Change(() => confirmingForget = false)));
        return section;
    }

    /// <summary>How long the memories as read are shown before they're read again on coming back to the page.</summary>
    static readonly TimeSpan MemoriesKept = TimeSpan.FromSeconds(10);

    async Task LoadMemoriesAsync()
    {
        memoriesRead = DateTimeOffset.UtcNow;
        try
        {
            memories = await this.manager.Memory.List();
        }
        catch (Exception)
        {
            memories = [];
        }
        this.page.Dispatcher.Dispatch(this.page.RebuildPage);
    }

    async Task ForgetAsync(AiMemoryDocument memory)
    {
        await this.manager.Memory.Delete(memory.Scope, memory.ScopeKey, memory.Path);
        await this.LoadMemoriesAsync();
    }

    async Task ForgetAllAsync()
    {
        await this.manager.Memory.Clear();
        await this.LoadMemoriesAsync();
    }

    // ── plumbing ────────────────────────────────────────────────────────────────

    static void OpenForm(string id)
    {
        editing = id;
        models = null;
        modelsError = null;
        loadingModels = false;
    }

    static void CloseForm()
    {
        editing = null;
        models = null;
        modelsError = null;
        loadingModels = false;
    }

    static View SmallButton(string title, Action tapped)
    {
        var button = new Button { Text = title, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) => tapped();
        return button;
    }

    void Change(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
