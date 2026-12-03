using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>
/// Settings ▸ Presentation: what presentation mode does when it starts, each piece put back when it stops. It's
/// started and stopped from the Deck tab's Present button, the Teleprompter's and Keep Awake's, and the deck's
/// Presentation mode key.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>Opens on Presentation: from the Deck tab's button beside Present.</summary>
    internal static void StartOnPresentation() => category = SettingsCategory.Presentation;

    void AddPresentationSections(IList<TableSection> sections, PresentationService presentation, AppSettings settings, DeckService deck, DeckRemote remote)
    {
        sections.Add(this.PresentationModeSection(presentation));
        sections.Add(this.PresentationProfileSection(presentation, settings, deck, remote));
        // Always here, so the monitors are set up right in Settings: picking a size turns resolutions on.
        if (presentation.Displays.IsSupported)
            sections.Add(this.PresentationDisplaysSection(presentation, settings));
    }

    TableSection PresentationModeSection(PresentationService p)
    {
        var section = Section("Presentation Mode", "One switch for everything below, and everything it changed is put back when it stops, or when Notcho quits. Start it from the Deck tab's Present button, the Teleprompter's or Keep Awake's, or the deck's Presentation mode key.");
        section.Cells.Add(Switch(p.IsOn ? "Presenting" : "Presentation mode", "play.rectangle.fill", Ui.Orange, p.IsOn, on =>
        {
            if (on != p.IsOn)
                p.Toggle();
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => this.Rebuild());
        }));
        if (p.IsOn && p.Done.Count > 0)
            section.Cells.Add(new LabelCell { Title = "Done", ValueText = String.Join(" · ", p.Done), IsSelectable = false });
        foreach (var problem in p.IsOn ? p.Problems : [])
            section.Cells.Add(new LabelCell { Title = "Couldn't", ValueText = problem, IsSelectable = false });
        return section;
    }

    TableSection PresentationProfileSection(PresentationService p, AppSettings s, DeckService deck, DeckRemote remote)
    {
        var section = Section("When It Starts", p.IsOn ? "Changes apply the next time it starts." : null);
        void Set(Action change)
        {
            change();
            this.Rebuild();
        }

        section.Cells.Add(Switch("Turn on Remote", "dot.radiowaves.up.forward", Ui.Green, s.PresentRemote, on => Set(() => s.PresentRemote = on)));
        if (p.CanSetAppearance)
        {
            var choices = Enum.GetValues<PresentAppearance>()
                .Select(choice => Chip(choice == PresentAppearance.Leave ? "Leave" : choice.ToString(), () => Set(() => s.PresentAppearance = choice), s.PresentAppearance == choice, Ui.Purple))
                .ToList();
            section.Cells.Add(Captioned("Appearance", ChipRows(choices), "Light or dark for the talk; your own setting (Auto included) comes back after."));
        }
        if (p.CanHideIcons)
            section.Cells.Add(Switch("Hide desktop icons", "eye.slash", Ui.Orange, s.PresentHideIcons, on => Set(() => s.PresentHideIcons = on)));
        if (p.CanHideDock)
            section.Cells.Add(Switch($"Hide the {p.DockName}", "dock.rectangle", Ui.Orange, s.PresentHideDock, on => Set(() => s.PresentHideDock = on)));
        section.Cells.Add(Switch("Keep awake, screen on", "cup.and.saucer.fill", Ui.Yellow, s.PresentKeepAwake, on => Set(() => s.PresentKeepAwake = on)));

        var slides = Switch("Open the slide keys", "square.grid.2x2.fill", Ui.Blue, s.PresentSlideKeys, on => Set(() => s.PresentSlideKeys = on));
        slides.Description = DeckDefaults.PresentationFolderId(deck.Layout) != null
            ? "The deck's Presentation folder opens in the notch: Next, Back, Black, End and the rest."
            : DeckDefaults.CanAddPresentationFolder(deck.Layout, out _)
                ? "The deck's Presentation folder is added when it starts, and opens in the notch."
                : "There's no room on the deck's first page for the Presentation folder. Free a key there.";
        section.Cells.Add(slides);

        var input = remote.Input;
        if (input.IsAvailable)
        {
            input.CheckTrust();
            var phones = Switch("Phones use mouse & keyboard", "keyboard", Ui.Orange, s.PresentPhoneInput, on => Set(() => s.PresentPhoneInput = on));
            phones.Description = !input.IsTrusted
                ? $"The system has to allow Notcho first: {input.TrustLocation}."
                : remote.Devices.All(d => !input.IsAllowed(d.Id))
                    ? "No paired phone has Mouse & keyboard yet: turn it on for one in Settings ▸ Deck ▸ Paired phones."
                    : "Paired phones you've allowed can use the touchpad and keyboard on their Remote page.";
            section.Cells.Add(phones);
            if (s.PresentPhoneInput && !input.IsTrusted)
                section.Cells.Add(Button("Allow Notcho…", () =>
                {
                    input.RequestTrust();
                    this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.Rebuild());
                }));
        }
        return section;
    }

    /// <summary>
    /// Each monitor's sizes laid out to pick from, as the Display tab shows them, with Leave for a monitor the talk
    /// shouldn't touch. The size it has now is marked, so picking it keeps things as they are.
    /// </summary>
    TableSection PresentationDisplaysSection(PresentationService p, AppSettings s)
    {
        var displays = p.Displays;
        displays.RefreshIfStale();
        var section = Section("Resolutions", "Pick each monitor's size for the talk, or Leave it as it is. Set at once when presentation mode starts, with no 15-second check, and put back when it stops. A monitor that isn't connected is skipped until it is.");
        // The switch sits with the monitors it's about.
        section.Cells.Add(Switch("Set resolutions", "display", Ui.Teal, s.PresentDisplays, on =>
        {
            s.PresentDisplays = on;
            this.Rebuild();
        }));
        var monitors = displays.Monitors.Where(m => m.Info.CanChangeResolution).ToList();
        if (monitors.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = displays.IsLoading ? "Reading the monitors…" : "No monitor's resolution can be changed here.", IsSelectable = false });
            return section;
        }
        foreach (var monitor in monitors)
        {
            var mine = s.PresentDisplayModes.FirstOrDefault(m => m.MonitorId == monitor.Info.Id);
            void Pick(DisplayMode? mode)
            {
                s.PresentDisplayModes = PresentationPlan.WithMode(s.PresentDisplayModes, monitor.Info.Id, monitor.Name, mode);
                // A size picked is a size wanted; every monitor left as it is means nothing to set.
                s.PresentDisplays = s.PresentDisplayModes.Count > 0;
                this.Rebuild();
            }
            var chips = new List<View> { Chip("Leave", () => Pick(null), mine == null, Ui.Teal) };
            chips.AddRange(monitor.Modes.Select(mode => Chip(
                DisplayModes.Describe(mode) + (mode.IsCurrent ? " · now" : mode.IsDefault ? " · default" : ""),
                () => Pick(mode),
                mine != null && mine.Mode.SameAs(mode),
                Ui.Teal)));
            var now = monitor.Current is { } current ? $"Now {DisplayModes.Describe(current)}" : null;
            section.Cells.Add(Captioned(monitor.Name, ChipRows(chips), now));
        }
        return section;
    }
}
