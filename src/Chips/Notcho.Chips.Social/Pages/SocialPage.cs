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
    readonly ILauncher launcher;
    readonly SocialService social;
    readonly Secrets secrets;
    readonly SocialPageLocalized l;
    SettingsPageHost page = null!;

    public SocialPage(SocialService social, Secrets secrets, Notcho.Pages.SocialPageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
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
    // Kept across rebuilds, like the other boxes: the network picked, what each box last held, and why the account
    // couldn't be added.
    static SocialNetwork socialNetwork = SocialNetwork.Bluesky;
    static string socialHandle = "";
    static string socialCategory = "";
    static string? socialError;
    // An account being looked up: Add clicked again meanwhile doesn't look it up (and add it) twice.
    static bool adding;

    /// <summary>
    /// The Social tab's accounts, each with its page and Remove, then the network and a compact form to add another:
    /// the handle (with its page, to check it's the right one before adding), the category and Add.
    /// </summary>
    TableSection SocialAccountsSection(SocialService social)
    {
        var accounts = social.Accounts;
        var section = Section(this.l.FeedSocialAccounts, accounts.Count == 0
            ? this.l.FeedSocialEmpty
            : this.l.FeedSocialFooter);

        foreach (var account in accounts)
        {
            var network = account.Network == SocialNetwork.X ? "X" : "Bluesky";
            var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            if (SocialService.ProfileUrl(account.Network, account.Handle) is { } url)
            {
                var open = Ui.SymbolButton("arrow.up.right", () => TabParts.Open(this.launcher, url), 12, Ui.Blue, this.l.FeedOpenProfile);
                ToolTipProperties.SetText(open, this.l.FeedOpenProfile);
                buttons.Children.Add(open);
            }
            buttons.Children.Add(this.RemoveButton(() => social.Remove(account)));
            section.Cells.Add(new CustomCell
            {
                Title = "@" + account.Handle,
                Description = $"{network} · {account.Category}",
                IconSource = Ui.SymbolSource("bubble.left.and.bubble.right.fill", 16, account.Network == SocialNetwork.X ? Ui.Secondary : Ui.Blue),
                IsSelectable = false,
                CustomContent = buttons
            });
        }

        section.Cells.Add(this.AddAccountForm(social));
        section.Cells.Add(Link(this.l.FeedFindBluesky, this.l.FeedFindBlueskyNote, "https://bsky.app/search"));
        return section;
    }

    /// <summary>
    /// The network's pills, the handle and category side by side, and Add, which looks the account up and adds it. Only
    /// the button adds, not Return: on the AppKit head a box sends Completed when it loses focus too, so moving from the
    /// handle to the category added an account half typed.
    /// </summary>
    CustomCell AddAccountForm(SocialService social)
    {
        var categories = social.Categories;
        var categoryHint = categories.Count > 0 ? this.l.FeedCategoryExampleFormat(String.Join(", ", categories.Take(3))) : this.l.FeedCategoryPlaceholder;
        // The handle's page follows the network picked as well as what's typed.
        var (handleView, handle, relink) = FormField(this.l.FeedHandle, Ui.Text, socialHandle, this.l.FeedHandlePlaceholder, "social-add-handle",
            typed => SocialService.ProfileUrl(socialNetwork, typed), this.l.FeedOpenProfile, this.launcher);
        var (categoryView, category, _) = FormField(this.l.FeedCategory, Ui.Text, socialCategory, categoryHint, "social-add-category");

        var pills = ChoicePills([(SocialNetwork.Bluesky, "Bluesky"), (SocialNetwork.X, "X")], socialNetwork, n =>
        {
            socialNetwork = n;
            relink();
        });
        pills.HorizontalOptions = LayoutOptions.Start;
        var networkRow = new HorizontalStackLayout
        {
            Spacing = 10,
            Children = { Ui.Label(this.l.FeedNetwork, 11, bold: true, color: Ui.Secondary).CenteredVertically(), pills }
        };

        var add = new Button { Text = adding ? this.l.FeedLookingUp : this.l.FeedAdd, IsEnabled = !adding, FontSize = 13, Padding = new Thickness(16, 4), BackgroundColor = Ui.Blue, TextColor = Colors.White, HorizontalOptions = LayoutOptions.End };
        var error = Ui.Label(socialError ?? "", 12, color: Ui.Orange);
        error.IsVisible = socialError != null;
        error.MaxLines = 3;
        error.LineBreakMode = LineBreakMode.WordWrap;
        error.VerticalOptions = LayoutOptions.Center;

        async void Add()
        {
            if (adding)
                return;
            socialHandle = handle.Text ?? "";
            socialCategory = category.Text ?? "";
            if (socialHandle.Trim().Length == 0)
                return;
            adding = true;
            add.Text = this.l.FeedLookingUp;
            add.IsEnabled = false;
            error.IsVisible = false;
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
        add.Clicked += (_, _) => Add();

        var form = new Grid
        {
            Padding = new Thickness(14, 12),
            ColumnSpacing = 12,
            RowSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            Children =
            {
                networkRow.At(row: 0, column: 0, columnSpan: 2),
                handleView.At(row: 1, column: 0),
                categoryView.At(row: 1, column: 1),
                error.At(row: 2, column: 0),
                add.At(row: 2, column: 1)
            }
        };
        var cell = new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = form };
        // As ChoiceCell's: the row's own tap recognizer would take the pills' and the link's clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    TableSection XTokenSection(SocialService social, Secrets secrets)
    {
        var section = Section(this.l.FeedXApi, this.l.FeedXApiFooter);
        this.AddTokenCells(section, "X", this.l.FeedBearerToken, social.HasXToken, token => secrets.XBearerToken = token);
        section.Cells.Add(Link(this.l.FeedXPortal, this.l.FeedXPortalNote, "https://developer.x.com/en/portal/dashboard"));
        return section;
    }

    /// <summary>A row that opens a page in the browser: where an account or a token is made.</summary>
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
