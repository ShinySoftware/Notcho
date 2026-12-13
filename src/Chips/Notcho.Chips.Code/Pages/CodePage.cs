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

sealed class CodePage : ChipSettingsPage
{
    readonly CodeService code;
    readonly CodePageLocalized l;
    SettingsPageHost page = null!;

    public CodePage(CodeService code, Notcho.Pages.CodePageLocalized l)
    {
        this.code = code;
        this.l = l;
    }

    public override string Id => "Code";
    public override string Title => this.l.Code;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override int Order => 90;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.CodeAccountsSection(this.code));
        sections.Add(this.CodeTokensSection(this.code));
    }
    // Kept across rebuilds, like the RSS box: what each box last typed, and why it couldn't be added.
    static CodeProvider codeProvider = CodeProvider.GitHub;
    static string codeHost = "";
    static string codeText = "";
    static string? codeError;
    /// <summary>An Azure DevOps organisation asked about before it has a token, so the token rows offer one for it.</summary>
    static (CodeProvider, string)? codePendingServer;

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
                this.page.Dispatcher.Dispatch(() => this.page.RebuildPage());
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
            this.page.RebuildPage();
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
