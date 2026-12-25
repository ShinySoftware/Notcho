using Notcho.Lighting;
using Notcho.Lighting.Elgato;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;
using Notcho.Lighting.Litra;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Lights: pairing the Hue bridge, Govee and Elgato on the network, Logitech Litra on USB, the lights
/// found, each with a switch to try it, and the lights following the music.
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
    readonly LightsMusicSync music;
    readonly LightsPageLocalized l;
    SettingsPageHost page = null!;
    string shown = "";

    public LightsPage(LightsService lights, LightsSettings settings, LightsMusicSync music, LightsPageLocalized l)
    {
        this.lights = lights;
        this.settings = settings;
        this.music = music;
        this.l = l;
    }

    public override string Id => "Lights";
    public override string Title => this.l.Lights;
    public override string Keywords => this.l.Keywords;
    public override string? Symbol => "lightbulb.fill";
    public override string? Description => this.l.Description;
    // With presenting: a key light is mostly turned on for a talk or a call (presentation mode's lights).
    public override SettingsGroup Group => SettingsGroup.Deck;
    public override int Order => 20;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        this.shown = this.Signature();
        sections.Add(this.HueSection());
        sections.Add(this.GoveeSection());
        sections.Add(this.ElgatoSection());
        if (this.lights.CanUseLitra)
            sections.Add(this.LitraSection());
        sections.Add(this.LightsSection());
        if (this.music.CanSync)
            sections.Add(this.MusicSection());
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.lights.Changed += this.OnChanged;
        this.music.Changed += this.OnChanged;
    }

    public override void Disappearing()
    {
        this.lights.Changed -= this.OnChanged;
        this.music.Changed -= this.OnChanged;
    }

    /// <summary>Built again only when what the page shows changed: not for a setting typed into one of its own boxes.</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        if (this.Signature() != this.shown)
            this.page.RebuildPage();
    }

    string Signature() => String.Join(';',
        this.lights.IsSearching, this.lights.HueBridge, this.lights.HueProblem, this.lights.GoveeProblem, this.lights.ElgatoProblem, this.lights.LitraProblem,
        this.settings.LightsGoveeOn, this.settings.LightsElgatoOn, this.settings.LightsLitraOn, this.music.IsOn, this.music.Problem,
        String.Join(',', this.lights.GoveeMissing),
        String.Join(',', this.lights.Lights.Select(x => x.Key + "=" + this.lights.StateOf(x)?.On)));

    /// <summary>The lights following the music: started and stopped here, on which lights, and how hard.</summary>
    TableSection MusicSection()
    {
        var section = Section(this.l.MusicTitle, this.l.MusicFooter);
        var start = Button(this.music.IsOn ? this.l.StopMusic : this.l.StartMusic, () => _ = this.music.ToggleAsync());
        start.IconSource = Ui.SymbolSource("music.note", 16, Ui.Pink);
        section.Cells.Add(start);
        if (this.music.Problem is { } problem)
            section.Cells.Add(new LabelCell { Title = problem, IsSelectable = false, TitleColor = Ui.Orange });

        var targets = this.lights.Targets(this.l.MusicAllLights);
        var chosen = this.settings.LightsMusicTarget;
        var chips = targets.Select(t => Chip(t.Name, () =>
        {
            this.settings.LightsMusicTarget = t.Key;
            this.page.RebuildPage();
        }, t.Key == chosen, Ui.Pink)).ToList();
        section.Cells.Add(Captioned(this.l.MusicLights, ChipRows(chips)));
        section.Cells.Add(StepperCell(this.l.Intensity, "waveform", Ui.Pink, Math.Round(this.settings.LightsMusicIntensity * 100),
            LightsMusicPlan.MinimumIntensity * 100, 100, 10, "%", v => this.settings.LightsMusicIntensity = v / 100));
        return section;
    }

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

    // The address and key boxes' forms, one a section: saved by Save or Return, never as they're typed (each save looks
    // for the lights again).
    static readonly SettingsForm goveeForm = new();
    static readonly SettingsForm elgatoForm = new();

    TableSection GoveeSection()
    {
        var section = Section(this.l.Govee, this.l.GoveeFooter);
        section.Cells.Add(Switch(this.l.GoveeLights, "lightbulb.fill", Ui.Blue, this.settings.LightsGoveeOn, on => this.settings.LightsGoveeOn = on));
        goveeForm.Begin();
        section.Cells.Add(goveeForm.Entry("addresses", this.l.GoveeAddresses, String.Join(", ", this.settings.LightsGoveeAddresses), this.l.GoveeAddressesHint, text =>
            this.settings.LightsGoveeAddresses = text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(a => System.Net.IPAddress.TryParse(a, out _))
                .ToList()));
        section.Cells.Add(goveeForm.Entry("key", this.l.GoveeApiKey, this.lights.GoveeApiKey, this.l.Optional, text => this.lights.GoveeApiKey = text));
        goveeForm.AddSaveRow(section, this.page.RebuildPage);
        return section;
    }

    TableSection ElgatoSection()
    {
        var section = Section(this.l.Elgato, this.l.ElgatoFooter);
        section.Cells.Add(Switch(this.l.ElgatoLights, "lightbulb.fill", Ui.Blue, this.settings.LightsElgatoOn, on => this.settings.LightsElgatoOn = on));
        elgatoForm.Begin();
        section.Cells.Add(elgatoForm.Entry("addresses", this.l.ElgatoAddresses, String.Join(", ", this.settings.LightsElgatoAddresses), this.l.ElgatoAddressesHint, text =>
            this.settings.LightsElgatoAddresses = text.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()));
        elgatoForm.AddSaveRow(section, this.page.RebuildPage);
        return section;
    }

    /// <summary>Litra on USB: its switch, and on Linux the udev rule it needs to be written to.</summary>
    TableSection LitraSection()
    {
        var section = Section(this.l.Litra, OperatingSystem.IsLinux() ? this.l.LitraLinuxFooter : this.l.LitraFooter);
        section.Cells.Add(Switch(this.l.LitraLights, "lightbulb.fill", Ui.Blue, this.settings.LightsLitraOn, on => this.settings.LightsLitraOn = on));
        return section;
    }

    TableSection LightsSection()
    {
        var known = this.lights.Lights;
        var section = Section(this.l.LightsTitle, known.Count == 0 ? this.l.NoLightsFooter : this.l.LightsFooter);
        var search = Button(this.lights.IsSearching ? this.l.Looking : this.l.FindLights, () => _ = this.lights.SearchAsync());
        search.IsEnabled = !this.lights.IsSearching;
        section.Cells.Add(search);

        var problems = new[]
            {
                this.lights.HueProblem is { } hue ? this.l.HueProblemFormat(hue) : null,
                this.lights.GoveeProblem is { } govee ? this.l.GoveeProblemFormat(govee) : null,
                this.lights.ElgatoProblem is { } elgato ? this.l.ElgatoProblemFormat(elgato) : null,
                this.lights.LitraProblem is { } litra ? this.l.LitraProblemFormat(litra) : null
            }
            .Concat(this.lights.GoveeMissing.Select(name => this.l.GoveeMissingFormat(name)))
            .OfType<string>();
        foreach (var problem in problems)
            section.Cells.Add(new LabelCell { Title = problem, IsSelectable = false, TitleColor = Ui.Orange });

        foreach (var light in known)
        {
            var kind = this.KindOf(light);
            var cell = Switch(light.Name, "lightbulb.fill", Ui.Yellow, this.lights.StateOf(light)?.On == true, on => _ = this.TurnAsync(light, on));
            cell.Description = light.Room is { } room ? $"{room} · {kind}" : kind;
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>Which kind of light it is, said under its name: Hue, Govee, Elgato or Litra, with the model where known.</summary>
    string KindOf(Light light) => light.ProviderId switch
    {
        HueLightProvider.ProviderId => this.l.Hue,
        GoveeLightProvider.ProviderId => this.l.Govee,
        ElgatoLightProvider.ProviderId => light.Model is { } model && model != light.Name ? $"{this.l.Elgato} {model.Replace("Elgato ", "")}" : this.l.Elgato,
        LitraLightProvider.ProviderId => light.Model is { } model && model != light.Name ? $"Logitech {model}" : this.l.Litra,
        _ => light.ProviderId
    };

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
