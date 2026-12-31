using System.Globalization;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Uptime: a few sites, APIs, certificates, ports, names and hosts watched from this computer. One that goes down, or a
/// certificate about to run out, turns the closed notch red (<see cref="INotchAttention"/>) with a line saying what, and
/// lights the deck's key, whatever kind it is. Its tab lists the watches as they are; Settings ▸ Uptime adds and edits
/// them. A phone sees them on the Deck's Uptime page (<see cref="UptimeModule"/>), and Ports can watch one of this
/// computer's ports through <see cref="IPortWatches"/>.
/// </summary>
public sealed class UptimeChip : NotchoChip
{
    public override string Id => "uptime";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddUptimeChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Services.AddSingleton<INotchAttention>(sp => sp.GetRequiredService<UptimeService>());
        chip.Settings<UptimeSettings>();
        chip.Tab((sp, host) => new UptimeTab(sp.GetRequiredService<UptimeService>(), host.OpenSettings, sp.GetRequiredService<UptimeTabLocalized>(), sp.GetRequiredService<UptimeChipLocalized>(), sp.GetRequiredService<ILauncher>()), t =>
        {
            t.Id = UptimeService.TabId;
            t.Symbol = "waveform.path.ecg";
            t.Name = sp => sp.GetRequiredService<UptimeChipLocalized>().Uptime;
            t.Keywords = sp => sp.GetRequiredService<UptimeChipLocalized>().Keywords;
            t.About = sp => sp.GetRequiredService<UptimeChipLocalized>().About;
            t.Group = TabGroup.Info;
            t.GroupOrder = 60;
            t.RebuildOn<UptimeService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<UptimePage>();
        chip.Item<UptimeItem>();
        chip.Today<UptimeToday>();
        chip.DeckActions<UptimeDeckActions>();
        chip.Services.AddSingleton<DeckUptime>();
        chip.DeckPage<UptimeModule>();
        chip.Lifecycle<UptimeService>();
        // The Assistant reads the watches, and with writing allowed checks them and adds one, through the service.
        chip.AiTools<UptimeAiTools>();
    }
}

/// <summary>What the notch and the deck say about a watch that's wrong, in a few words.</summary>
static class UptimeWords
{
    /// <summary>"api.example.com down", "example.com: cert expires in 3 days".</summary>
    public static string Say(UptimeChipLocalized l, UptimeWatch watch, UptimeAssessment assessment) => assessment.Health switch
    {
        UptimeHealth.Down => l.DownFormat(watch.Title),
        UptimeHealth.Certificate => l.CertificateFormat(watch.Title),
        UptimeHealth.Expiring when assessment.CertificateDays is <= 0 => l.ExpiresTodayFormat(watch.Title),
        UptimeHealth.Expiring when assessment.CertificateDays is 1 => l.ExpiresTomorrowFormat(watch.Title),
        UptimeHealth.Expiring => l.ExpiresFormat(watch.Title, assessment.CertificateDays ?? 0),
        UptimeHealth.Failing => l.FailingFormat(watch.Title),
        UptimeHealth.Up => l.Up,
        _ => l.NotChecked
    };

    /// <summary>A kind's short name, as the tab, Settings and the add chips say it.</summary>
    public static string KindName(UptimeChipLocalized l, UptimeKind kind) => kind switch
    {
        UptimeKind.Certificate => l.KindCertificate,
        UptimeKind.Tcp => l.KindPort,
        UptimeKind.Dns => l.KindName,
        UptimeKind.Ping => l.KindPing,
        _ => l.KindPage
    };

    /// <summary>A kind's symbol.</summary>
    public static string Symbol(UptimeKind kind) => kind switch
    {
        UptimeKind.Certificate => "lock.shield.fill",
        UptimeKind.Tcp => "network",
        UptimeKind.Dns => "server.rack",
        UptimeKind.Ping => "dot.radiowaves.left.and.right",
        _ => "globe"
    };
}

/// <summary>
/// On the closed notch only while something's wrong: the worst ("api.example.com down"), and how many more, in white so it
/// reads over the red the notch is washed in. A click opens the Uptime tab.
/// </summary>
sealed class UptimeItem : NotchItem
{
    readonly UptimeService uptime;
    readonly UptimeChipLocalized l;

    public UptimeItem(UptimeService uptime, UptimeChipLocalized l)
    {
        this.uptime = uptime;
        this.l = l;
        uptime.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Uptime";
    public override string Name => this.l.Uptime;
    public override string Symbol => "waveform.path.ecg";
    public override Color Color => Ui.Red;
    public override string Tab => UptimeService.TabId;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 126;

    string? Text
    {
        get
        {
            var wrong = this.uptime.Wrong();
            if (wrong.Count == 0)
                return null;
            var worst = UptimeWords.Say(this.l, wrong[0].Watch, wrong[0].Assessment);
            return wrong.Count == 1 ? worst : this.l.AndMoreFormat(worst, wrong.Count - 1);
        }
    }

    public override string Key => this.Text ?? "";

    public override PeekPart? Peek(PeekKit kit)
        => this.Text is { } text ? PeekKit.BadgePart("exclamationmark.triangle.fill", Ui.Text, text, Ui.Text) : null;
}

/// <summary>
/// The deck's live key: green-quiet while everything's up, lit red with the worst one's words while anything's wrong, for
/// every watch or one picked on the key. A press checks again. The id is saved in deck layouts: never renamed.
/// </summary>
sealed class UptimeDeckActions : IDeckActionSource
{
    /// <summary>The key's parameter naming one watch by its id; empty for all of them.</summary>
    const string WatchParameter = "watch";

    readonly UptimeService uptime;
    readonly UptimeChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public UptimeDeckActions(UptimeService uptime, UptimeChipLocalized l)
    {
        this.uptime = uptime;
        this.l = l;
        uptime.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        DeckParameter watch = new(WatchParameter, l.Watch, DeckParameterKind.Choice, "")
        {
            Choices = () => [new DeckChoice("", l.AllWatches), .. uptime.Watches.Select(w => new DeckChoice(w.Id, w.Title))]
        };
        this.actions =
        [
            new DeckAction
            {
                Id = "uptime.status", Name = l.Status, Group = l.Uptime, Look = Look("activity", "warning", Red, stateful: true),
                Parameters = [watch],
                Run = (key, _) => Done(() => uptime.CheckNow(key.Parameter(WatchParameter))),
                State = this.State,
                Describe = key => this.uptime.Watches.FirstOrDefault(w => w.Id == key.Parameter(WatchParameter))?.Title ?? l.Uptime
            }
        ];
    }

    public int Order => 97;

    public IEnumerable<DeckAction> Actions => this.actions;

    public event EventHandler? Changed;

    /// <summary>Lit while the worst of its watches is wrong, saying what; one watch's key shows its last response time large.</summary>
    DeckActionState State(Deck.DeckKey key)
    {
        var id = key.Parameter(WatchParameter);
        if (this.uptime.Worst(id) is not { } worst)
            return new DeckActionState(false, this.l.NoWatches);
        var label = worst.Assessment.IsWrong || id != null ? UptimeWords.Say(this.l, worst.Watch, worst.Assessment) : this.l.AllUp;
        var took = id != null && worst.Assessment.Last?.Took is { } t ? $"{t.TotalMilliseconds.ToString("0", CultureInfo.CurrentCulture)} ms" : null;
        return new DeckActionState(worst.Assessment.IsWrong, label, took);
    }
}

/// <summary>Every watch that's wrong, for the top of Today, in red and in the same words as the notch: a click opens Uptime.</summary>
sealed class UptimeToday(UptimeService uptime, UptimeChipLocalized l) : ITodaySource
{
    public string Id => "uptime";

    public int Order => 50;

    public event EventHandler? Changed
    {
        add => uptime.Changed += value;
        remove => uptime.Changed -= value;
    }

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
        => uptime.Wrong().Select(w => new TodayEntry("uptime:" + w.Watch.Id, TodayKind.Alert, UptimeWords.Say(l, w.Watch, w.Assessment), today, "exclamationmark.triangle.fill", Ui.Red)
        {
            Tab = UptimeService.TabId,
            Urgent = w.Assessment.Health >= UptimeHealth.Certificate
        });
}
