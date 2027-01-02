namespace Notcho.Services;

/// <summary>
/// The Assistant's settings: the AI services set up and which one answers, which chips' tools it's given and which of
/// those may change things. Synced with the rest, keys included (they're secrets: <see cref="AssistantSecrets"/>), so
/// each computer talks to the same services.
/// </summary>
public sealed class AssistantSettings : ChipSettings
{
    /// <summary>
    /// Backed up but never synced: the conversation this computer has open, and the screen's dry run, the apps kept from
    /// it and whether it may use the mouse and keyboard, which are this computer's (its apps' names are its own system's,
    /// and driving one computer is never a choice made on another).
    /// </summary>
    static readonly HashSet<string> NotSynced = [nameof(AssistantOpenSession), nameof(AssistantScreenDryRun), nameof(AssistantScreenHiddenApps), nameof(AssistantScreenDrive), nameof(AssistantScreenMcp)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The services set up, in the order they were added (see <see cref="AiProvider.Format"/>).</summary>
    public IReadOnlyList<AiProvider> AssistantProviders
    {
        get => (this.List(nameof(this.AssistantProviders)) ?? [])
            .Select(AiProvider.Parse)
            .OfType<AiProvider>()
            .DistinctBy(p => p.Id)
            .ToList();
        set => this.Set(nameof(this.AssistantProviders), value.DistinctBy(p => p.Id).Select(p => p.Format()).ToArray());
    }

    /// <summary>The id of the service that answers; the first one set up when it's unset or gone.</summary>
    public string? AssistantProvider
    {
        get => this.Text(nameof(this.AssistantProvider));
        set => this.Set(nameof(this.AssistantProvider), value ?? "");
    }

    /// <summary>The ids of the tool sources turned off (see <see cref="IAiToolSource"/>): a new chip's tools start on, unless it says otherwise.</summary>
    public IReadOnlyList<string> AssistantToolsOff
    {
        get => this.List(nameof(this.AssistantToolsOff)) ?? [];
        set => this.Set(nameof(this.AssistantToolsOff), value.Distinct().ToArray());
    }

    /// <summary>
    /// The ids of the tool sources that start off (<see cref="IAiToolSource.OnByDefault"/> false, as the screen's does)
    /// and were switched on.
    /// </summary>
    public IReadOnlyList<string> AssistantToolsOn
    {
        get => this.List(nameof(this.AssistantToolsOn)) ?? [];
        set => this.Set(nameof(this.AssistantToolsOn), value.Distinct().ToArray());
    }

    /// <summary>The ids of the tool sources whose writing tools are given too: none until the person allows it.</summary>
    public IReadOnlyList<string> AssistantToolsWrite
    {
        get => this.List(nameof(this.AssistantToolsWrite)) ?? [];
        set => this.Set(nameof(this.AssistantToolsWrite), value.Distinct().ToArray());
    }

    /// <summary>
    /// The person's choice for each tool, and each part of a tool (a Deck action under <c>run_action</c>), that isn't
    /// its default (see <see cref="AssistantToolRules.Line"/>: <c>name|choice</c>, a part as <c>tool/part|choice</c>).
    /// Synced with the source switches. The switches stay the masters: a choice counts only while its source is given.
    /// </summary>
    public IReadOnlyList<string> AssistantToolChoices
    {
        get => this.List(nameof(this.AssistantToolChoices)) ?? [];
        set => this.Set(nameof(this.AssistantToolChoices), value.ToArray());
    }

    /// <summary>
    /// Talking to the Assistant: a key held anywhere opens the notch on it and listens. Off unless turned on. It can be on
    /// with Dictation, each on its own key; the key pressed last has the microphone (see <see cref="VoiceInputs"/>).
    /// </summary>
    public bool AssistantVoiceOn
    {
        get => this.Bool(nameof(this.AssistantVoiceOn), false);
        set => this.Set(nameof(this.AssistantVoiceOn), value);
    }

    /// <summary>The key pressed to talk, by <c>KeyBinding</c> name; empty for the platform's default.</summary>
    public string AssistantVoiceKey
    {
        get => this.Text(nameof(this.AssistantVoiceKey)) ?? "";
        set => this.Set(nameof(this.AssistantVoiceKey), value);
    }

    /// <summary>Replies to what was said are read aloud as they come. On unless turned off.</summary>
    public bool AssistantVoiceSpeaks
    {
        get => this.Bool(nameof(this.AssistantVoiceSpeaks), true);
        set => this.Set(nameof(this.AssistantVoiceSpeaks), value);
    }

    /// <summary>
    /// The person's own instructions, as many lines as they like, given to every turn after the Assistant's own (see
    /// <see cref="AssistantPromptRules.InstructionsPrompt"/>). Synced: they're the person's, not this computer's.
    /// </summary>
    public string AssistantInstructions
    {
        get => this.Text(nameof(this.AssistantInstructions)) ?? "";
        set => this.Set(nameof(this.AssistantInstructions), value);
    }

    /// <summary>The prompts saved to type after a slash, in the order they were added (see <see cref="AssistantPrompt.Format"/>).</summary>
    public IReadOnlyList<AssistantPrompt> AssistantPrompts
    {
        get => (this.List(nameof(this.AssistantPrompts)) ?? [])
            .Select(AssistantPrompt.Parse)
            .OfType<AssistantPrompt>()
            .DistinctBy(p => p.Id)
            .ToList();
        set => this.Set(nameof(this.AssistantPrompts), value.DistinctBy(p => p.Id).Select(p => p.Format()).ToArray());
    }

    /// <summary>
    /// Each service's price per million tokens in and out, as the person typed it (<c>id|in|out</c>, see
    /// <see cref="AssistantCosts.PriceOf"/>), for the month's estimate. Synced, as the services are; what was used isn't.
    /// </summary>
    public IReadOnlyList<string> AssistantPrices
    {
        get => this.List(nameof(this.AssistantPrices)) ?? [];
        set => this.Set(nameof(this.AssistantPrices), value.ToArray());
    }

    /// <summary>The conversation the tab has open, by its session id; null for the list of conversations.</summary>
    public string? AssistantOpenSession
    {
        get => NullIfEmpty(this.Text(nameof(this.AssistantOpenSession)) ?? "");
        set => this.Set(nameof(this.AssistantOpenSession), value ?? "", notify: false);
    }

    /// <summary>
    /// How many seconds the screen's pill counts down before a step that sends, deletes, pays or changes the system is
    /// taken (Cancel stops it, Now takes it at once); 0 waits for Now. From 0 to <see cref="Screen.ScreenGate.LongestCountdown"/>.
    /// </summary>
    public double AssistantScreenConfirmSeconds
    {
        get => Math.Clamp(this.Double(nameof(this.AssistantScreenConfirmSeconds), Screen.ScreenGate.DefaultCountdown), 0, Screen.ScreenGate.LongestCountdown);
        set => this.Set(nameof(this.AssistantScreenConfirmSeconds), Math.Clamp(value, 0, Screen.ScreenGate.LongestCountdown));
    }

    /// <summary>
    /// The screen's steps are shown where they'd act and nothing is done: for trying a request out. This computer's only.
    /// </summary>
    public bool AssistantScreenDryRun
    {
        get => this.Bool(nameof(this.AssistantScreenDryRun), false);
        set => this.Set(nameof(this.AssistantScreenDryRun), value);
    }

    /// <summary>
    /// The screen's steps may use the real mouse and keyboard (Drive): clicks and drags at places, keys and shortcuts,
    /// typing. Only while Screen is on with Allow changes. Off to start with; this computer's only.
    /// </summary>
    public bool AssistantScreenDrive
    {
        get => this.Bool(nameof(this.AssistantScreenDrive), false);
        set => this.Set(nameof(this.AssistantScreenDrive), value);
    }

    /// <summary>
    /// Coding agents on this computer may use the Screen's tools over MCP (<c>ScreenMcpServer</c>, on loopback with this
    /// computer's token), under the same rules as the Assistant. Off to start with; this computer's only.
    /// </summary>
    public bool AssistantScreenMcp
    {
        get => this.Bool(nameof(this.AssistantScreenMcp), false);
        set => this.Set(nameof(this.AssistantScreenMcp), value);
    }

    /// <summary>
    /// How long a spoken request has to stand still before a screen turn starts on it, in milliseconds (600 to start
    /// with, 0 for when the recognizer says the phrase is over): what's said after goes to the running turn as a change
    /// of course (<see cref="Screen.ScreenTalk"/>). Only while Screen is on and can look.
    /// </summary>
    public double AssistantScreenEarlyPause
    {
        get => Math.Clamp(this.Double(nameof(this.AssistantScreenEarlyPause), Screen.ScreenTalk.DefaultPause), 0, Screen.ScreenTalk.LongestPause);
        set => this.Set(nameof(this.AssistantScreenEarlyPause), Math.Clamp(value, 0, Screen.ScreenTalk.LongestPause));
    }

    /// <summary>
    /// Apps the Assistant never sees or uses, by the name the system shows them with: their windows are left out of its
    /// pictures of the screen and their controls never read. This computer's only.
    /// </summary>
    public IReadOnlyList<string> AssistantScreenHiddenApps
    {
        get => this.List(nameof(this.AssistantScreenHiddenApps)) ?? [];
        set => this.Set(nameof(this.AssistantScreenHiddenApps), value.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>
    /// The service (by its id among <see cref="AssistantProviders"/>) that checks each batch of screen steps did what was
    /// meant, a quicker one than the service answering; empty for none, when the answering service looks again itself.
    /// </summary>
    public string AssistantScreenChecker
    {
        get => this.Text(nameof(this.AssistantScreenChecker)) ?? "";
        set => this.Set(nameof(this.AssistantScreenChecker), value);
    }

    /// <summary>The highlight's colour, as one of <see cref="Screen.ScreenColours.All"/>' names; empty for the Assistant's purple.</summary>
    public string AssistantScreenColour
    {
        get => this.Text(nameof(this.AssistantScreenColour)) ?? "";
        set => this.Set(nameof(this.AssistantScreenColour), value);
    }

    /// <summary>
    /// Whether a source's tools are switched on: one that starts on until it's switched off, one that starts off
    /// (<see cref="IAiToolSource.OnByDefault"/> false) once it's switched on.
    /// </summary>
    /// <remarks>A method, not a property: every public property of a chip's settings is read as a setting of its own.</remarks>
    public bool ToolsOn(IAiToolSource source) => source.OnByDefault
        ? !this.AssistantToolsOff.Contains(source.Id)
        : this.AssistantToolsOn.Contains(source.Id);

    /// <summary>Switches a source's tools on or off, in whichever list its starting state keeps.</summary>
    public void SetToolsOn(IAiToolSource source, bool on)
    {
        if (source.OnByDefault)
            this.AssistantToolsOff = on ? this.AssistantToolsOff.Where(x => x != source.Id).ToList() : [.. this.AssistantToolsOff, source.Id];
        else
            this.AssistantToolsOn = on ? [.. this.AssistantToolsOn, source.Id] : this.AssistantToolsOn.Where(x => x != source.Id).ToList();
    }

    /// <summary>The choice for a tool, or one of its parts, or <paramref name="fallback"/> (its default) when none was made.</summary>
    /// <remarks>A method, not a property: every public property of a chip's settings is read as a setting of its own.</remarks>
    public AiToolChoice ToolChoice(string tool, string? part, AiToolChoice fallback)
        => AssistantToolRules.Read(this.AssistantToolChoices).TryGetValue(AssistantToolRules.Key(tool, part), out var choice) ? choice : fallback;

    /// <summary>Keeps a tool's (or a part's) choice; one that's its default isn't kept, so a later default reaches it.</summary>
    public void SetToolChoice(string tool, string? part, AiToolChoice choice, AiToolChoice fallback)
        => this.AssistantToolChoices = AssistantToolRules.With(this.AssistantToolChoices, AssistantToolRules.Key(tool, part), choice, fallback);

    /// <summary>The service that answers now: the one chosen, else the first set up; null when none is.</summary>
    /// <remarks>A method, not a property: every public property of a chip's settings is read as a setting of its own.</remarks>
    public AiProvider? CurrentProvider()
    {
        var all = this.AssistantProviders;
        var id = this.AssistantProvider;
        return all.FirstOrDefault(p => p.Id == id) ?? all.FirstOrDefault();
    }
}
