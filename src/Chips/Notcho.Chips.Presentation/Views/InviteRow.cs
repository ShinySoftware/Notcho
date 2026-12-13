using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Views;

/// <summary>
/// The invite screen's choices: its switch, and the displays it covers (Automatic, or any of the connected displays,
/// toggled), as the slide show's Screens rows are. On the audience card in the notch, and in Settings ▸ Presentation.
/// </summary>
sealed class InviteRow
{
    static readonly InviteRowLocalized L = new(Strings.For<InviteRow>());

    // Not static only because its strings are looked up by this type.
    InviteRow()
    {
    }

    /// <param name="width">The room across for the chips.</param>
    /// <param name="changed">After a choice, for a page that isn't built again on <see cref="InviteScreens.Changed"/>.</param>
    public static View Build(InviteScreens invite, double width, Action? changed = null)
    {
        View Chip(string text, Action tapped, bool selected, Color tint, string? symbol = null) => SettingsKit.Chip(text, () =>
        {
            tapped();
            changed?.Invoke();
        }, selected, tint, symbol);

        var displays = invite.Displays;
        var chips = new List<View>
        {
            Chip(invite.IsOn ? L.InviteUp : L.ShowInvite, () => _ = invite.ToggleAsync(), invite.IsOn, Ui.Yellow, "qrcode"),
            Chip(L.Automatic, invite.Automatic, invite.IsAutomatic, Ui.Blue)
        };
        chips.AddRange(displays.Select(d => Chip(L.DisplayFormat(d.Name, Math.Round(d.Frame.Width), Math.Round(d.Frame.Height)),
            () => invite.ToggleDisplay(d.Id), invite.Chosen.Contains(d.Id), Ui.Blue, d.IsBuiltIn ? "laptopcomputer" : "display")));

        var rows = new VerticalStackLayout { Spacing = 4 };
        rows.Children.Add(Ui.Label(L.InviteOnScreens, 12, color: Ui.Secondary));
        rows.Children.Add(ChipRows(chips, width));
        var on = String.Join(", ", invite.Showing.Select(d => d.Name));
        var about = Ui.Label(invite.IsOn ? L.UpOnFormat(on) : L.WouldGoFormat(on), 11, color: Ui.Secondary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        about.MaxLines = 3;
        rows.Children.Add(about);
        return rows;
    }

    /// <summary>Settings ▸ Presentation's Invite screen section: the same choices, and what the invite is.</summary>
    /// <param name="rebuild">Builds the page again, to show a choice made.</param>
    public static TableSection Section(InviteScreens invite, Action rebuild)
    {
        var section = SettingsKit.Section(L.InviteScreen, L.Footer);
        section.Cells.Add(Captioned(L.InviteOnScreens, Build(invite, ChipAreaWidth, rebuild)));
        return section;
    }
}
