using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;
using System.Globalization;

namespace Notcho.Pages;

sealed class DropPage : ChipSettingsPage
{
    readonly DropSettings settings;
    readonly DropService drop;
    readonly IFileDialogs dialogs;
    readonly DropPageLocalized l;
    SettingsPageHost page = null!;
    /// <summary>The name box's form: saved by Save or Return, never as it's typed.</summary>
    static readonly SettingsForm form = new();
    // The status row on the page now, updated in place while the page is shown.
    LabelCell? status;

    public DropPage(DropSettings settings, DropService drop, IFileDialogs dialogs, Notcho.Pages.DropPageLocalized l)
    {
        this.settings = settings;
        this.drop = drop;
        this.dialogs = dialogs;
        this.l = l;
    }

    public override string Id => "Drop";
    public override string Title => this.l.CategoryDrop;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Computers;
    public override int Order => 170;
    public override bool IsShown => this.drop.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.DropSection(this.settings, this.drop, this.dialogs));
        sections.Add(this.DropTrustedSection(this.drop));
    }

    // Listening while the page is shown, not until the row's Unloaded, which the macOS head doesn't promise.
    public override void Appearing(SettingsPageHost page)
    {
        this.drop.Changed += this.OnDropChanged;
        // Anything that changed while it was away.
        this.OnDropChanged(this, EventArgs.Empty);
    }

    public override void Disappearing() => this.drop.Changed -= this.OnDropChanged;

    void OnDropChanged(object? sender, EventArgs e)
    {
        if (this.status is { } status)
            status.Title = this.DropStatus(this.settings, this.drop);
    }

    /// <summary>
    /// Notcho Drop: who may send files here, the name the others list this one by, where files go, and how it's
    /// doing, updated in place.
    /// </summary>
    TableSection DropSection(DropSettings settings, DropService drop, IFileDialogs dialogs)
    {
        var section = Section(this.l.CategoryDrop, this.l.DropFooter);
        section.Cells.Add(ChoiceCell(this.l.DropReceiving, "dot.radiowaves.left.and.right", Ui.Blue,
            [(DropReceiving.Everyone, this.l.DropEveryone), (DropReceiving.TrustedOnly, this.l.DropTrustedOnly), (DropReceiving.Off, this.l.DropOff)],
            settings.DropReceiving, v => settings.DropReceiving = v));
        form.Begin();
        section.Cells.Add(form.Entry("name", this.l.DropName, settings.DropName, DropService.ComputerName, name => settings.DropName = name));
        form.AddSaveRow(section, this.page.RebuildPage);

        var status = new LabelCell { Title = this.DropStatus(settings, drop), Description = "", IconSource = Ui.SymbolSource("paperplane.fill", 16, Ui.Secondary), IsSelectable = false };
        this.status = status;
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
                this.page.RebuildPage();
            })
        });
        if (settings.DropFolder.Length > 0)
            section.Cells.Add(Button(this.l.DropUseDownloads, () =>
            {
                settings.DropFolder = "";
                this.page.RebuildPage();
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

    string DropStatus(DropSettings settings, DropService drop)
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

    Button RemoveButton(Action remove)
    {
        var button = new Button { Text = this.l.FeedRemove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) =>
        {
            remove();
            this.page.RebuildPage();
        };
        return button;
    }
}
