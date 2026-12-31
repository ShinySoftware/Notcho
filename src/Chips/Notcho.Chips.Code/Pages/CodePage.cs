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
    readonly ILauncher launcher;
    readonly CodeService code;
    readonly CodePageLocalized l;
    SettingsPageHost page = null!;

    public CodePage(CodeService code, Notcho.Pages.CodePageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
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
        // A section per server: its accounts, and the one token they all read with.
        foreach (var (provider, host) in this.Servers())
            sections.Add(this.ServerSection(provider, host));
        sections.Add(this.AddSection());
    }

    // Kept across rebuilds: what the add form last had typed, and why it couldn't be added.
    static CodeProvider codeProvider = CodeProvider.GitHub;
    static string codeHost = "";
    static string codeText = "";
    static string? codeError;
    static bool codeAdding;

    /// <summary>
    /// The servers with accounts, in the order they were first added, and GitHub's when it has a token (its Inbox reads
    /// without an account).
    /// </summary>
    IReadOnlyList<(CodeProvider Provider, string Host)> Servers()
        => this.code.TokenServers()
            .Where(s => this.code.Accounts.Any(a => a.Provider == s.Provider && a.Host == s.Host) || this.code.HasToken(s.Provider, s.Host))
            .ToList();

    /// <summary>One server: each account on it with Remove, then its token (saved, or a box to paste one) and where to make one.</summary>
    TableSection ServerSection(CodeProvider provider, string host)
    {
        var source = CodeSources.For(provider);
        var section = Section($"{CodeSources.Name(provider)} · {host}", $"{source.TokenHint} {this.l.TokenKept}");
        foreach (var account in this.code.Accounts.Where(a => a.Provider == provider && a.Host == host))
        {
            section.Cells.Add(new CustomCell
            {
                Title = account.Display,
                Description = account.Scope,
                IconSource = Ui.SymbolSource("chevron.left.forwardslash.chevron.right", 16, Ui.Purple),
                IsSelectable = false,
                CustomContent = this.RemoveButton(() => this.code.Remove(account))
            });
        }
        var hasToken = this.code.HasToken(provider, host);
        this.AddTokenCells(section, this.l.FeedProviderTokenFormat(CodeSources.Name(provider)), hasToken, token => this.code.SetToken(provider, host, token));
        if (!hasToken)
            section.Cells.Add(Link(this.l.FeedCreateTokenFormat(host), this.l.CreateTokenHint, source.TokenPage(host)));
        return section;
    }

    /// <summary>
    /// The add form, top to bottom as it's filled in: the service, its server where there's a choice, the account, and a
    /// token when the server has none yet, with where to make one beside it; then Add (Return in any box does too).
    /// </summary>
    TableSection AddSection()
    {
        var empty = this.code.Accounts.Count == 0;
        var section = Section(empty ? this.l.AddFirstAccount : this.l.AddAccount, empty ? this.l.FeedCodeEmpty : this.l.FeedCodeFooter);

        // Picking another service builds the page again, for its own boxes and examples.
        section.Cells.Add(ChoiceCell(this.l.Service, "network", Ui.Purple,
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

        var provider = codeProvider;
        Entry? server = null;
        if (provider is CodeProvider.GitLab or CodeProvider.Gitea)
        {
            var placeholder = provider == CodeProvider.Gitea ? this.l.FeedServerGiteaFormat(CodeSources.DefaultHost(provider)) : this.l.FeedServerOwnFormat(CodeSources.DefaultHost(provider));
            server = Field(section, "server.rack", this.l.FeedServer, placeholder, codeHost);
        }

        var (title, example) = provider switch
        {
            CodeProvider.GitLab => (this.l.FeedGroupOrProject, this.l.FeedGitLabExample),
            CodeProvider.AzureDevOps => (this.l.FeedProject, this.l.FeedAzureExample),
            CodeProvider.Gitea => (this.l.FeedUserOrOrg, this.l.FeedGiteaExample),
            _ => (this.l.FeedUserOrOrg, this.l.FeedGitHubExample)
        };
        var account = Field(section, "person.crop.circle", title, example, codeText);

        // The server as the boxes have it now: Azure DevOps's is the organisation typed.
        string Host()
        {
            if (provider == CodeProvider.AzureDevOps)
                return AzureDevOpsSource.Split(account.Text ?? "").Org is { } org ? AzureDevOpsSource.OrgHost(org) : CodeSources.DefaultHost(provider);
            var typed = server?.Text ?? "";
            return CodeSource.CleanHost(typed.Trim().Length > 0 ? typed : CodeSources.DefaultHost(provider));
        }

        // A token box only while the server has none: a server's token is shared by its accounts. Azure DevOps reads
        // nothing without one; for the others it's for private repositories and the Inbox.
        var needsBox = provider == CodeProvider.AzureDevOps || !this.code.HasToken(provider, Host());
        Entry? token = null;
        if (needsBox)
        {
            token = Field(section, "key.fill", this.l.TokenTitle, provider == CodeProvider.AzureDevOps ? this.l.TokenNeeded : this.l.TokenOptional, "");
            token.IsPassword = true;
            // Read when clicked, so it's the server typed by then (an Azure DevOps organisation, a GitLab of your own).
            section.Cells.Add(new CommandCell
            {
                Title = this.l.CreateTokenLink,
                Description = CodeSources.For(provider).TokenHint,
                IconSource = Ui.SymbolSource("arrow.up.right", 16, Ui.Blue),
                Command = new Command(() => TabParts.Open(this.launcher, CodeSources.For(provider).TokenPage(Host())))
            });
        }
        else
        {
            section.Cells.Add(new LabelCell { Title = this.l.UsesSavedTokenFormat(Host()), IconSource = Ui.SymbolSource("key.fill", 16, Ui.Yellow), IsSelectable = false });
        }

        async void Add()
        {
            if (codeAdding)
                return;
            codeText = account.Text ?? "";
            codeHost = server?.Text ?? "";
            if (codeText.Trim().Length == 0)
            {
                codeError = this.l.TypeAccountFirst;
                this.page.RebuildPage();
                return;
            }
            var host = Host();
            var typedToken = token?.Text?.Trim() ?? "";
            var hadToken = this.code.HasToken(provider, host);
            // Saved first so the look-up reads with it; taken back out if the account isn't found, unless one was there.
            if (typedToken.Length > 0)
                this.code.SetToken(provider, host, typedToken);
            codeAdding = true;
            codeError = null;
            this.page.RebuildPage();
            try
            {
                codeError = await this.code.AddAsync(provider, codeHost, codeText);
            }
            finally
            {
                codeAdding = false;
            }
            if (codeError == null)
                codeText = "";
            else if (typedToken.Length > 0 && !hadToken)
                this.code.SetToken(provider, host, null);
            this.page.RebuildPage();
        }
        account.Completed += (_, _) => Add();
        server?.Completed += (_, _) => Add();
        token?.Completed += (_, _) => Add();

        var button = Button(codeAdding ? this.l.FeedLookingUp : this.l.AddButton, Add);
        button.IsEnabled = !codeAdding;
        section.Cells.Add(button);
        if (codeError != null)
            section.Cells.Add(new LabelCell { Title = codeError, IsSelectable = false, TitleColor = Ui.Orange, IconSource = Ui.SymbolSource("exclamationmark.triangle.fill", 16, Ui.Orange) });
        return section;
    }

    /// <summary>
    /// A labelled box across the whole row: an <see cref="EntryCell"/>'s box is too narrow to show an example, which is
    /// most of what says what to type.
    /// </summary>
    static Entry Field(TableSection section, string symbol, string title, string placeholder, string text)
    {
        var box = new Entry
        {
            Text = text,
            Placeholder = placeholder,
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            BackgroundColor = Colors.Transparent,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center
        };
        var label = Ui.Label(title, 13, color: Ui.Text);
        label.VerticalOptions = LayoutOptions.Center;
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(new GridLength(150)), new ColumnDefinition(GridLength.Star) },
                ColumnSpacing = 10,
                Padding = new Thickness(14, 8),
                Children =
                {
                    new Image { Source = Ui.SymbolSource(symbol, 16, Ui.Secondary), WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center },
                    label.At(column: 1),
                    box.At(column: 2)
                }
            }
        });
        return box;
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
    void AddTokenCells(TableSection section, string placeholder, bool saved, Action<string?> save)
    {
        if (saved)
        {
            section.Cells.Add(new CustomCell
            {
                Title = this.l.TokenSaved,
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
