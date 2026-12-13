using Microsoft.Extensions.Logging;
using Notcho.Deck.Server;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Chips;

/// <summary>Presentation mode turning on Remote, unless it's on already (then it stays on afterwards too).</summary>
sealed class RemotePresentationStep(DeckRemote remote, DeckSettings settings, IDispatcher dispatcher, ILogger<RemotePresentationStep> logger, DeckPresentationStepsLocalized l) : IPresentationStep
{
    bool turnedOn;

    readonly PresentationOption<bool> include = new PresentationOptionStore(() => settings.DeckPresentProfiles, v => settings.DeckPresentProfiles = v)
        .Flag(nameof(DeckSettings.PresentRemote), () => settings.PresentRemote, v => settings.PresentRemote = v);

    public string Id => "deck.remote";
    public int Order => 10;
    public bool CanDo => true;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId];

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? l.TurnsOnRemote : null;

    public void BuildSettings(PresentationSettings page)
        => page.WhenItStarts.Cells.Add(Switch(l.PresentTurnOnRemote, "dot.radiowaves.up.forward", Ui.Green, this.include[page.ProfileId], on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        }));

    public async Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        if (remote.IsOn)
            return;
        this.turnedOn = true;
        report.Did(l.RemoteOn);
        try
        {
            await remote.TurnOnAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't turn on Remote");
        }
        dispatcher.Dispatch(() =>
        {
            if (report.IsCurrent && remote.Status == DeckServerStatus.Failed)
                report.Problem(l.RemoteFailedFormat(remote.Error ?? l.SomethingWentWrong));
        });
    }

    public Task StopAsync(CancellationToken ct)
    {
        var off = this.turnedOn && remote.IsOn;
        this.turnedOn = false;
        return off ? remote.TurnOffAsync() : Task.CompletedTask;
    }

    /// <summary>Remote ends with the app.</summary>
    public void PutBackNow()
    {
    }

    public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// Presentation mode opening the deck's Presentation folder in the notch, added first when it's missing and there's room;
/// afterwards the notch goes back to the folder it showed.
/// </summary>
sealed class SlideKeysPresentationStep(DeckService deck, DeckSettings settings, DeckPresentationStepsLocalized l) : IPresentationStep
{
    bool opened;
    string? folderWas;

    readonly PresentationOption<bool> include = new PresentationOptionStore(() => settings.DeckPresentProfiles, v => settings.DeckPresentProfiles = v)
        .Flag(nameof(DeckSettings.PresentSlideKeys), () => settings.PresentSlideKeys, v => settings.PresentSlideKeys = v);

    public string Id => "deck.slidekeys";
    public int Order => 70;
    public bool CanDo => true;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId];

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? l.OpensSlideKeys : null;

    public void BuildSettings(PresentationSettings page)
    {
        var slides = Switch(l.PresentSlideKeys, "square.grid.2x2.fill", Ui.Blue, this.include[page.ProfileId], on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        });
        slides.Description = DeckDefaults.PresentationFolderId(deck.Layout) != null
            ? l.PresentSlideKeysReady
            : DeckDefaults.CanAddPresentationFolder(deck.Layout, out _)
                ? l.PresentSlideKeysAdded
                : l.PresentSlideKeysNoRoom;
        page.WhenItStarts.Cells.Add(slides);
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        var was = deck.NotchFolderId;
        var folder = DeckDefaults.PresentationFolderId(deck.Layout);
        if (folder == null && DeckDefaults.CanAddPresentationFolder(deck.Layout, out var slot))
        {
            deck.Save(DeckDefaults.AddPresentationFolder(deck.Layout, deck.Catalog, slot));
            folder = DeckDefaults.PresentationFolderId(deck.Layout);
        }
        if (folder == null)
        {
            report.Problem(l.NoRoomForSlideKeys);
            return Task.CompletedTask;
        }
        deck.OpenNotchFolder(folder);
        report.Did(l.SlideKeysOpen);
        this.opened = true;
        this.folderWas = was;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (this.opened)
            deck.OpenNotchFolder(this.folderWas);
        this.opened = false;
        return Task.CompletedTask;
    }

    public void PutBackNow()
    {
    }

    public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// Presentation mode letting phones use the mouse and keyboard, and saying when none can (no permission, or no paired phone
/// allowed). What it turned on is written down first, so a Notcho that quit too soon turns it off at the next start.
/// </summary>
sealed class PhoneInputPresentationStep(DeckRemote remote, DeckSettings settings, DeckPresentationStepsLocalized l) : IPresentationStep
{
    bool turnedOn;

    /// <summary>In a store of its own, never backed up or synced: letting a phone at the mouse is only ever this computer's choice.</summary>
    readonly PresentationOption<bool> include = new PresentationOptionStore(() => settings.DeckPresentProfilesLocal, v => settings.DeckPresentProfilesLocal = v)
        .Flag(nameof(DeckSettings.PresentPhoneInput), () => settings.PresentPhoneInput, v => settings.PresentPhoneInput = v);

    public string Id => "deck.phoneinput";
    public int Order => 80;
    public bool CanDo => remote.Input.IsAvailable;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId] && remote.Input.IsAvailable;

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? l.LetsPhonesInput : null;

    public void BuildSettings(PresentationSettings page)
    {
        var input = remote.Input;
        input.CheckTrust();
        var included = this.include[page.ProfileId];
        var phones = Switch(l.PresentPhoneInput, "keyboard", Ui.Orange, included, on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        });
        phones.Description = !input.IsTrusted
            ? l.PresentAllowFirstFormat(input.TrustLocation ?? "")
            : remote.Devices.All(d => !input.IsAllowed(d.Id))
                ? l.PresentNoPhoneAllowed
                : l.PresentPhonesAllowed;
        page.WhenItStarts.Cells.Add(phones);
        if (included && !input.IsTrusted)
            page.WhenItStarts.Cells.Add(Button(l.PresentAllowNotcho, () =>
            {
                input.RequestTrust();
                page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), page.Rebuild);
            }));
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        if (!settings.DeckInputEnabled)
        {
            settings.DeckInputEnabled = true;
            settings.PresentRestoreInput = true;
            this.turnedOn = true;
            report.Did(l.PhonesHaveInput);
        }
        var input = remote.Input;
        input.CheckTrust();
        if (!input.IsTrusted)
            report.Problem(l.NeedsAccessibility);
        else if (remote.Devices.Count > 0 && remote.Devices.All(d => !input.IsAllowed(d.Id)))
            report.Problem(l.NoPhoneHasInput);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (this.turnedOn && settings.DeckInputEnabled)
            settings.DeckInputEnabled = false;
        settings.PresentRestoreInput = false;
        this.turnedOn = false;
        return Task.CompletedTask;
    }

    public void PutBackNow() => this.PutBack();

    public Task PutBackLeftoversAsync(CancellationToken ct)
    {
        this.PutBack();
        return Task.CompletedTask;
    }

    void PutBack()
    {
        if (!settings.PresentRestoreInput)
            return;
        settings.DeckInputEnabled = false;
        settings.PresentRestoreInput = false;
    }
}
