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
using Microsoft.Maui.Controls.Shapes;

namespace Notcho.Pages;

sealed class PostPage : ChipSettingsPage
{
    readonly ILauncher launcher;
    readonly PostService post;
    readonly PostPageLocalized l;
    SettingsPageHost page = null!;

    public PostPage(PostService post, Notcho.Pages.PostPageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.post = post;
        this.l = l;
    }

    public override string Id => PageId;
    public override string Title => this.l.Post;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override int Order => 120;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // The form first, so it's in view however long the list, and after clicking Edit.
        sections.Add(this.PostPersonSection(this.post));
        sections.Add(this.PostPeopleSection(this.post));
    }
    public const string PageId = "Post";

    // Kept across rebuilds, like the other boxes: who's being changed (null while adding), what the form last
    // held, and why the person couldn't be saved.
    static string? postEditing;
    static PostPerson postBoxes = Empty();
    static string? postError;

    static PostPerson Empty() => new("", "", "", "", "", "", "", "");

    /// <summary>Everyone, each with Edit and Remove.</summary>
    TableSection PostPeopleSection(PostService post)
    {
        var people = post.People;
        var section = Section(this.l.PostPeople, people.Count == 0 ? this.l.PostPeopleEmpty : this.l.PostPeopleFooter);

        foreach (var person in people)
        {
            var editing = person.Alias.Equals(postEditing, StringComparison.OrdinalIgnoreCase);
            var edit = new Button { Text = this.l.PostEdit, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            edit.Clicked += (_, _) =>
            {
                postEditing = person.Alias;
                postBoxes = person;
                postError = null;
                this.page.Rebuild(false);
            };
            var remove = this.RemoveButton(() =>
            {
                post.Remove(person);
                if (person.Alias.Equals(postEditing, StringComparison.OrdinalIgnoreCase))
                    CancelPostEdit();
            });

            section.Cells.Add(new CustomCell
            {
                Title = person.Name,
                Description = Describe(person),
                IconSource = Ui.SymbolSource("at", 16, editing ? Ui.Orange : Ui.Blue),
                IsSelectable = false,
                CustomContent = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { edit, remove } }
            });
        }
        return section;
    }

    /// <summary>
    /// One compact form: the name (the alias follows it), then a box per network, two to a row, and Add, which
    /// empties the form for the next person. LinkedIn and Facebook get the name unless told otherwise, so most people need only
    /// a name and their X and Bluesky handles.
    /// </summary>
    TableSection PostPersonSection(PostService post)
    {
        var editing = postEditing != null;
        var section = Section(editing ? this.l.PostChangeFormat(postEditing!) : this.l.PostAddSomeone, this.l.PostPersonFooter);

        var startName = $"{postBoxes.FirstName} {postBoxes.LastName}".Trim();
        var (nameView, name, _) = FormField(this.l.PostName, Ui.Text, startName, this.l.PostNamePlaceholder, "post-person-name");
        var (aliasView, alias, _) = FormField(this.l.PostAlias, Ui.Text, postBoxes.Alias, "", "post-person-alias");
        // Each network's box can be opened in the browser, to check the handle is the right person's before saving.
        string? Link(PostPlatform platform, string typed) => PostText.ProfileUrl(platform, typed, name.Text);
        var (xView, x, _) = FormField("X", PostTab.Tint(PostPlatform.X), postBoxes.X, "@jonsmith  ·  x.com/jonsmith", "post-person-x", t => Link(PostPlatform.X, t), this.l.PostOpenProfile, this.launcher);
        var (blueskyView, bluesky, _) = FormField("Bluesky", PostTab.Tint(PostPlatform.Bluesky), postBoxes.Bluesky, "jon.bsky.social", "post-person-bluesky", t => Link(PostPlatform.Bluesky, t), this.l.PostOpenProfile, this.launcher);
        var (linkedInView, linkedIn, linkedInLink) = FormField(this.l.PostNameOnFormat("LinkedIn"), PostTab.Tint(PostPlatform.LinkedIn), postBoxes.LinkedIn, this.l.PostSameAsName, "post-person-linkedin", t => Link(PostPlatform.LinkedIn, t), this.l.PostSearchName, this.launcher);
        var (facebookView, facebook, facebookLink) = FormField(this.l.PostNameOnFormat("Facebook"), PostTab.Tint(PostPlatform.Facebook), postBoxes.Facebook, this.l.PostSameAsName, "post-person-facebook", t => Link(PostPlatform.Facebook, t), this.l.PostSearchName, this.launcher);
        var (discordView, discord, _) = FormField("Discord", PostTab.Tint(PostPlatform.Discord), postBoxes.Discord, this.l.PostDiscordPlaceholder, "post-person-discord", t => Link(PostPlatform.Discord, t), this.l.PostOpenProfile, this.launcher);
        // LinkedIn and Facebook search for the name when their boxes are blank, so they follow it.
        name.TextChanged += (_, _) =>
        {
            linkedInLink();
            facebookLink();
        };

        // What a blank alias will be, shown in it as the name is typed. LinkedIn and Facebook just say they'll
        // get the name: the same name in three boxes read as three names to fill in.
        void Follow(string? typed)
        {
            var derived = PostText.AliasFrom(typed ?? "");
            alias.Placeholder = derived.Length > 0 ? "@" + derived : "@Jon";
            // AppKit draws a changed placeholder in the text's colour: the dim one goes back on after each change.
            alias.PlaceholderColor = Colors.Transparent;
            alias.PlaceholderColor = Ui.Tertiary;
        }
        name.TextChanged += (_, e) => Follow(e.NewTextValue);
        Follow(startName);

        // Once per form: the page is rebuilt after a save, and a second click on this one would save its boxes
        // again - as a new person whose alias is now taken, which put everything back in the boxes.
        var saved = false;
        void Save()
        {
            if (saved)
                return;
            saved = true;
            var full = (name.Text ?? "").Trim();
            var (first, last) = PostText.SplitName(full);
            var typedAlias = (alias.Text ?? "").Trim();
            postBoxes = new PostPerson(typedAlias.Length > 0 ? typedAlias : PostText.AliasFrom(full), first, last,
                x.Text ?? "", bluesky.Text ?? "", linkedIn.Text ?? "", facebook.Text ?? "", discord.Text ?? "");
            postError = post.Save(postBoxes, postEditing);
            if (postError == null)
            {
                // Empty for the next person, here as well as in the page that replaces this one.
                CancelPostEdit();
                foreach (var box in new[] { name, alias, x, bluesky, linkedIn, facebook, discord })
                    box.Text = "";
            }
            this.page.RebuildPage();
        }
        // Only the button saves, not Return: on the AppKit head a box sends Completed when it loses focus too, so
        // clicking from one box to the next saved someone half typed, and clicking Add saved them twice.

        var add = new Button { Text = editing ? this.l.PostSaveChanges : this.l.PostAdd, FontSize = 13, Padding = new Thickness(16, 4), BackgroundColor = Ui.Blue, TextColor = Colors.White };
        add.Clicked += (_, _) => Save();
        var buttons = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End };
        if (editing)
        {
            var cancel = new Button { Text = this.l.PostCancel, FontSize = 13, Padding = new Thickness(16, 4) };
            cancel.Clicked += (_, _) =>
            {
                CancelPostEdit();
                this.page.RebuildPage();
            };
            buttons.Children.Add(cancel);
        }
        buttons.Children.Add(add);

        var error = Ui.Label(postError ?? "", 12, color: Ui.Orange);
        error.IsVisible = postError != null;
        error.VerticalOptions = LayoutOptions.Center;

        var form = new Grid
        {
            Padding = new Thickness(14, 12),
            ColumnSpacing = 12,
            RowSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            Children =
            {
                nameView.At(row: 0, column: 0),
                aliasView.At(row: 0, column: 1),
                xView.At(row: 1, column: 0),
                blueskyView.At(row: 1, column: 1),
                linkedInView.At(row: 2, column: 0),
                facebookView.At(row: 2, column: 1),
                discordView.At(row: 3, column: 0),
                error.At(row: 4, column: 0),
                buttons.At(row: 4, column: 1)
            }
        };
        var cell = new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = form };
        // As ChoiceCell's: the row's own tap recognizer would take the links' clicks.
        cell.GestureRecognizers.Clear();
        section.Cells.Add(cell);
        return section;
    }

    static void CancelPostEdit()
    {
        postEditing = null;
        postBoxes = Empty();
        postError = null;
    }

    /// <summary>Their alias, then who they are on each network they've something set for.</summary>
    static string Describe(PostPerson person)
    {
        var parts = new List<string> { "@" + person.Alias };
        var networks = Enum.GetValues<PostPlatform>().Where(p => person.On(p).Length > 0);
        parts.AddRange(networks.Select(p => $"{PostText.Name(p)} {PostText.Mention(person, p)}"));
        return String.Join("  ·  ", parts);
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
