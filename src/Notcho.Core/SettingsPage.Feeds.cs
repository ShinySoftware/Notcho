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
        var section = Section("Social accounts", accounts.Count == 0
            ? "No accounts yet. Pick the network, type a handle and a category of your own (Tech, Friends, News…), then press Return. Each category is a chip on the Social tab."
            : "Each category is a chip on the Social tab, after All. To file an account under another category, remove it and add it again. LinkedIn isn't here: it has no way for apps to read feeds.");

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

        section.Cells.Add(ChoiceCell("Network", "network", Ui.Blue, [(SocialNetwork.Bluesky, "Bluesky"), (SocialNetwork.X, "X")], socialNetwork, n => socialNetwork = n));

        var categories = social.Categories;
        var handle = new EntryCell { Title = "Handle", Placeholder = "e.g. bsky.app or @someone", ValueText = socialHandle, IconSource = Ui.SymbolSource("at", 16, Ui.Secondary) };
        var category = new EntryCell
        {
            Title = "Category",
            Placeholder = categories.Count > 0 ? $"e.g. {String.Join(", ", categories.Take(3))}" : "e.g. Tech",
            ValueText = socialCategory,
            IconSource = Ui.SymbolSource("tag", 16, Ui.Secondary)
        };

        async void Add()
        {
            socialHandle = handle.ValueText ?? "";
            socialCategory = category.ValueText ?? "";
            if (socialHandle.Trim().Length == 0)
                return;
            handle.Description = "Looking up the account…";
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

        section.Cells.Add(Link("Find people on Bluesky", "Search Bluesky for handles to follow, or make an account", "https://bsky.app/search"));
        return section;
    }

    TableSection XTokenSection(SocialService social, Secrets secrets)
    {
        var section = Section("X API", "X has no free way to read posts, so X accounts need a bearer token from an X developer account on a plan that allows reading posts, which X charges for. Each X account is fetched at most every 15 minutes to keep the reads down. Kept in your Keychain, and never in a backup. Bluesky needs nothing.");
        this.AddTokenCells(section, "X", "Bearer token", social.HasXToken, token => secrets.XBearerToken = token);
        section.Cells.Add(Link("Open the X Developer Portal", "Make an app there, then copy its bearer token from Keys and tokens", "https://developer.x.com/en/portal/dashboard"));
        return section;
    }

    // ---------------------------------------------------------------------------------------------
    // Code
    // ---------------------------------------------------------------------------------------------

    TableSection CodeAccountsSection(CodeService code)
    {
        var accounts = code.Accounts;
        var section = Section("Code accounts", accounts.Count == 0
            ? "No accounts yet. Pick where your code lives, type the account and press Return. The Code tab lists its open issues, pull requests and CI builds, and with a token, your notifications inbox."
            : "Each account is a chip on the Code tab, after All, with its open issues, pull requests and CI builds. The Inbox needs a token for the server (below).");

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
        section.Cells.Add(ChoiceCell("Where", "network", Ui.Purple,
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
                Title = "Server",
                Placeholder = CodeSources.DefaultHost(codeProvider) + (codeProvider == CodeProvider.Gitea ? ", or your Gitea / Forgejo" : ", or your own"),
                ValueText = codeHost,
                IconSource = Ui.SymbolSource("network", 16, Ui.Secondary)
            };
            section.Cells.Add(server);
        }

        var (title, example) = codeProvider switch
        {
            CodeProvider.GitLab => ("Group or project", "e.g. gitlab-org or gitlab-org/cli"),
            CodeProvider.AzureDevOps => ("Project", "organisation/project, e.g. contoso/website"),
            CodeProvider.Gitea => ("User or organisation", "e.g. forgejo"),
            _ => ("User or organisation", "e.g. shinyorg")
        };
        var add = new EntryCell { Title = title, Placeholder = example, ValueText = codeText, IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green) };
        async void Add()
        {
            codeText = add.ValueText ?? "";
            codeHost = server?.ValueText ?? "";
            if (codeText.Trim().Length == 0)
                return;
            add.Description = "Looking it up…";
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
        var section = Section("Tokens", "Kept in your Keychain, never in a backup. The row under each opens the page that makes one, with what it needs filled in where the site allows. Azure DevOps reads nothing without one; the others only need one for private repositories and higher rate limits.");
        foreach (var (provider, host) in code.TokenServers(codePendingServer))
        {
            var source = CodeSources.For(provider);
            var name = $"{CodeSources.Name(provider)} ({host})";
            this.AddTokenCells(section, name, $"{CodeSources.Name(provider)} token", code.HasToken(provider, host), token => code.SetToken(provider, host, token));
            section.Cells.Add(Link($"Create a token on {host}", source.TokenHint, source.TokenPage(host)));
        }
        return section;
    }

    // ---------------------------------------------------------------------------------------------
    // Stocks
    // ---------------------------------------------------------------------------------------------

    TableSection StocksSection(StocksService stocks)
    {
        var symbols = stocks.Symbols;
        var section = Section("Stocks", "A row each on the Stocks tab, in this order. Type a symbol as Yahoo Finance writes it (AAPL, SHOP.TO, ^GSPC, BTC-USD, CAD=X) or a company's name, and press Return. Prices may be delayed.");

        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            if (i > 0)
                buttons.Children.Add(Ui.SymbolButton("chevron.up", () => { stocks.Move(symbol, 1); this.Rebuild(); }, 12, Ui.Secondary, "Move up", Ui.Separator));
            if (i < symbols.Count - 1)
                buttons.Children.Add(Ui.SymbolButton("chevron.down", () => { stocks.Move(symbol, -1); this.Rebuild(); }, 12, Ui.Secondary, "Move down", Ui.Separator));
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

        var add = new EntryCell { Title = "Add a symbol", Placeholder = "e.g. MSFT or Shopify", ValueText = stockText, IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green) };
        async void Add()
        {
            stockText = add.ValueText ?? "";
            if (stockText.Trim().Length == 0)
                return;
            add.Description = "Looking it up…";
            stockError = await stocks.AddAsync(stockText);
            if (stockError == null)
                stockText = "";
            this.Rebuild();
        }
        add.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (stockError != null)
            section.Cells.Add(new LabelCell { Title = stockError, IsSelectable = false, TitleColor = Ui.Orange });
        section.Cells.Add(Link("Look up a symbol on Yahoo Finance", "For the exact symbol of a fund, an index or a stock on another exchange", "https://finance.yahoo.com/lookup"));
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
        var button = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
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
                Title = $"{name}: token saved",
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
            Placeholder = placeholder + ", then Return",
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
