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

namespace Notcho.Pages;

sealed class TranslationPage : ChipSettingsPage
{
    readonly ILauncher launcher;
    readonly Secrets secrets;
    readonly TranslationSettings settings;
    readonly TranslationService translation;
    readonly TranslationPageLocalized l;
    SettingsPageHost page = null!;

    public TranslationPage(Secrets secrets, TranslationSettings settings, TranslationService translation, Notcho.Pages.TranslationPageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.secrets = secrets;
        this.settings = settings;
        this.translation = translation;
        this.l = l;
    }

    public override string Id => "Translation";
    public override string Title => this.l.Translation;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Voice;
    public override int Order => 110;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        if (this.translation.HasAi)
            sections.Add(this.AiSection());
        sections.Add(this.TranslationSection(this.secrets));
    }

    /// <summary>AI on or off; dimmed until the Assistant has a service, with a row that goes to set one up.</summary>
    TableSection AiSection()
    {
        var ready = this.translation.IsAiReady;
        var section = Section(this.l.AiTitle, this.l.AiFooter);
        var use = Switch(this.l.UseAi, "sparkles", ready ? Ui.Teal : Ui.Tertiary, ready && this.settings.TranslationUsesAi, on => this.settings.TranslationUsesAi = on);
        section.Cells.Add(use);
        if (!ready)
        {
            use.Opacity = 0.4;
            use.InputTransparent = true;
            section.Cells.Add(new CommandCell
            {
                Title = this.l.SetUpAi,
                Description = this.l.SetUpAiNote,
                IconSource = Ui.SymbolSource("gearshape.fill", 16, Ui.Blue),
                Command = new Command(() => this.page.ShowPage(TranslationChip.AssistantPage))
            });
        }
        return section;
    }

    TableSection TranslationSection(Secrets secrets)
    {
        var section = Section(this.l.Translation, this.l.TranslationFooter);
        this.AddTokenCells(section, "DeepL", this.l.DeepLKey, secrets.DeepLKey != null, key => secrets.DeepLKey = key);
        section.Cells.Add(Link(this.l.GetDeepLKey, this.l.GetDeepLKeyNote, "https://www.deepl.com/pro-api"));
        return section;
    }

    CommandCell Link(string title, string description, string url)
        => new()
        {
            Title = title,
            Description = description,
            IconSource = Ui.SymbolSource("arrow.up.right", 16, Ui.Blue),
            Command = new Command(() => TabParts.Open(this.launcher, url))
        };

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

    void AddTokenCells(TableSection section, string name, string placeholder, bool saved, Action<string?> save)
    {
        if (saved)
        {
            section.Cells.Add(new CustomCell
            {
                Title = this.l.FeedTokenSavedFormat(name),
                IconSource = Ui.SymbolSource("key.fill", 16, Ui.Yellow),
                IsSelectable = false,
                CustomContent = this.RemoveButton(() => save(null))
            });
            return;
        }

        var box = new Entry
        {
            IsPassword = true,
            BackgroundColor = Colors.Transparent,
            Placeholder = this.l.FeedTokenPlaceholderFormat(placeholder),
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center
        };
        box.Completed += (_, _) =>
        {
            if (String.IsNullOrWhiteSpace(box.Text))
                return;
            save(box.Text);
            this.page.RebuildPage();
        };
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
                ColumnSpacing = 10,
                Padding = new Thickness(14, 8),
                Children =
                {
                    new Image { Source = Ui.SymbolSource("key.fill", 16, Ui.Secondary), WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center },
                    box.At(column: 1)
                }
            }
        });
    }
}
