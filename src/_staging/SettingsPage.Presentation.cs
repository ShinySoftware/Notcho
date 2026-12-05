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
        var section = Section(this.l.PresentModeTitle, this.l.PresentModeFooter);
        section.Cells.Add(Switch(p.IsOn ? this.l.PresentPresenting : this.l.PresentModeSwitch, "play.rectangle.fill", Ui.Orange, p.IsOn, on =>
        {
            if (on != p.IsOn)
                p.Toggle();
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () => this.Rebuild());
        }));
        if (p.IsOn && p.Done.Count > 0)
            section.Cells.Add(new LabelCell { Title = this.l.PresentDone, ValueText = String.Join(" · ", p.Done), IsSelectable = false });
        foreach (var problem in p.IsOn ? p.Problems : [])
            section.Cells.Add(new LabelCell { Title = this.l.PresentCouldnt, ValueText = problem, IsSelectable = false });
        return section;
    }

    TableSection PresentationProfileSection(PresentationService p, AppSettings s, DeckService deck, DeckRemote remote)
    {
        var section = Section(this.l.PresentWhenItStarts, p.IsOn ? this.l.PresentNextTime : null);
        void Set(Action change)
        {
            change();
            this.Rebuild();
        }

        section.Cells.Add(Switch(this.l.PresentTurnOnRemote, "dot.radiowaves.up.forward", Ui.Green, s.PresentRemote, on => Set(() => s.PresentRemote = on)));
        if (p.CanSetAppearance)
        {
            var choices = Enum.GetValues<PresentAppearance>()
                .Select(choice => Chip(choice switch { PresentAppearance.Light => this.l.PresentLight, PresentAppearance.Dark => this.l.PresentDark, _ => this.l.PresentLeave }, () => Set(() => s.PresentAppearance = choice), s.PresentAppearance == choice, Ui.Purple))
                .ToList();
            section.Cells.Add(Captioned(this.l.PresentAppearance, ChipRows(choices), this.l.PresentAppearanceNote));
        }
        if (p.CanHideIcons)
            section.Cells.Add(Switch(this.l.PresentHideIcons, "eye.slash", Ui.Orange, s.PresentHideIcons, on => Set(() => s.PresentHideIcons = on)));
        if (p.CanHideDock)
            section.Cells.Add(Switch(this.HideDockTitle(p.DockName), "dock.rectangle", Ui.Orange, s.PresentHideDock, on => Set(() => s.PresentHideDock = on)));
        if (p.CanSetFocus)
            this.AddFocusCells(section, p, s, Set);
        section.Cells.Add(Switch(this.l.PresentKeepAwake, "cup.and.saucer.fill", Ui.Yellow, s.PresentKeepAwake, on => Set(() => s.PresentKeepAwake = on)));

        var slides = Switch(this.l.PresentSlideKeys, "square.grid.2x2.fill", Ui.Blue, s.PresentSlideKeys, on => Set(() => s.PresentSlideKeys = on));
        slides.Description = DeckDefaults.PresentationFolderId(deck.Layout) != null
            ? this.l.PresentSlideKeysReady
            : DeckDefaults.CanAddPresentationFolder(deck.Layout, out _)
                ? this.l.PresentSlideKeysAdded
                : this.l.PresentSlideKeysNoRoom;
        section.Cells.Add(slides);

        var input = remote.Input;
        if (input.IsAvailable)
        {
            input.CheckTrust();
            var phones = Switch(this.l.PresentPhoneInput, "keyboard", Ui.Orange, s.PresentPhoneInput, on => Set(() => s.PresentPhoneInput = on));
            phones.Description = !input.IsTrusted
                ? this.l.PresentAllowFirstFormat(input.TrustLocation ?? "")
                : remote.Devices.All(d => !input.IsAllowed(d.Id))
                    ? this.l.PresentNoPhoneAllowed
                    : this.l.PresentPhonesAllowed;
            section.Cells.Add(phones);
            if (s.PresentPhoneInput && !input.IsTrusted)
                section.Cells.Add(Button(this.l.PresentAllowNotcho, () =>
                {
                    input.RequestTrust();
                    this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.Rebuild());
                }));
        }
        return section;
    }

    /// <summary>
    /// Focus (Do Not Disturb on GNOME). On a Mac it's two shortcuts the user makes in Shortcuts: until both are
    /// there, it says so, and once it's switched on there's a button for each missing one that opens Shortcuts on it.
    /// </summary>
    void AddFocusCells(TableSection section, PresentationService p, AppSettings s, Action<Action> set)
    {
        var dnd = p.FocusKind == DesktopFocus.DoNotDisturb;
        var missing = p.FocusShortcutsMissing;
        var focus = Switch(dnd ? this.l.PresentDoNotDisturb : this.l.PresentFocus, "moon.fill", Ui.Purple, s.PresentFocus, on => set(() => s.PresentFocus = on));
        focus.Description = dnd
            ? this.l.PresentDoNotDisturbNote
            : missing.Count > 0 ? this.l.PresentFocusSetUp : this.l.PresentFocusReady;
        section.Cells.Add(focus);

        var buttons = s.PresentFocus ? missing : [];
        foreach (var name in buttons)
        {
            section.Cells.Add(Button(this.l.PresentMakeShortcutFormat(name), () =>
            {
                p.MakeFocusShortcut(name);
                this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.Rebuild());
            }));
        }
    }

    /// <summary>
    /// Each monitor's sizes laid out to pick from, as the Display tab shows them, with Leave for a monitor the talk
    /// shouldn't touch. The size it has now is marked, so picking it keeps things as they are.
    /// </summary>
    TableSection PresentationDisplaysSection(PresentationService p, AppSettings s)
    {
        var displays = p.Displays;
        displays.RefreshIfStale();
        var section = Section(this.l.PresentResolutions, this.l.PresentResolutionsFooter);
        // The switch sits with the monitors it's about.
        section.Cells.Add(Switch(this.l.PresentSetResolutions, "display", Ui.Teal, s.PresentDisplays, on =>
        {
            s.PresentDisplays = on;
            this.Rebuild();
        }));
        var monitors = displays.Monitors.Where(m => m.Info.CanChangeResolution).ToList();
        if (monitors.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = displays.IsLoading ? this.l.PresentReadingMonitors : this.l.PresentNoMonitor, IsSelectable = false });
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
            var chips = new List<View> { Chip(this.l.PresentLeave, () => Pick(null), mine == null, Ui.Teal) };
            chips.AddRange(monitor.Modes.Select(mode => Chip(
                mode.IsCurrent ? this.l.PresentModeNowFormat(DisplayModes.Describe(mode)) : mode.IsDefault ? this.l.PresentModeDefaultFormat(DisplayModes.Describe(mode)) : DisplayModes.Describe(mode),
                () => Pick(mode),
                mine != null && mine.Mode.SameAs(mode),
                Ui.Teal)));
            var now = monitor.Current is { } current ? this.l.PresentNowSizeFormat(DisplayModes.Describe(current)) : null;
            section.Cells.Add(Captioned(monitor.Name, ChipRows(chips), now));
        }
        return section;
    }

    /// <summary>"Hide the Dock" in words for each platform's name for it (Dock, taskbar, dock, panel).</summary>
    string HideDockTitle(string dockName) => dockName switch
    {
        "Dock" => this.l.PresentHideMacDock,
        "taskbar" => this.l.PresentHideTaskbar,
        "dock" => this.l.PresentHideLinuxDock,
        "panel" => this.l.PresentHidePanel,
        _ => this.l.PresentHideOtherFormat(dockName)
    };
}
