using Notcho.Platform;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Dictation: hold a key in any app, speak, let go, and the words are typed there. Its page in Settings, its keys, and
/// its badge on the closed notch and the plate whatever's turned on. Only where the platform can: macOS, Windows, and
/// Linux on X11 or under a Wayland desktop with the portal's GlobalShortcuts and RemoteDesktop.
/// </summary>
public sealed class DictationChip : NotchoChip
{
    public override string Id => "dictation";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Services.AddDictationChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DictationSettings>();
        chip.GuideStep(DictationGuide.TurnedOn, GuideGoals.Dictation, s => s
            .Setup()
            .Order(0)
            .Title<DictationChipLocalized>(l => l.GuideOn)
            .Detail<DictationChipLocalized>(l => l.GuideOnDetail)
            .AvailableWhen(Dictates)
            .DoneWhen(sp => sp.GetRequiredService<DictationSettings>().VoiceTypingOn)
            .DoIt<DictationChipLocalized>(l => l.GuideTurnOn, ctx =>
            {
                ctx.Services.GetRequiredService<DictationSettings>().VoiceTypingOn = true;
                return Task.CompletedTask;
            }));
        chip.GuideStep(DictationGuide.Allowed, GuideGoals.Dictation, s => s
            .Setup()
            .Order(1)
            .Title<DictationChipLocalized>(l => l.GuideAccess)
            .Detail<DictationChipLocalized>(l => l.GuideAccessDetail)
            .AvailableWhen(Dictates)
            .DoneWhen(sp => sp.GetRequiredService<VoiceTypingService>().IsTrusted)
            .DoIt<DictationChipLocalized>(l => l.GuideAllow, ctx =>
            {
                ctx.Services.GetRequiredService<VoiceTypingService>().RequestTrust();
                return Task.CompletedTask;
            }));
        chip.GuideStep(DictationGuide.Model, GuideGoals.Dictation, s => s
            .Setup()
            .Order(2)
            .Title<DictationChipLocalized>(l => l.GuideModel)
            .Detail<DictationChipLocalized>(l => l.GuideModelDetail)
            .AvailableWhen(Dictates)
            .DoneWhen(sp => !sp.GetRequiredService<SpeechToText>().NeedsModel)
            .DoItSettings<DictationChipLocalized>(l => l.GuideChooseEngine, DictationPage.PageId));
        chip.GuideStep(DictationGuide.Dictated, GuideGoals.Dictation, s => s
            .Order(3)
            .Title<DictationChipLocalized>((l, sp) => l.GuideFirstFormat(sp.GetRequiredService<VoiceTypingService>().KeyLabel ?? KeyBinding.Default(OperatingSystem.IsMacOS()).DisplayName(OperatingSystem.IsMacOS())))
            .Detail<DictationChipLocalized>(l => l.GuideFirstDetail)
            .AvailableWhen(Dictates));
        chip.SettingsPage<DictationPage>();
        // Speech to Text's engine and models are at the top of Dictation's page wherever the head can dictate.
        chip.Services.AddSingleton<ISpeechSettingsHome, DictationSpeechHome>();
        chip.Item<DictationItem>();
        chip.DeckActions<DictationDeckActions>();
        chip.PressMigration<DictationPressMigration>();
        chip.QuickTools<DictationQuickTools>();
        chip.Services.AddSingleton<DictationStart>();
        chip.Lifecycle<DictationStart>();
        chip.Services.AddSingleton<DictationOverlay>();
        chip.Lifecycle<DictationOverlay>();
    }

    /// <summary>This head can dictate (a key to watch and a way to type): Get started's Dictation steps show only then.</summary>
    static bool Dictates(IServiceProvider sp) => sp.GetRequiredService<VoiceTypingService>().IsSupported;
}

/// <summary>
/// Dictation over everything, where the head has an <see cref="IDictationOverlay"/>: listening with the words so far,
/// working them out, then what went in or what went wrong; gone again when Dictation is idle, or turned off in Settings.
/// </summary>
sealed class DictationOverlay(VoiceTypingService dictation, IEnumerable<IDictationOverlay> overlays, DictationSettings settings, DictationChipLocalized l) : IChipLifecycle
{
    readonly IDictationOverlay? overlay = overlays.FirstOrDefault();

    public Task StartAsync(CancellationToken ct)
    {
        if (this.overlay != null)
        {
            dictation.Changed += (_, _) => this.Update();
            dictation.HeardChanged += (_, _) => this.Update();
            dictation.LevelChanged += (_, _) => this.overlay.Level(dictation.Level);
            settings.Changed += (_, name) =>
            {
                if (name == nameof(DictationSettings.VoiceTypingOverlay))
                    this.Update();
            };
        }
        return Task.CompletedTask;
    }

    void Update()
    {
        var shown = settings.VoiceTypingOverlay ? dictation.State : VoiceTypingState.Idle;
        var heard = dictation.Heard;
        switch (shown)
        {
            case VoiceTypingState.Listening:
                this.overlay!.Show(DictationOverlayMode.Listening, heard.Length > 0 ? heard : l.Listening, dictation.IsHandsFree);
                break;
            case VoiceTypingState.Working:
                this.overlay!.Show(DictationOverlayMode.Working, heard.Length > 0 ? heard : l.Working, false);
                break;
            case VoiceTypingState.Done:
                this.overlay!.Show(DictationOverlayMode.Done, heard.Length > 0 ? heard : l.Typed, false);
                break;
            case VoiceTypingState.Problem:
                this.overlay!.Show(DictationOverlayMode.Problem, dictation.Message ?? "", false);
                break;
            default:
                this.overlay!.Hide();
                break;
        }
    }
}

/// <summary>Watching for the key from launch, when it's on.</summary>
sealed class DictationStart(VoiceTypingService dictation) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        dictation.Start();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Dictation, whatever's turned on: listening (the length, and a meter that moves with your voice), working the words out,
/// then a tick or what went wrong.
/// </summary>
sealed class DictationItem : NotchItem
{
    /// <summary>How wide the closed notch's level meter is.</summary>
    const double LevelWidth = 18;

    readonly VoiceTypingService dictation;
    readonly DictationChipLocalized l;

    public DictationItem(VoiceTypingService dictation, IDispatcher dispatcher, DictationChipLocalized l)
    {
        this.dictation = dictation;
        this.l = l;
        dictation.Changed += (_, _) => dispatcher.Dispatch(this.RaiseChanged);
    }

    public override string Id => "Dictation";
    public override string Name => this.l.Dictation;
    public override string Symbol => "mic.fill";
    public override Color Color => Ui.Red;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 60;
    public override bool PlateBadge => true;
    public override int PlateBadgeOrder => 1;
    public override bool IsAvailable => this.dictation.IsSupported;

    public override string Key => this.dictation.State == VoiceTypingState.Idle ? "" : $"{this.dictation.State}|{this.dictation.IsHandsFree}|{this.dictation.Message}";

    public override PeekPart? Peek(PeekKit kit)
    {
        var dictation = this.dictation;
        switch (dictation.State)
        {
            case VoiceTypingState.Idle:
                return null;
            case VoiceTypingState.Listening:
            {
                var graph = this.Meter(LevelWidth, 5);
                string Length() => Durations.Elapsed(dictation.Elapsed);
                var textWidth = PeekKit.TextWidth("88:88");
                var label = PeekKit.Text(Length(), PeekKit.RightTextSize, Ui.Red, textWidth);
                label.VerticalOptions = LayoutOptions.Center;
                kit.Tick(label, Length);
                var width = PeekKit.IconWidth + PeekKit.RightSpacing + LevelWidth + PeekKit.RightSpacing + textWidth;
                var view = new HorizontalStackLayout { Spacing = PeekKit.RightSpacing, VerticalOptions = LayoutOptions.Center, Children = { PeekKit.Icon(dictation.IsHandsFree ? "mic.circle.fill" : "mic.fill", Ui.Red), graph, label } };
                return new PeekPart(view, width);
            }
            case VoiceTypingState.Working:
                return PeekKit.GlyphPart("waveform", Ui.Teal);
            case VoiceTypingState.Done:
                return PeekKit.GlyphPart("checkmark.circle.fill", Ui.Green);
            default:
            {
                var message = dictation.Message ?? "";
                var part = PeekKit.BadgePart("exclamationmark.triangle.fill", Ui.Orange, message, Ui.Orange);
                ToolTipProperties.SetText(part.View, message);
                return part;
            }
        }
    }

    public override View? Plate(PlateKit kit)
    {
        var dictation = this.dictation;
        switch (dictation.State)
        {
            case VoiceTypingState.Idle:
                return null;
            case VoiceTypingState.Listening:
            {
                string Length() => Durations.Elapsed(dictation.Elapsed);
                var length = kit.Main(Length(), Ui.Red, kit.Widest("88:88", kit.M.Title));
                kit.Tick(() => length.Text = Length());
                var graph = this.Meter(kit.M.Spark * 0.6, 6);
                var lines = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { length, graph } };
                return kit.Tile(this.Id, this.Name, null, kit.Row(kit.Symbol(dictation.IsHandsFree ? "mic.circle.fill" : "mic.fill", Ui.Red), lines), dictation.Cancel);
            }
            case VoiceTypingState.Working:
                return kit.Tile(this.Id, this.Name, null, kit.Row(kit.Symbol("waveform", Ui.Teal), kit.Lines(kit.Main(this.l.Working), kit.Sub(this.l.Dictation))), () => { });
            case VoiceTypingState.Done:
                return kit.Tile(this.Id, this.Name, null, kit.Row(kit.Symbol("checkmark.circle.fill", Ui.Green), kit.Lines(kit.Main(this.l.Typed), kit.Sub(this.l.Dictation))), () => { });
            default:
            {
                var message = kit.Sub(dictation.Message ?? "", Ui.Orange);
                message.MaximumWidthRequest = kit.TitleWidth;
                return kit.Tile(this.Id, this.Name, null, kit.Row(kit.Symbol("exclamationmark.triangle.fill", Ui.Orange), kit.Lines(kit.Main(this.l.Dictation), message)), () => { });
            }
        }
    }

    /// <summary>A level meter that moves with your voice while it's on screen.</summary>
    GraphicsView Meter(double width, double height)
    {
        var meter = new CapsuleDrawable { Fill = Ui.Red, Track = Ui.Raised };
        var graph = Drawing.View(meter, width, height);
        var dictation = this.dictation;
        EventHandler? moved = null;
        EventHandler? changed = null;
        void Detach()
        {
            dictation.LevelChanged -= moved;
            dictation.Changed -= changed;
        }
        moved = (_, _) =>
        {
            // Taken off screen without an Unloaded (a head that doesn't send one): it lets go itself.
            if (graph.Window == null)
            {
                Detach();
                return;
            }
            meter.Value = dictation.Level;
            graph.Invalidate();
        };
        // Only ever shown while listening: once that's over, whatever happened to the view, it lets go.
        changed = (_, _) =>
        {
            if (dictation.State != VoiceTypingState.Listening)
                Detach();
        };
        graph.Loaded += (_, _) =>
        {
            Detach();
            dictation.LevelChanged += moved;
            dictation.Changed += changed;
        };
        graph.Unloaded += (_, _) => Detach();
        return graph;
    }
}

/// <summary>Dictation's page takes Speech to Text's sections in, wherever the head can dictate.</summary>
sealed class DictationSpeechHome(VoiceTypingService dictation) : ISpeechSettingsHome
{
    public bool HasSpeechSettings => dictation.IsSupported;

    public string PageId => DictationPage.PageId;
}
