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
    readonly ScreenDrivePermission drivePermission;
    readonly AssistantPageLocalized l;
    readonly ILauncher launcher;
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

    readonly Notcho.Services.Deck.IPressBindings presses;

    /// <summary>The Screen's MCP server for coding agents, and the clipboard its setup is copied to.</summary>
    readonly ScreenMcpServer? mcp;
    readonly IClipboard? clipboard;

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
        ScreenDrivePermission drivePermission,
        AssistantPageLocalized l,
        AssistantPromptsSections prompts,
        AssistantCostsSection costs,
        ILauncher launcher,
        Notcho.Services.Deck.IPressBindings presses,
        ScreenMcpServer? mcp = null,
        IClipboard? clipboard = null)
    {
        this.mcp = mcp;
        this.clipboard = clipboard;
        this.presses = presses;
        this.launcher = launcher;
        this.costs = costs;
        this.prompts = prompts;
        this.screen = sources.OfType<ScreenTools>().FirstOrDefault(s => s.IsSupported);
        this.screenPermissions = [seePermission, controlsPermission];
        this.drivePermission = drivePermission;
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
        this.AddTools(sections);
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
            section.Cells.Add(Button(this.l.GetKey, () => _ = this.launcher.OpenAsync(new Uri(url))));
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
            section.Cells.Add(Button(this.l.OpenGitHub, () => _ = this.launcher.OpenAsync(new Uri(state.Url!))));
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
        section.Cells.Add(KeysRow.Picker(this.presses, this.l.VoiceKey, AssistantVoiceDeckActions.TalkId, this.page.RebuildPage, tint: Ui.Purple));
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
    /// Each chip's tools, on or off, why they can't be used here, and whether the ones that change things may; then a
    /// section for each source that's on, listing its tools (see <see cref="AddSourceTools"/>), and the Deck's actions in a
    /// section of their own.
    /// </summary>
    void AddTools(IList<TableSection> sections)
    {
        var section = Section(this.l.Tools, this.l.ToolsFooter);
        sections.Add(section);
        var write = this.settings.AssistantToolsWrite.ToHashSet();
        // The screen's are in a section of their own, with what they need allowed.
        var all = this.sources.Where(s => s is not ScreenTools).OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList();
        if (all.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoTools, IsSelectable = false, TitleColor = Ui.Secondary });
        var notes = new Dictionary<string, Action<bool>>(StringComparer.Ordinal);
        foreach (var source in all)
        {
            var on = this.settings.ToolsOn(source);
            var row = Switch(source.Name, source.Symbol, source.Tint, on, value => this.SetTools(source, value));
            row.Description = source.IsAvailable ? source.Description : source.Unavailable ?? source.Description;
            section.Cells.Add(row);
            if (on && source.HasWriteTools)
            {
                var changes = Switch(this.l.AllowChanges, "pencil", Ui.Orange, write.Contains(source.Id), value =>
                {
                    this.SetWrite(source.Id, value);
                    if (notes.TryGetValue(source.Id, out var note))
                        note(value);
                });
                changes.Description = this.l.AllowChangesNoteFormat(source.Name);
                section.Cells.Add(changes);
            }
        }

        // What a tick and Ask first mean is said once, under the first source's tools.
        var first = true;
        foreach (var source in all.Where(this.settings.ToolsOn))
        {
            var tools = this.ToolsSection(source, source.Name, write.Contains(source.Id), notes, footer: first);
            if (tools != null)
            {
                sections.Add(tools);
                first = false;
            }
        }
        foreach (var source in all.Where(this.settings.ToolsOn))
            this.AddPartsSections(sections, source);
    }

    /// <summary>A source's tools in a section named for it, or null when it describes none.</summary>
    TableSection? ToolsSection(IAiToolSource source, string title, bool writing, Dictionary<string, Action<bool>>? notes, bool footer = true)
    {
        var infos = AssistantToolRules.Infos(source);
        if (infos.Count == 0)
            return null;
        var section = Section(title, footer ? this.l.SourceToolsFooter : null);
        this.AddSourceTools(section, source, infos, writing, notes);
        return section;
    }

    // Kept across rebuilds: whether the Deck's actions are shown (folded away to start with) and what's typed in their
    // search (a filter, never a setting, so it filters as it's typed).
    static bool actionsOpen;
    static string actionSearch = "";

    /// <summary>
    /// A source's tools as a list to tick: the ones that only read, then the ones that change things (given only with
    /// Allow changes on, which their heading says, in place, while it's off). Every tap changes its own row in place,
    /// never the page.
    /// </summary>
    void AddSourceTools(TableSection section, IAiToolSource source, IReadOnlyList<AiToolInfo> infos, bool writing, Dictionary<string, Action<bool>>? notes)
    {
        var reads = infos.Where(i => !i.Writes).ToList();
        var writes = infos.Where(i => i.Writes).ToList();
        if (reads.Count > 0 && writes.Count > 0)
            section.Cells.Add(Heading(this.l.ToolsRead, null));
        foreach (var info in reads)
            section.Cells.Add(this.ToolRow(info.Title, info.Description, info.Name, null, info.Default));
        if (writes.Count == 0)
            return;
        var heading = Heading(this.l.ToolsWrite, writing ? null : this.l.ToolsWriteOff);
        if (notes != null)
            notes[source.Id] = on => heading.Description = on ? String.Empty : this.l.ToolsWriteOff;
        section.Cells.Add(heading);
        foreach (var info in writes)
            section.Cells.Add(this.ToolRow(info.Title, info.Description, info.Name, null, info.Default));
    }

    /// <summary>A heading over a group of tools or actions, with a note under it when there's something to say.</summary>
    static LabelCell Heading(string title, string? note)
    {
        var heading = new LabelCell { Title = title.ToUpperInvariant(), TitleColor = Ui.Secondary, IsSelectable = false };
        if (note != null)
            heading.Description = note;
        return heading;
    }

    /// <summary>
    /// One tool's or action's row: its tick (may be used, or never) and, while ticked, Ask first beside it. Both restyle
    /// themselves in place. Ticked again, it asks first if it did before it was unticked, or if that's its default.
    /// </summary>
    CustomCell ToolRow(string title, string? description, string tool, string? part, AiToolChoice @default)
    {
        var cell = new CustomCell
        {
            Title = title,
            IsSelectable = false,
            CustomContent = this.ToolChoiceView(tool, part, @default)
        };
        if (!String.IsNullOrEmpty(description))
            cell.Description = description;
        cell.Named("assistant.tool");
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the tick's and the chip's clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    /// <summary>A tool's or an action's Ask first and tick, side by side, saving and restyling themselves in place.</summary>
    HorizontalStackLayout ToolChoiceView(string tool, string? part, AiToolChoice @default)
    {
        var choice = this.settings.ToolChoice(tool, part, @default);
        var asks = choice == AiToolChoice.AskFirst || (choice == AiToolChoice.Never && @default == AiToolChoice.AskFirst);
        var used = choice != AiToolChoice.Never;

        var askText = new Label { Text = this.l.ChoiceAskFirst, FontSize = 12, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.NoWrap };
        var ask = new Border
        {
            Padding = new Thickness(10, 4),
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            VerticalOptions = LayoutOptions.Center,
            Content = askText,
            AutomationId = "AssistantToolAsk"
        };
        ToolTipProperties.SetText(ask, this.l.AskFirstHint);
        var tick = new Image { WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
        var tickBox = new Border { StrokeThickness = 0, BackgroundColor = Colors.Transparent, Padding = new Thickness(4), Content = tick, AutomationId = "AssistantToolTick", VerticalOptions = LayoutOptions.Center };

        void Show()
        {
            tick.Source = Ui.SymbolSource(used ? "checkmark.circle.fill" : "circle", 20, used ? Ui.Blue : Ui.Tertiary);
            ask.IsVisible = used;
            ask.BackgroundColor = asks ? Ui.Orange : Ui.Separator;
            askText.TextColor = asks ? Ui.Text : Ui.Secondary;
        }
        void Save() => this.settings.SetToolChoice(tool, part, !used ? AiToolChoice.Never : asks ? AiToolChoice.AskFirst : AiToolChoice.Allowed, @default);

        tickBox.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() =>
            {
                used = !used;
                Breadcrumbs.Toggled(tickBox, used);
                Save();
                Show();
            })
        });
        ask.GestureRecognizers.Add(new TapGestureRecognizer
        {
            Command = new Command(() =>
            {
                asks = !asks;
                Breadcrumbs.Toggled(ask, asks);
                Save();
                Show();
            })
        });
        Show();
        return new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Children = { ask, tickBox } };
    }

    /// <summary>
    /// Every part of a source's tools (each Deck action under <c>run_action</c>) in a section of its own: a search, a row
    /// that shows or hides them all, then each under its group. Every row is made once and shown or hidden in place, as
    /// the search is typed or the row pressed, so the page never moves and the box keeps the keyboard. What the person
    /// can't choose for says why: only they do it, it's another tool's, or it needs a Deck key's editor.
    /// </summary>
    void AddPartsSections(IList<TableSection> sections, IAiToolSource source)
    {
        foreach (var info in AssistantToolRules.Infos(source).Where(i => i.Parts != null))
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
            if (parts.Count > 0)
                sections.Add(this.PartsSection(source, info, parts));
        }
    }

    TableSection PartsSection(IAiToolSource source, AiToolInfo info, IReadOnlyList<AiToolPart> parts)
    {
        var section = Section(this.l.PartsTitleFormat(info.Title), this.l.PartsFooter);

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

        var choosable = parts.Count(p => !p.IsLocked);
        var fold = new CustomCell
        {
            IsSelectable = true,
            ShowArrow = false
        };
        fold.Named("assistant.actions.fold");

        // The actions are one cell holding a list of its own, not a row each: the table puts a line under every row it
        // draws and keeps it when the row is hidden, so 60 hidden actions left a band of lines; hidden in a plain stack,
        // a row takes its room with it.
        var list = new VerticalStackLayout { Spacing = 0 };
        var rows = new List<(AiToolPart Part, View Row)>();
        var headings = new List<(string Group, View Heading)>();
        foreach (var group in parts.GroupBy(p => p.Group))
        {
            var heading = Ui.Label(group.Key.ToUpperInvariant(), 11, bold: true, color: Ui.Secondary);
            heading.Margin = new Thickness(16, 12, 16, 4);
            headings.Add((group.Key, heading));
            list.Children.Add(heading);
            foreach (var part in group)
            {
                var row = this.PartView(info, part);
                rows.Add((part, row));
                list.Children.Add(row);
            }
        }
        var none = Ui.Label(this.l.ActionsNoneFound, 13, color: Ui.Secondary);
        none.Margin = new Thickness(16, 10);
        list.Children.Add(none);
        var listCell = new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = list };
        // Its cell goes too while nothing in it shows, or it kept a row's height.
        var showList = Optional(listCell, true);
        section.Cells.Add(listCell);

        // Typed words find actions whether or not they're shown; with nothing typed, all of them while they're open.
        void Filter()
        {
            var query = actionSearch.Trim();
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (part, row) in rows)
            {
                var matches = query.Length == 0
                    ? actionsOpen
                    : Matches(part.Title, query) || Matches(part.Group, query) || Matches(part.Id, query);
                row.IsVisible = matches;
                if (matches)
                    found.Add(part.Group);
            }
            foreach (var (group, heading) in headings)
                heading.IsVisible = found.Contains(group);
            none.IsVisible = query.Length > 0 && found.Count == 0;
            showList(found.Count > 0 || none.IsVisible);
            Relayout(list);
            fold.Title = actionsOpen ? this.l.HideActions : this.l.ShowActionsFormat(choosable);
            fold.IconSource = Ui.SymbolSource(actionsOpen ? "chevron.down" : "chevron.right", 14, Ui.Secondary);
        }
        fold.Command = new Command(() =>
        {
            actionsOpen = !actionsOpen;
            Breadcrumbs.Toggled(fold, actionsOpen);
            Filter();
        });
        section.Cells.Insert(1, fold);
        fold.Title = actionsOpen ? this.l.HideActions : this.l.ShowActionsFormat(choosable);
        fold.IconSource = Ui.SymbolSource(actionsOpen ? "chevron.down" : "chevron.right", 14, Ui.Secondary);
        // Filtered once it's drawn: AppKit never realises a view that was hidden before it first showed.
        var drawn = false;
        list.HandlerChanged += (_, _) =>
        {
            if (drawn || list.Handler == null)
                return;
            drawn = true;
            list.Dispatcher.Dispatch(Filter);
        };

        var edits = 0;
        box.TextChanged += (_, e) =>
        {
            var edit = ++edits;
            actionSearch = e.NewTextValue ?? "";
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
            {
                if (edit == edits)
                    Filter();
            });
        };
        return section;
    }

    /// <summary>Whether some text has the words typed, ignoring case and accents.</summary>
    static bool Matches(string text, string query)
        => System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    /// <summary>
    /// A part's row in the list: its name, a line when there's something to say, and its tick and Ask first; or, where it
    /// has no choice, why (only the person, another tool's, a key's editor) by a lock.
    /// </summary>
    View PartView(AiToolInfo info, AiToolPart part)
    {
        string? note = part.Rule switch
        {
            AiToolPartRule.PersonOnly => this.l.OnlyYou,
            AiToolPartRule.OwnTool => this.l.UsesToolFormat(this.TitleOf(part.OwnTool) ?? part.OwnTool ?? ""),
            AiToolPartRule.OnlyToStop => this.l.OnlyToStop,
            _ when part.IsLocked => this.l.OnAKey,
            _ => null
        };
        var words = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        var title = Ui.Label(part.Title, 14, color: part.IsLocked ? Ui.Secondary : Ui.Text);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        words.Children.Add(title);
        if (note != null)
        {
            var line = Ui.Label(note, 11, color: Ui.Secondary);
            line.LineBreakMode = LineBreakMode.WordWrap;
            words.Children.Add(line);
        }
        View end = part.IsLocked
            ? new Image { Source = Ui.SymbolSource(part.Rule == AiToolPartRule.PersonOnly ? "hand.raised.fill" : "lock.fill", 14, Ui.Secondary), WidthRequest = 16, HeightRequest = 16, Margin = new Thickness(0, 0, 8, 0), VerticalOptions = LayoutOptions.Center }
            : this.ToolChoiceView(info.Name, part.Id, part.Default);
        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 10,
            Padding = new Thickness(16, 7, 10, 7),
            MinimumHeightRequest = 40,
            Children = { words, end.At(column: 1) }
        };
        row.Named("assistant.action");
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
        var acting = this.settings.AssistantToolsWrite.Contains(screen.Id);
        if (on && screen.HasWriteTools)
        {
            var changes = Switch(this.l.AllowChanges, "pencil", Ui.Orange, acting, value =>
            {
                this.SetWrite(screen.Id, value);
                this.page.RebuildPage();
            });
            changes.Description = this.l.ScreenActNote;
            section.Cells.Add(changes);
        }
        if (on && acting && screen.CanDrive)
        {
            var drive = Switch(this.l.ScreenDrive, "cursorarrow.click", Ui.Orange, this.settings.AssistantScreenDrive, value =>
            {
                this.settings.AssistantScreenDrive = value;
                // Turned on where the system hasn't allowed it yet, its own ask comes with it.
                if (value && this.drivePermission.IsSupported && !this.drivePermission.IsAuthorized)
                    _ = this.drivePermission.RequestAsync();
                this.page.RebuildPage();
            });
            drive.Description = this.l.ScreenDriveNote;
            section.Cells.Add(drive);
        }
        sections.Add(section);
        if (on && this.ToolsSection(screen, this.l.ScreenToolsTitle, writing: acting, notes: null) is { } tools)
            sections.Add(tools);
        IReadOnlyList<IChipPermission> permissions = acting && this.settings.AssistantScreenDrive && screen.CanDrive
            ? [.. this.screenPermissions, this.drivePermission]
            : this.screenPermissions;
        if (on && permissions.Any(p => p.IsSupported))
            sections.Add(PermissionsSection(permissions, this.l.ScreenPermissionsFooter, () => this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), this.page.RebuildPage)));
        if (on)
            sections.Add(this.ScreenWorkSection(screen));
        if (on)
            sections.Add(this.ScreenHiddenSection());
        if (on && this.mcp != null)
            sections.Add(this.ScreenMcpSection(this.mcp));
    }

    /// <summary>
    /// Coding agents on this computer: the switch, and while it's on where it's served, a button that copies what an
    /// agent's MCP configuration needs (with the token), and one that makes a new token, turning away the agents given the old.
    /// </summary>
    TableSection ScreenMcpSection(ScreenMcpServer mcp)
    {
        var section = Section(this.l.ScreenMcp, this.l.ScreenMcpFooter);
        section.Cells.Add(Switch(this.l.ScreenMcpOn, "chevron.left.forwardslash.chevron.right", Ui.Indigo, this.settings.AssistantScreenMcp, value =>
        {
            this.settings.AssistantScreenMcp = value;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1), this.page.RebuildPage);
        }));
        if (!this.settings.AssistantScreenMcp)
            return section;
        section.Cells.Add(new LabelCell
        {
            Title = (mcp.IsServing ? this.l.ScreenMcpServing : this.l.ScreenMcpNotServingFormat(mcp.Problem ?? "")) + " · " + ScreenMcpServer.Address,
            TitleColor = Ui.Secondary,
            IsSelectable = false
        });
        section.Cells.Add(Button(this.l.ScreenMcpCopy, () => _ = this.clipboard?.SetTextAsync(mcp.Configuration())));
        section.Cells.Add(Button(this.l.ScreenMcpRenew, () =>
        {
            mcp.RenewToken();
            _ = this.clipboard?.SetTextAsync(mcp.Configuration());
        }));
        return section;
    }

    /// <summary>
    /// How it works on the screen: the highlight's colour, and with Allow changes, how long the pill waits before a step
    /// that sends or deletes, a dry run, and the service that checks each batch.
    /// </summary>
    TableSection ScreenWorkSection(ScreenTools screen)
    {
        var acting = screen.HasWriteTools && this.settings.AssistantToolsWrite.Contains(screen.Id);
        var section = Section(this.l.ScreenWork, acting ? this.l.ScreenWorkFooter : this.l.ScreenWorkFooterGuide);
        var colours = ScreenColours.All.Select((c, i) => Chip(this.ColourName(c.Name), () =>
        {
            this.settings.AssistantScreenColour = i == 0 ? "" : c.Name;
            this.page.RebuildPage();
        }, Same(ScreenColours.Of(this.settings.AssistantScreenColour), c.Colour), c.Colour));
        section.Cells.Add(Captioned(this.l.ScreenColour, ChipRows(colours)));
        var early = Switch(this.l.ScreenEarly, "waveform", Ui.Purple, this.settings.AssistantScreenEarlyPause > 0,
            value => this.settings.AssistantScreenEarlyPause = value ? ScreenTalk.DefaultPause : 0);
        early.Description = this.l.ScreenEarlyNote;
        section.Cells.Add(early);
        if (!acting)
            return section;

        section.Cells.Add(StepperCell(this.l.ScreenCountdown, "timer", Ui.Orange, this.settings.AssistantScreenConfirmSeconds, 0, ScreenGate.LongestCountdown, 1, this.l.ScreenSeconds,
            value => this.settings.AssistantScreenConfirmSeconds = value));
        var dry = Switch(this.l.ScreenDryRun, "eye", Ui.Teal, this.settings.AssistantScreenDryRun, value => this.settings.AssistantScreenDryRun = value);
        dry.Description = this.l.ScreenDryRunNote;
        section.Cells.Add(dry);

        var services = this.settings.AssistantProviders.Where(p => p.Kind != AiProviderKind.OnDevice).ToList();
        var checker = this.settings.AssistantScreenChecker;
        var chips = new List<View> { Chip(this.l.ScreenCheckerNone, () => this.SetChecker(""), !services.Any(p => p.Id == checker)) };
        chips.AddRange(services.Select(p => Chip(p.Name, () => this.SetChecker(p.Id), p.Id == checker)));
        section.Cells.Add(Captioned(this.l.ScreenChecker, ChipRows(chips), this.l.ScreenCheckerNote));
        return section;
    }

    void SetChecker(string id)
    {
        this.settings.AssistantScreenChecker = id;
        this.page.RebuildPage();
    }

    string ColourName(string name) => name switch
    {
        "blue" => this.l.ColourBlue,
        "teal" => this.l.ColourTeal,
        "green" => this.l.ColourGreen,
        "pink" => this.l.ColourPink,
        "indigo" => this.l.ColourIndigo,
        _ => this.l.ColourPurple
    };

    const string HiddenAppField = "screen.hidden";

    /// <summary>
    /// The apps kept from it on this computer: each a chip that takes it off the list, and a box to add one by the name
    /// it's shown with, kept by the form's Save.
    /// </summary>
    TableSection ScreenHiddenSection()
    {
        var section = Section(this.l.ScreenHidden, this.l.ScreenHiddenFooter);
        var hidden = this.settings.AssistantScreenHiddenApps;
        if (hidden.Count > 0)
        {
            var chips = hidden.Select(app => Chip(app, () =>
            {
                this.settings.AssistantScreenHiddenApps = hidden.Where(a => a != app).ToList();
                this.page.RebuildPage();
            }, selected: true, symbol: "xmark"));
            section.Cells.Add(Captioned(this.l.ScreenHiddenList, ChipRows(chips)));
        }
        section.Cells.Add(form.Entry(HiddenAppField, this.l.ScreenHiddenAdd, "", this.l.ScreenHiddenPlaceholder, app =>
        {
            if (app.Trim().Length > 0)
                this.settings.AssistantScreenHiddenApps = [.. this.settings.AssistantScreenHiddenApps, app.Trim()];
            form.Set(HiddenAppField, "");
        }));
        form.AddSaveRow(section, this.page.RebuildPage);
        return section;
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
