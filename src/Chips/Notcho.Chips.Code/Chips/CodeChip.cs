using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Code: issues, pull requests and CI from your accounts; builds and notifications on the closed notch and the plate.</summary>
public sealed class CodeChip : NotchoChip
{
    public override string Id => "code";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCodeChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<CodeSettings>();
        chip.Services.AddSingleton<CodeRefresh>();
        chip.Tab((sp, host) => new CodeTab(sp.GetRequiredService<CodeService>(), sp.GetRequiredService<RemoteImages>(), host.OpenSettings, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<CodeTabLocalized>(), sp.GetRequiredService<ILauncher>()), t =>
        {
            t.Id = "Code";
            t.Symbol = "chevron.left.forwardslash.chevron.right";
            t.Name = sp => sp.GetRequiredService<CodeChipLocalized>().Code;
            t.Keywords = sp => sp.GetRequiredService<CodeChipLocalized>().CodeKeywords;
            t.About = sp => sp.GetRequiredService<CodeChipLocalized>().CodeAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 4;
            t.RebuildOn<CodeService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.OnOpen = sp => _ = sp.GetRequiredService<CodeService>().RefreshAsync();
            t.RefreshWhileShown<CodeRefresh>();
        });
        chip.SettingsPage<CodePage>();
        chip.Item<BuildsItem>();
        chip.Item<InboxItem>();
    }
}

sealed class CodeRefresh(CodeService code) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct) => code.RefreshAsync();
}

/// <summary>The latest CI runs across the Code tab's accounts: running, else how the newest finished.</summary>
sealed class BuildsItem : NotchItem
{
    readonly CodeService code;
    readonly CodeChipLocalized l;
    readonly CodePlateLocalized plate;

    public BuildsItem(CodeService code, CodeChipLocalized l, CodePlateLocalized plate)
    {
        this.code = code;
        this.l = l;
        this.plate = plate;
        code.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Builds";
    public override string Name => this.l.ItemBuilds;
    public override string Symbol => "checkmark.circle.fill";
    public override Color Color => Ui.Green;
    public override string Tab => "Code";
    public override int? PeekSettingsOrder => 13;
    public override int PeekOrder => 160;
    public override int? PlateSettingsOrder => 13;
    public override string? PeekSettingsNote => this.l.PeekBuildsNote;

    public override string Key => $"{this.code.BuildSummary.State}|{this.code.BuildSummary.Going}";

    public override void Refresh(INotch? notch) => _ = this.code.RefreshForPeekAsync(false, true);

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.code.BuildSummary is not { State: { } build } summary)
            return null;
        var (symbol, color) = build switch
        {
            BuildState.Running or BuildState.Queued => ("arrow.triangle.2.circlepath", Ui.Yellow),
            BuildState.Failed => ("xmark.circle.fill", Ui.Red),
            BuildState.Succeeded => ("checkmark.circle.fill", Ui.Green),
            _ => ("minus.circle.fill", Ui.Secondary)
        };
        return summary.Going > 1 ? PeekKit.BadgePart(symbol, color, summary.Going.ToString(), Ui.Text) : PeekKit.GlyphPart(symbol, color);
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.code.BuildSummary is not { State: { } build } summary)
            return null;
        var going = summary.Going;
        var (symbol, color, text) = build switch
        {
            BuildState.Running or BuildState.Queued => ("arrow.triangle.2.circlepath", Ui.Yellow, going > 1 ? this.plate.RunningFormat(going) : this.plate.Running),
            BuildState.Failed => ("xmark.circle.fill", Ui.Red, this.plate.Failed),
            BuildState.Succeeded => ("checkmark.circle.fill", Ui.Green, this.plate.Passed),
            _ => ("minus.circle", Ui.Secondary, this.plate.NoRuns)
        };
        return kit.Tile(this, kit.Row(kit.Symbol(symbol, color), kit.Lines(kit.Main(text), kit.Sub(this.Name))));
    }
}

/// <summary>Unread notifications across the Code tab's accounts.</summary>
sealed class InboxItem : NotchItem
{
    readonly CodeService code;
    readonly CodeChipLocalized l;
    readonly CodePlateLocalized plate;

    public InboxItem(CodeService code, CodeChipLocalized l, CodePlateLocalized plate)
    {
        this.code = code;
        this.l = l;
        this.plate = plate;
        code.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Inbox";
    public override string Name => this.l.ItemInbox;
    public override string Symbol => "bell.fill";
    public override Color Color => Ui.Blue;
    public override string Tab => "Code";
    public override int? PeekSettingsOrder => 14;
    public override int PeekOrder => 170;
    public override int? PlateSettingsOrder => 14;
    public override string? PeekSettingsNote => this.l.PeekInboxNote;
    public override string Key => this.code.UnreadCount.ToString();

    public override void Refresh(INotch? notch) => _ = this.code.RefreshForPeekAsync(true, false);

    public override PeekPart? Peek(PeekKit kit)
        => this.code.UnreadCount is > 0 and var unread ? PeekKit.BadgePart("bell.fill", Ui.Blue, PeekKit.Badged(unread), Ui.Text) : null;

    public override View? Plate(PlateKit kit)
    {
        var count = this.code.UnreadCount;
        if (count == 0)
            return null;
        var main = kit.Main(count > 99 ? "99+" : count.ToString());
        var sub = kit.Sub(this.plate.Unread);
        sub.MaximumWidthRequest = kit.TitleWidth;
        var text = kit.M.TwoLines ? kit.Lines(main, sub) : kit.Row(main, kit.Sub(this.plate.Unread));
        return kit.Tile(this, kit.Row(kit.Symbol(this.Symbol, this.Color), text));
    }
}

/// <summary>The plate's strings for builds and notifications.</summary>
sealed class CodePlate;
