using Notcho.Pages;
using Notcho.Screen;
using Notcho.Services;
using Notcho.Views;
using Shiny;

namespace Notcho.Chips;

/// <summary>
/// The Assistant: chatting with an AI service (OpenAI, Anthropic Claude, GitHub Copilot, Grok, Muse, Gemini and others,
/// several set up at once in Settings ▸ Assistant) in a tab that lists the conversations and opens one in Shiny's
/// AgentView. Conversations are Shiny.AiConversation sessions, kept in a database of their own on this computer; the
/// model is given the tools other chips offer (<see cref="IAiToolSource"/>), as each is allowed in Settings. Files go
/// with a message: dropped on the notch (<see cref="AssistantDropTarget"/>), chosen, from the File Tray or the
/// screenshots, a photo asked of the Mirror or a phone (<see cref="PhotoRequests"/>), or a page a phone sends unasked
/// (<see cref="IPhotoTarget"/>). With Screen switched on it sees the screen when asked, and points at and marks what
/// it's about (<see cref="ScreenTools"/>).
/// </summary>
public sealed class AssistantChip : NotchoChip
{
    public const string TabId = "Assistant";

    public override string Id => "assistant";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Requires(TrayLibrary.ChipId);
        chip.Requires(CaptureLibrary.ChipId);
        chip.Services.AddAssistantChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Assistant");
        Directory.CreateDirectory(folder);
        chip.Services.AddShinyAiConversation(o =>
        {
            o.SetChatClientProvider<AssistantChatClients>();
            o.SetSqliteDocDbStores(Path.Combine(folder, "assistant.db"));
            o.UseFileAttachments(Path.Combine(folder, "attachments"));
            o.AddSessionTitles();
            o.AddConversationSearch();
            o.AddInterceptor<AssistantInterceptor>();
            o.AddInterceptor<AssistantUsageInterceptor>();
        });
        chip.Settings<AssistantSettings>();
        // The screen's tools (Guide: look, point, mark), off until switched on in Settings ▸ Assistant ▸ Screen, where its
        // permissions are asked for too (not on General: nothing needs them while it's off).
        chip.Services.AddSingleton<ScreenTask>();
        chip.Services.AddSingleton<ScreenTalk>();
        chip.Services.AddSingleton<IScreenThumbnails, ScreenThumbnails>();
        chip.Services.AddSingleton<ScreenLive>();
        chip.AiTools<ScreenTools>();
        chip.Services.AddSingleton<ScreenMcpTools>();
        chip.Services.AddSingleton(new LocalSecret(ScreenMcpServer.TokenSecret));
        chip.Lifecycle<ScreenMcpServer>();
        chip.Services.AddSingleton<ScreenSeePermission>();
        chip.Services.AddSingleton<ScreenControlsPermission>();
        chip.Services.AddSingleton<ScreenDrivePermission>();
        chip.Services.AddSingleton<ScreenChecker>();
        chip.DeckActions<ScreenDeckActions>();
        chip.GuideStep(AssistantGuide.Screen, GuideGoals.Assistant, s => s
            .New("8.3")
            .Setup()
            .Order(4)
            .Title<AssistantChipLocalized>(l => l.GuideScreen)
            .Detail<AssistantChipLocalized>(l => l.GuideScreenDetail)
            .AvailableWhen(sp => sp.GetServices<IAiToolSource>().OfType<ScreenTools>().Any(t => t.IsSupported))
            .DoneWhen(sp => sp.GetRequiredService<AssistantSettings>().ToolsOn(sp.GetServices<IAiToolSource>().OfType<ScreenTools>().First()) &&
                sp.GetServices<IAiToolSource>().OfType<ScreenTools>().First().IsAvailable)
            .DoItSettings<AssistantChipLocalized>(l => l.GuideSetUpScreen, TabId));
        chip.GuideStep(AssistantGuide.ScreenGuided, GuideGoals.Assistant, s => s
            .New("8.3")
            .Order(5)
            .Title<AssistantChipLocalized>(l => l.GuideScreenGuide)
            .Detail<AssistantChipLocalized>(l => l.GuideScreenGuideDetail)
            .AvailableWhen(sp => sp.GetServices<IAiToolSource>().OfType<ScreenTools>().Any(t => t.IsSupported))
            .DoItOpens<AssistantChipLocalized>(l => l.GuideOpenAssistant, TabId));
        chip.GuideStep(AssistantGuide.ScreenActed, GuideGoals.Assistant, s => s
            .New("8.3")
            .Order(6)
            .Title<AssistantChipLocalized>(l => l.GuideScreenAct)
            .Detail<AssistantChipLocalized>(l => l.GuideScreenActDetail)
            .AvailableWhen(sp => sp.GetServices<IAiToolSource>().OfType<ScreenTools>().Any(t => t.IsSupported && t.HasWriteTools))
            .DoItOpens<AssistantChipLocalized>(l => l.GuideOpenAssistant, TabId));
        chip.GuideStep(AssistantGuide.ScreenDrive, GuideGoals.Assistant, s => s
            .New("8.4")
            .Setup()
            .Order(7)
            .Title<AssistantChipLocalized>(l => l.GuideScreenDrive)
            .Detail<AssistantChipLocalized>(l => l.GuideScreenDriveDetail)
            .AvailableWhen(sp => sp.GetServices<IAiToolSource>().OfType<ScreenTools>().Any(t => t.IsSupported && t.CanDrive))
            .DoneWhen(sp => sp.GetRequiredService<AssistantSettings>().AssistantScreenDrive && sp.GetRequiredService<ScreenDrivePermission>().IsAuthorized)
            .DoItSettings<AssistantChipLocalized>(l => l.GuideSetUpScreen, TabId));
        chip.GuideStep(AssistantGuide.Service, GuideGoals.Assistant, s => s
            .New("7.0")
            .Setup()
            .Order(0)
            .Title<AssistantChipLocalized>(l => l.GuideService)
            .Detail<AssistantChipLocalized>(l => l.GuideServiceDetail)
            .DoneWhen(sp => sp.GetRequiredService<AssistantSettings>().CurrentProvider() is { } provider && sp.GetRequiredService<AiClients>().Problem(provider) == null)
            .DoItSettings<AssistantChipLocalized>(l => l.GuideAddService, TabId));
        chip.GuideStep(AssistantGuide.Asked, GuideGoals.Assistant, s => s
            .New("7.0")
            .Order(1)
            .Title<AssistantChipLocalized>(l => l.GuideAsk)
            .Detail<AssistantChipLocalized>(l => l.GuideAskDetail)
            .DoItOpens<AssistantChipLocalized>(l => l.GuideOpenAssistant, TabId));
        chip.GuideStep(AssistantGuide.GaveAFile, GuideGoals.Assistant, s => s
            .New("7.0")
            .Order(2)
            .Title<AssistantChipLocalized>(l => l.GuideFile)
            .Detail<AssistantChipLocalized>(l => l.GuideFileDetail)
            .DoItOpens<AssistantChipLocalized>(l => l.GuideOpenAssistant, TabId));
        chip.GuideStep(AssistantGuide.Talked, GuideGoals.Assistant, s => s
            .New("7.0")
            .Order(3)
            .Title<AssistantChipLocalized>(l => l.GuideVoice)
            .Detail<AssistantChipLocalized>(l => l.GuideVoiceDetail)
            .AvailableWhen(sp => sp.GetRequiredService<AssistantVoice>().IsSupported)
            .DoItSettings<AssistantChipLocalized>(l => l.GuideSetUpVoice, TabId));
        chip.Services.AddSingleton<AssistantVoiceStart>();
        chip.Lifecycle<AssistantVoiceStart>();
        // assistant.talk: the voice's push to talk, held or tapped, for a Deck key and later any trigger.
        chip.DeckActions<AssistantVoiceDeckActions>();
        chip.PressMigration<AssistantPressMigration>();
        chip.Tab<AssistantTab>(t =>
        {
            t.Id = TabId;
            t.Symbol = "sparkles";
            t.Name = sp => sp.GetRequiredService<AssistantChipLocalized>().Assistant;
            t.Keywords = sp => sp.GetRequiredService<AssistantChipLocalized>().AssistantKeywords;
            t.About = sp => sp.GetRequiredService<AssistantChipLocalized>().AssistantAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 1;
            // The conversation itself rebuilds nothing: the AgentView follows its runner. Opening or closing one, the
            // list read again, and the services set up or the one answering changed do.
            t.RebuildOn<AssistantService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<AssistantSettings>(nameof(AssistantSettings.AssistantProviders), nameof(AssistantSettings.AssistantProvider));
            t.OnOpen = sp => _ = sp.GetRequiredService<AssistantService>().ShowAsync();
        });
        chip.SettingsPage<AssistantPage>();
        chip.Services.AddTransient<AssistantPromptsSections>();
        chip.Services.AddTransient<AssistantCostsSection>();
        chip.Notch<AssistantNotch>();
        chip.DropTarget<AssistantDropTarget>();
        // Photos a phone's Scan page sends here unasked: they wait with the next message, as a drop does.
        chip.Services.AddSingleton<IPhotoTarget, AssistantPhotoTarget>();
    }
}

/// <summary>
/// The Assistant as somewhere a photo can be sent unasked (a page scanned on a phone): it waits to go with the next message
/// of the open conversation (a new one when none is open). Ready once a service is set up.
/// </summary>
sealed class AssistantPhotoTarget(AssistantService assistant, AssistantAttachments attachments, AssistantSettings settings, AssistantChipLocalized l) : IPhotoTarget
{
    /// <summary>Named by a phone to send here: never renamed.</summary>
    public string Id => "assistant";

    public string Name => l.Assistant;

    public string? TabId => AssistantChip.TabId;

    public bool IsReady => settings.AssistantProviders.Count > 0;

    public async Task TakeAsync(IReadOnlyList<string> paths)
    {
        await assistant.EnsureOpenAsync();
        await attachments.AddAsync(paths);
    }
}

/// <summary>
/// Files dragged over the notch, for the Assistant: they wait to go with the next message of the open conversation (a new
/// one when none is open). Every drop's while the Assistant's tab shows. Offered once a service is set up, for files of
/// a kind it takes.
/// </summary>
sealed class AssistantDropTarget(AssistantService assistant, AssistantAttachments attachments, AssistantSettings settings, AssistantChipLocalized l) : IFileDropTarget
{
    public string Id => "assistant";
    public int Order => 45;
    public string Symbol => "sparkles";
    public Color Tint => Ui.Purple;
    public string Title => l.AskAssistant;
    public string Detail => l.AskAssistantDetail;
    public string? TakesDropsOn => AssistantChip.TabId;

    public bool Offers(IReadOnlyList<string> paths)
        => settings.AssistantProviders.Count > 0 && paths.Any(p => AttachmentFiles.MediaTypeOf(p) != null);

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        notch.Open(AssistantChip.TabId);
        _ = this.AttachAsync(paths);
    }

    async Task AttachAsync(IReadOnlyList<string> paths)
    {
        await assistant.EnsureOpenAsync();
        await attachments.AddAsync(paths);
    }
}

/// <summary>As Post's: while a message is typed in the open conversation, or a search over the list, the notch stays open.</summary>
sealed class AssistantNotch(AssistantService assistant) : NotchBehaviour
{
    public override void Attach(INotch notch)
    {
    }

    public override bool HoldsOpen(INotch notch) => assistant.IsTyping;
}

/// <summary>Watches for the Assistant's key from launch, while talking to it is on.</summary>
sealed class AssistantVoiceStart(AssistantVoice voice) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        voice.Start();
        return Task.CompletedTask;
    }
}
