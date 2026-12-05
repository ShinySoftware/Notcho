using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>Settings' Post category: the people a post can mention, and who they are on each network.</summary>
public sealed partial class SettingsPage
{
    // Kept across rebuilds, like the other boxes: who's being changed (null while adding), what the form last
    // held, and why the person couldn't be saved.
    static string? postEditing;
    static PostPerson postBoxes = Empty();
    static string? postError;

    /// <summary>The next Settings page opens on Post: from the Post tab's People button.</summary>
    internal static void StartOnPost() => category = SettingsCategory.Post;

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
                this.Rebuild(keepScroll: false);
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
        var (nameView, name) = Field(this.l.PostName, Ui.Text, startName, this.l.PostNamePlaceholder, "post-person-name");
        var (aliasView, alias) = Field(this.l.PostAlias, Ui.Text, postBoxes.Alias, "", "post-person-alias");
        var (xView, x) = Field("X", PostTab.Tint(PostPlatform.X), postBoxes.X, "@jonsmith  ·  x.com/jonsmith", "post-person-x");
        var (blueskyView, bluesky) = Field("Bluesky", PostTab.Tint(PostPlatform.Bluesky), postBoxes.Bluesky, "jon.bsky.social", "post-person-bluesky");
        var (linkedInView, linkedIn) = Field(this.l.PostNameOnFormat("LinkedIn"), PostTab.Tint(PostPlatform.LinkedIn), postBoxes.LinkedIn, this.l.PostSameAsName, "post-person-linkedin");
        var (facebookView, facebook) = Field(this.l.PostNameOnFormat("Facebook"), PostTab.Tint(PostPlatform.Facebook), postBoxes.Facebook, this.l.PostSameAsName, "post-person-facebook");
        var (discordView, discord) = Field("Discord", PostTab.Tint(PostPlatform.Discord), postBoxes.Discord, this.l.PostDiscordPlaceholder, "post-person-discord");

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
            this.Rebuild();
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
                this.Rebuild();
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
        section.Cells.Add(new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = form });
        return section;
    }

    /// <summary>A small coloured caption over a rounded text box.</summary>
    static (View View, Entry Entry) Field(string caption, Color tint, string value, string placeholder, string id)
    {
        var entry = new Entry
        {
            AutomationId = id,
            Text = value,
            Placeholder = placeholder,
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center
        };
        var box = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Ui.Surface,
            Padding = new Thickness(8, 0),
            HeightRequest = 30,
            Content = entry
        };
        var label = Ui.Label(caption, 11, bold: true, color: tint);
        return (new VerticalStackLayout { Spacing = 4, Children = { label, box } }, entry);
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
}
