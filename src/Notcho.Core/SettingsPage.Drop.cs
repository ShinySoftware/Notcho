using System.Globalization;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

public sealed partial class SettingsPage
{
    /// <summary>
    /// Notcho Drop: who may send files here, the name the others list this one by, where files go, and how it's
    /// doing, updated in place.
    /// </summary>
    TableSection DropSection(AppSettings settings, DropService drop, IFileDialogs dialogs)
    {
        var section = Section(this.l.CategoryDrop, this.l.DropFooter);
        section.Cells.Add(ChoiceCell(this.l.DropReceiving, "dot.radiowaves.left.and.right", Ui.Blue,
            [(DropReceiving.Everyone, this.l.DropEveryone), (DropReceiving.TrustedOnly, this.l.DropTrustedOnly), (DropReceiving.Off, this.l.DropOff)],
            settings.DropReceiving, v => settings.DropReceiving = v));
        section.Cells.Add(this.DebouncedEntry(this.l.DropName, settings.DropName, DropService.ComputerName, name => settings.DropName = name.Trim()));

        var status = new LabelCell { Title = "", Description = "", IconSource = Ui.SymbolSource("paperplane.fill", 16, Ui.Secondary), IsSelectable = false };
        void Show() => status.Title = this.DropStatus(settings, drop);
        Show();
        EventHandler changed = (_, _) => Show();
        drop.Changed += changed;
        status.Unloaded += (_, _) => drop.Changed -= changed;
        section.Cells.Add(status);

        section.Cells.Add(new CommandCell
        {
            Title = this.l.DropSaveTo,
            ValueText = ShortPath(drop.Folder),
            IconSource = Ui.SymbolSource("folder.fill", 16, Ui.Teal),
            Command = new Command(async () =>
            {
                var chosen = await dialogs.PickFolderAsync(this.l.DropSaveTo);
                if (chosen == null)
                    return;
                settings.DropFolder = chosen;
                this.Rebuild();
            })
        });
        if (settings.DropFolder.Length > 0)
            section.Cells.Add(Button(this.l.DropUseDownloads, () =>
            {
                settings.DropFolder = "";
                this.Rebuild();
            }));
        return section;
    }

    /// <summary>The machines whose files come in without asking, each with Remove.</summary>
    TableSection DropTrustedSection(DropService drop)
    {
        var section = Section(this.l.DropTrustedSection, this.l.DropTrustedFooter);
        var trusted = drop.Trusted;
        if (trusted.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = this.l.DropNoTrusted, TitleColor = Ui.Secondary, IsSelectable = false });
            return section;
        }
        foreach (var machine in trusted)
        {
            section.Cells.Add(new CustomCell
            {
                Title = machine.Name,
                Description = this.l.DropTrustedSinceFormat(machine.Trusted.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)),
                IconSource = Ui.SymbolSource("checkmark.seal.fill", 16, Ui.Green),
                IsSelectable = false,
                CustomContent = this.RemoveButton(() => drop.Untrust(machine.Fingerprint))
            });
        }
        return section;
    }

    string DropStatus(AppSettings settings, DropService drop)
    {
        if (settings.DropReceiving == DropReceiving.Off)
            return this.l.DropStatusOff;
        if (drop.Error is { } error)
            return this.l.DropStatusErrorFormat(error);
        if (!drop.IsReceiving)
            return this.l.DropStatusStarting;
        return this.l.DropStatusOnFormat(drop.AdvertisedName ?? drop.Name);
    }

    /// <summary>A folder in the home folder as "~/Downloads".</summary>
    static string ShortPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}
