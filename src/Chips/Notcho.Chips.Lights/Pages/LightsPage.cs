using Notcho.Lighting;
using Notcho.Lighting.Hue;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Lights: pairing the Hue bridge, Govee on the network, and the lights found, each with a switch to try it.
/// The Deck's keys and dials for them are picked in Settings ▸ Deck.
/// </summary>
sealed class LightsPage : ChipSettingsPage
{
    // Kept across rebuilds of the page: the AppKit head never realises rows added to a page already on screen, so a
    // changed list is a fresh page, and what was found or said must survive that.
    static IReadOnlyList<string>? bridgesFound;
    static string? pairMessage;
    static bool pairing;

    readonly LightsService lights;
    readonly LightsSettings settings;
    readonly LightsPageLocalized l;
    SettingsPageHost page = null!;
    string shown = "";

    public LightsPage(LightsService lights, LightsSettings settings, LightsPageLocalized l)
    {
        this.lights = lights;
        this.settings = settings;
        this.l = l;
    }

    public override string Id => "Lights";
    public override string Title => this.l.Lights;
    public override string Keywords => this.l.Keywords;
    public override string? Symbol => "lightbulb.fill";
    public override int Order => 60;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        this.shown = this.Signature();
        sections.Add(this.HueSection());
        sections.Add(this.GoveeSection());
        sections.Add(this.LightsSection());
    }

    public override void Appearing(SettingsPageHost page) => this.lights.Changed += this.OnChanged;

    public override void Disappearing() => this.lights.Changed -= this.OnChanged;

    /// <summary>Built again only when what the page shows changed: not for a setting typed into one of its own boxes.</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        if (this.Signature() != this.shown)
            this.page.RebuildPage();
    }

    string Signature() => String.Join(';',
        this.lights.IsSearching, this.lights.HueBridge, this.lights.HueProblem, this.lights.GoveeProblem, this.settings.LightsGoveeOn,
        String.Join(',', this.lights.GoveeMissing),
        String.Join(',', this.lights.Lights.Select(x => x.Key + "=" + this.lights.StateOf(x)?.On)));

    TableSection HueSection()
    {
        if (this.lights.HueBridge is { } bridge)
        {
            var paired = Section(this.l.Hue, this.l.HuePairedFooter);
            paired.Cells.Add(new LabelCell { Title = this.l.Bridge, ValueText = bridge, IsSelectable = false, IconSource = Ui.SymbolSource("lightbulb.fill", 16, Ui.Yellow) });
            var forget = Button(this.l.ForgetBridge, () =>
            {
                this.lights.ForgetHue();
                pairMessage = null;
                bridgesFound = null;
                this.page.RebuildPage();
            });
            forget.ButtonTextColor = Ui.Red;
            paired.Cells.Add(forget);
            return paired;
        }

        var section = Section(this.l.Hue, this.l.HuePairFooter);
        section.Cells.Add(Button(this.l.FindBridges, async () =>
        {
            pairMessage = this.l.Looking;
            this.page.RebuildPage();
            bridgesFound = await this.lights.FindBridgesAsync();
            pairMessage = bridgesFound.Count == 0 ? this.l.NoBridges : null;
            this.page.RebuildPage();
        }));
        foreach (var found in bridgesFound ?? [])
            section.Cells.Add(Button(this.l.PairWithFormat(found), () => _ = this.PairAsync(found)));

        var address = new EntryCell { Title = this.l.BridgeAddress, Placeholder = "192.168.1.2", IconSource = Ui.SymbolSource("network", 16, Ui.Secondary) };
        address.Completed += (_, _) =>
        {
            var typed = (address.ValueText ?? "").Trim();
            if (typed.Length > 0)
                _ = this.PairAsync(typed);
        };
        section.Cells.Add(address);
        if (pairMessage != null)
            section.Cells.Add(new LabelCell { Title = pairMessage, IsSelectable = false, TitleColor = Ui.Secondary });
        return section;
    }

    async Task PairAsync(string bridge)
    {
        if (pairing)
            return;
        pairing = true;
        pairMessage = this.l.Pairing;
        this.page.RebuildPage();
        try
        {
            await this.lights.PairHueAsync(bridge);
            pairMessage = null;
            bridgesFound = null;
        }
        catch (HueException ex) when (ex.ErrorType == HueException.LinkButtonNotPressed)
        {
            pairMessage = this.l.PressLinkButton;
        }
        catch (Exception ex) when (ex is HueException or HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            pairMessage = this.l.CouldntPairFormat(ex.Message);
        }
        finally
        {
            pairing = false;
        }
        this.page.RebuildPage();
    }

    TableSection GoveeSection()
    {
        var section = Section(this.l.Govee, this.l.GoveeFooter);
        section.Cells.Add(Switch(this.l.GoveeLights, "lightbulb.fill", Ui.Blue, this.settings.LightsGoveeOn, on => this.settings.LightsGoveeOn = on));
        section.Cells.Add(DebouncedEntry(this.l.GoveeAddresses, String.Join(", ", this.settings.LightsGoveeAddresses), this.l.GoveeAddressesHint, text =>
            this.settings.LightsGoveeAddresses = text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(a => System.Net.IPAddress.TryParse(a, out _))
                .ToList()));
        section.Cells.Add(DebouncedEntry(this.l.GoveeApiKey, this.lights.GoveeApiKey, this.l.Optional, text => this.lights.GoveeApiKey = text));
        return section;
    }

    TableSection LightsSection()
    {
        var known = this.lights.Lights;
        var section = Section(this.l.LightsTitle, known.Count == 0 ? this.l.NoLightsFooter : this.l.LightsFooter);
        var search = Button(this.lights.IsSearching ? this.l.Looking : this.l.FindLights, () => _ = this.lights.SearchAsync());
        search.IsEnabled = !this.lights.IsSearching;
        section.Cells.Add(search);

        var problems = new[] { this.lights.HueProblem is { } hue ? this.l.HueProblemFormat(hue) : null, this.lights.GoveeProblem is { } govee ? this.l.GoveeProblemFormat(govee) : null }
            .Concat(this.lights.GoveeMissing.Select(name => this.l.GoveeMissingFormat(name)))
            .OfType<string>();
        foreach (var problem in problems)
            section.Cells.Add(new LabelCell { Title = problem, IsSelectable = false, TitleColor = Ui.Orange });

        foreach (var light in known)
        {
            var kind = light.ProviderId == HueLightProvider.ProviderId ? this.l.Hue : this.l.Govee;
            var cell = Switch(light.Name, "lightbulb.fill", Ui.Yellow, this.lights.StateOf(light)?.On == true, on => _ = this.TurnAsync(light, on));
            cell.Description = light.Room is { } room ? $"{room} · {kind}" : kind;
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>A light's switch: tried at once, and the page left alone if it fails (the next read puts the switch right).</summary>
    async Task TurnAsync(Light light, bool on)
    {
        try
        {
            await this.lights.SetAsync(light.Key, new LightCommand { On = on });
        }
        catch (InvalidOperationException)
        {
            // Said in the log; the switch goes back with the next read of the lights.
        }
    }
}
