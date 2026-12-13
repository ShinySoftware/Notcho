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

sealed class SocialPage : ChipSettingsPage
{
    readonly SocialService social;
    readonly Secrets secrets;
    readonly SocialPageLocalized l;
    SettingsPageHost page = null!;

    public SocialPage(SocialService social, Secrets secrets, Notcho.Pages.SocialPageLocalized l)
    {
        this.social = social;
        this.secrets = secrets;
        this.l = l;
    }

    public override string Id => "Social";
    public override string Title => this.l.Social;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override int Order => 80;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.SocialAccountsSection(this.social));
        sections.Add(this.XTokenSection(this.social, this.secrets));
    }
    // Kept across rebuilds, like the RSS box: what each box last typed, and why it couldn't be added.
    static SocialNetwork socialNetwork = SocialNetwork.Bluesky;
    static string socialHandle = "";
    static string socialCategory = "";
    static string? socialError;
    // An account being looked up: Return pressed again meanwhile doesn't look it up (and add it) twice.
    static bool adding;

    /// <summary>The Social tab's accounts, each removable, then the network, handle and category boxes to add another.</summary>
    TableSection SocialAccountsSection(SocialService social)
    {
        var accounts = social.Accounts;
        var section = Section(this.l.FeedSocialAccounts, accounts.Count == 0
            ? this.l.FeedSocialEmpty
            : this.l.FeedSocialFooter);

        foreach (var account in accounts)
        {
            var network = account.Network == SocialNetwork.X ? "X" : "Bluesky";
            section.Cells.Add(new CustomCell
            {
                Title = "@" + account.Handle,
                Description = $"{network} · {account.Category}",
                IconSource = Ui.SymbolSource("bubble.left.and.bubble.right.fill", 16, account.Network == SocialNetwork.X ? Ui.Secondary : Ui.Blue),
                IsSelectable = false,
                CustomContent = this.RemoveButton(() => social.Remove(account))
            });
        }

        section.Cells.Add(ChoiceCell(this.l.FeedNetwork, "network", Ui.Blue, [(SocialNetwork.Bluesky, "Bluesky"), (SocialNetwork.X, "X")], socialNetwork, n => socialNetwork = n));

        var categories = social.Categories;
        var handle = new EntryCell { Title = this.l.FeedHandle, Placeholder = this.l.FeedHandlePlaceholder, ValueText = socialHandle, IconSource = Ui.SymbolSource("at", 16, Ui.Secondary) };
        var category = new EntryCell
        {
            Title = this.l.FeedCategory,
            Placeholder = categories.Count > 0 ? this.l.FeedCategoryExampleFormat(String.Join(", ", categories.Take(3))) : this.l.FeedCategoryPlaceholder,
            ValueText = socialCategory,
            IconSource = Ui.SymbolSource("tag", 16, Ui.Secondary)
        };

        async void Add()
        {
            if (adding)
                return;
            socialHandle = handle.ValueText ?? "";
            socialCategory = category.ValueText ?? "";
            if (socialHandle.Trim().Length == 0)
                return;
            adding = true;
            handle.Description = this.l.FeedLookingUpAccount;
            try
            {
                socialError = await social.AddAsync(socialNetwork, socialHandle, socialCategory);
            }
            finally
            {
                adding = false;
            }
            // The category stays for the next account; the handle is done with.
            if (socialError == null)
                socialHandle = "";
            this.page.RebuildPage();
        }
        handle.Completed += (_, _) => Add();
        category.Completed += (_, _) => Add();
        section.Cells.Add(handle);
        section.Cells.Add(category);

        if (socialError != null)
            section.Cells.Add(new LabelCell { Title = socialError, IsSelectable = false, TitleColor = Ui.Orange });

        section.Cells.Add(Link(this.l.FeedFindBluesky, this.l.FeedFindBlueskyNote, "https://bsky.app/search"));
        return section;
    }

    TableSection XTokenSection(SocialService social, Secrets secrets)
    {
        var section = Section(this.l.FeedXApi, this.l.FeedXApiFooter);
        this.AddTokenCells(section, "X", this.l.FeedBearerToken, social.HasXToken, token => secrets.XBearerToken = token);
        section.Cells.Add(Link(this.l.FeedXPortal, this.l.FeedXPortalNote, "https://developer.x.com/en/portal/dashboard"));
        return section;
    }

    /// <summary>A row that opens a page in the browser: where an account or a token is made.</summary>
    static CommandCell Link(string title, string description, string url)
        => new()
        {
            Title = title,
            Description = description,
            IconSource = Ui.SymbolSource("arrow.up.right", 16, Ui.Blue),
            Command = new Command(() => TabParts.Open(url))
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

    /// <summary>
    /// A token: a hidden box to paste it into and Return to save it, or - once saved - that it is, and a
    /// button to remove it. The token itself is never shown again.
    /// </summary>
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
