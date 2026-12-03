using Notcho.Services;
using Notcho.Views;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>Settings' Social, Code and Stocks categories.</summary>
public sealed partial class SettingsPage
{
    // Kept across rebuilds, like the RSS box: what each box last typed, and why it couldn't be added.
    static SocialNetwork socialNetwork = SocialNetwork.Bluesky;
    static string socialHandle = "";
    static string socialCategory = "";
    static string? socialError;
    static CodeProvider codeProvider = CodeProvider.GitHub;
    static string codeHost = "";
    static string codeText = "";
    static string? codeError;
    /// <summary>An Azure DevOps organisation asked about before it has a token, so the token rows offer one for it.</summary>
    static (CodeProvider, string)? codePendingServer;
    static string stockText = "";
    static string? stockError;

    // ---------------------------------------------------------------------------------------------
    // Social
    // ---------------------------------------------------------------------------------------------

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
            socialHandle = handle.ValueText ?? "";
            socialCategory = category.ValueText ?? "";
            if (socialHandle.Trim().Length == 0)
                return;
            handle.Description = this.l.FeedLookingUpAccount;
            socialError = await social.AddAsync(socialNetwork, socialHandle, socialCategory);
            // The category stays for the next account; the handle is done with.
            if (socialError == null)
                socialHandle = "";
            this.Rebuild();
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

    // ---------------------------------------------------------------------------------------------
    // Code
    // ---------------------------------------------------------------------------------------------

    TableSection CodeAccountsSection(CodeService code)
    {
        var accounts = code.Accounts;
        var section = Section(this.l.FeedCodeAccounts, accounts.Count == 0
            ? this.l.FeedCodeEmpty
            : this.l.FeedCodeFooter);

        foreach (var account in accounts)
        {
            section.Cells.Add(new CustomCell
            {
                Title = account.Display,
                Description = $"{CodeSources.Name(account.Provider)} · {account.Scope}",
                IconSource = Ui.SymbolSource("chevron.left.forwardslash.chevron.right", 16, Ui.Purple),
                IsSelectable = false,
                CustomContent = this.RemoveButton(() => code.Remove(account))
            });
        }

        // Picking another provider builds the page again, for its own boxes and examples.
        section.Cells.Add(ChoiceCell(this.l.FeedWhere, "network", Ui.Purple,
            [(CodeProvider.GitHub, "GitHub"), (CodeProvider.GitLab, "GitLab"), (CodeProvider.AzureDevOps, "Azure DevOps"), (CodeProvider.Gitea, "Gitea")],
            codeProvider,
            p =>
            {
                if (p == codeProvider)
                    return;
                codeProvider = p;
                codeHost = "";
                codeError = null;
                this.Dispatcher.Dispatch(() => this.Rebuild());
            }));

        EntryCell? server = null;
        if (codeProvider is CodeProvider.GitLab or CodeProvider.Gitea)
        {
            server = new EntryCell
            {
                Title = this.l.FeedServer,
                Placeholder = codeProvider == CodeProvider.Gitea ? this.l.FeedServerGiteaFormat(CodeSources.DefaultHost(codeProvider)) : this.l.FeedServerOwnFormat(CodeSources.DefaultHost(codeProvider)),
                ValueText = codeHost,
                IconSource = Ui.SymbolSource("network", 16, Ui.Secondary)
            };
            section.Cells.Add(server);
        }

        var (title, example) = codeProvider switch
        {
            CodeProvider.GitLab => (this.l.FeedGroupOrProject, this.l.FeedGitLabExample),
            CodeProvider.AzureDevOps => (this.l.FeedProject, this.l.FeedAzureExample),
            CodeProvider.Gitea => (this.l.FeedUserOrOrg, this.l.FeedGiteaExample),
            _ => (this.l.FeedUserOrOrg, this.l.FeedGitHubExample)
        };
        var add = new EntryCell { Title = title, Placeholder = example, ValueText = codeText, IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green) };
        async void Add()
        {
            codeText = add.ValueText ?? "";
            codeHost = server?.ValueText ?? "";
            if (codeText.Trim().Length == 0)
                return;
            add.Description = this.l.FeedLookingUp;
            codeError = await code.AddAsync(codeProvider, codeHost, codeText);
            if (codeError == null)
            {
                codeText = "";
                codePendingServer = null;
            }
            else if (codeProvider == CodeProvider.AzureDevOps && AzureDevOpsSource.Split(codeText).Org is { } org)
            {
                // Its first project can't be looked up without a token, so offer the token row for the organisation.
                codePendingServer = (CodeProvider.AzureDevOps, AzureDevOpsSource.OrgHost(org));
            }
            this.Rebuild();
        }
        add.Completed += (_, _) => Add();
        server?.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (codeError != null)
            section.Cells.Add(new LabelCell { Title = codeError, IsSelectable = false, TitleColor = Ui.Orange });
        return section;
    }

    /// <summary>A token row per server the accounts are on, each with a link to the page that makes one.</summary>
    TableSection CodeTokensSection(CodeService code)
    {
        var section = Section(this.l.FeedTokens, this.l.FeedTokensFooter);
        foreach (var (provider, host) in code.TokenServers(codePendingServer))
        {
            var source = CodeSources.For(provider);
            var name = $"{CodeSources.Name(provider)} ({host})";
            this.AddTokenCells(section, name, this.l.FeedProviderTokenFormat(CodeSources.Name(provider)), code.HasToken(provider, host), token => code.SetToken(provider, host, token));
            section.Cells.Add(Link(this.l.FeedCreateTokenFormat(host), source.TokenHint, source.TokenPage(host)));
        }
        return section;
    }

    // ---------------------------------------------------------------------------------------------
    // Stocks
    // ---------------------------------------------------------------------------------------------

    TableSection StocksSection(StocksService stocks)
    {
        var symbols = stocks.Symbols;
        var section = Section(this.l.FeedStocks, this.l.FeedStocksFooter);

        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            if (i > 0)
                buttons.Children.Add(Ui.SymbolButton("chevron.up", () => { stocks.Move(symbol, 1); this.Rebuild(); }, 12, Ui.Secondary, this.l.FeedMoveUp, Ui.Separator));
            if (i < symbols.Count - 1)
                buttons.Children.Add(Ui.SymbolButton("chevron.down", () => { stocks.Move(symbol, -1); this.Rebuild(); }, 12, Ui.Secondary, this.l.FeedMoveDown, Ui.Separator));
            buttons.Children.Add(this.RemoveButton(() => stocks.Remove(symbol)));

            section.Cells.Add(new CustomCell
            {
                Title = symbol,
                Description = stocks.Get(symbol)?.Name ?? "",
                IconSource = Ui.SymbolSource("chart.line.uptrend.xyaxis", 16, Ui.Green),
                IsSelectable = false,
                CustomContent = buttons
            });
        }

        var add = new EntryCell { Title = this.l.FeedAddSymbol, Placeholder = this.l.FeedSymbolPlaceholder, ValueText = stockText, IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green) };
        async void Add()
        {
            stockText = add.ValueText ?? "";
            if (stockText.Trim().Length == 0)
                return;
            add.Description = this.l.FeedLookingUp;
            stockError = await stocks.AddAsync(stockText);
            if (stockError == null)
                stockText = "";
            this.Rebuild();
        }
        add.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (stockError != null)
            section.Cells.Add(new LabelCell { Title = stockError, IsSelectable = false, TitleColor = Ui.Orange });
        section.Cells.Add(Link(this.l.FeedYahooLookup, this.l.FeedYahooLookupNote, "https://finance.yahoo.com/lookup"));
        return section;
    }

    // ---------------------------------------------------------------------------------------------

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
            this.Rebuild();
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
            this.Rebuild();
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
