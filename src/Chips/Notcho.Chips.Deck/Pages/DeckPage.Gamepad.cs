using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

// Settings ▸ Deck ▸ Game controllers: paired phones as controllers, who's playing, and on a Mac what each player's buttons press.
public sealed partial class DeckPage
{
    TableSection DeckGamepadSection(DeckRemote remote, DeckSettings settings, IDeckLauncher launcher)
    {
        var pads = remote.Gamepads;
        var keys = pads.PlatformKind == VirtualGamepadKind.Keys;
        var section = Section(this.l.GamepadTitle, keys ? this.l.GamepadKeysFooter : this.l.GamepadFooter);
        section.Cells.Add(Switch(this.l.GamepadLetPhones, "gamecontroller.fill", Ui.Purple, settings.DeckGamepadsEnabled, on => settings.DeckGamepadsEnabled = on));

        if (pads.NeedsTrust)
        {
            section.Cells.Add(new LabelCell { Title = this.l.DeckPermission, ValueText = this.l.DeckNotAllowed, Description = this.l.GamepadTrustNote, IsSelectable = false });
            section.Cells.Add(Button(this.l.DeckAllowNotcho, () =>
            {
                pads.RequestTrust();
                this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                {
                    pads.CheckAccess();
                    this.page.RebuildPage();
                });
            }));
        }
        else if (pads.Problem is { } problem)
        {
            section.Cells.Add(new LabelCell { Title = this.l.DeckStatus, ValueText = problem, IsSelectable = false });
            if (pads.ProblemLink is { } link && Uri.TryCreate(link, UriKind.Absolute, out var url))
                section.Cells.Add(Button(this.l.GamepadGetDriver, () => launcher.OpenUrl(url)));
            section.Cells.Add(Button(this.l.GamepadCheckAgain, () =>
            {
                pads.CheckAccess();
                this.page.RebuildPage();
            }));
        }

        // Kept to be filled in again as phones join and leave (see OnPlayersChanged), without rebuilding the page.
        this.playingCell = new LabelCell { Title = this.l.GamepadPlaying, ValueText = this.PlayingText(), IsSelectable = false };
        section.Cells.Add(this.playingCell);

        if (keys)
        {
            for (var player = 1; player <= GamepadRoutes.MaxPlayers; player++)
            {
                var number = player;
                var entry = deckForm.Entry($"gamepad{number}", this.l.GamepadKeysFormat(number), settings.GamepadKeys(number), GamepadKeyMap.Player1, text => settings.SetGamepadKeys(number, text));
                section.Cells.Add(entry);
            }
            deckForm.AddSaveRow(section, this.page.RebuildPage);
            section.Cells.Add(Button(this.l.GamepadResetKeys, () =>
            {
                for (var player = 1; player <= GamepadRoutes.MaxPlayers; player++)
                    settings.SetGamepadKeys(player, GamepadKeyMap.DefaultFor(player));
                this.page.RebuildPage();
            }));
        }
        return section;
    }

    string PlayingText()
    {
        var names = this.remote.Devices.ToDictionary(d => d.Id, d => d.Name);
        var playing = this.remote.Gamepads.Players;
        return playing.Count == 0
            ? this.l.GamepadNobody
            : String.Join(" · ", playing.Select(p => this.l.GamepadPlayerFormat(p.Player, names.TryGetValue(p.DeviceId, out var name) ? name : "?")));
    }

    /// <summary>Someone joined or left while the page is open (on the main thread).</summary>
    void OnPlayersChanged(object? sender, EventArgs e)
    {
        if (this.playingCell is { } cell)
            cell.ValueText = this.PlayingText();
    }
}
