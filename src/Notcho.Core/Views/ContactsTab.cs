using Shiny.Contacts;
using Contact = Shiny.Contacts.Contact;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Contacts tab: your favourites and a chip per letter across the top, a search that's typed into the
/// popup, then the contacts. A contact opens on its numbers, emails and addresses, each with a button to
/// call, message, email, map or copy it.
/// </summary>
sealed class ContactsTab : VerticalStackLayout
{
    const double ListHeight = 320;
    const double AvatarSize = 30;

    readonly ContactsService contacts;

    public ContactsTab(ContactsService contacts, Action search)
    {
        this.contacts = contacts;
        this.Spacing = 10;

        if (!contacts.IsAuthorized)
        {
            this.Children.Add(this.AskAccess());
            return;
        }

        if (contacts.All == null)
        {
            this.Children.Add(TabParts.Message("Reading your contacts…"));
            return;
        }

        if (contacts.Selected is { } selected)
        {
            this.Children.Add(this.Page(selected));
            return;
        }

        this.Children.Add(this.Header(search));
        var shown = contacts.Shown;
        if (shown.Count == 0)
        {
            var message = contacts.Search is { } text ? $"No one matches \"{text}\"."
                : contacts.All.Count == 0 ? "No contacts on this Mac yet."
                : "No one here.";
            this.Children.Add(TabParts.Message(message));
            return;
        }
        this.Children.Add(TabParts.List(this, shown, this.Row, ListHeight, first: 9, batch: 12));
    }

    View AskAccess()
    {
        var body = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                new HorizontalStackLayout { Spacing = 8, Children = { Ui.Symbol("person.crop.circle", 16, Ui.Blue), Ui.Label("Contacts", 16, bold: true) } }
            }
        };
        if (this.contacts.IsDenied)
        {
            body.Children.Add(TabParts.Wrapped(Ui.Label("Notcho isn't allowed to read your contacts. Turn it on in System Settings > Privacy & Security > Contacts.", 12, color: Ui.Secondary)));
        }
        else
        {
            body.Children.Add(TabParts.Wrapped(Ui.Label("Look up anyone in your contacts and call, message or email them from the notch. Nothing leaves your Mac.", 12, color: Ui.Secondary)));
            body.Children.Add(new HorizontalStackLayout { Children = { Ui.Chip("Allow Access to Contacts", () => _ = this.contacts.RequestAccessAsync(), selected: true, symbol: "person.crop.circle") } });
        }
        return Ui.Card(body, new Thickness(14, 12));
    }

    View Header(Action search)
    {
        var strip = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        var filter = this.contacts.Search == null ? this.contacts.Filter : null;
        if (this.contacts.Search is { } text)
            strip.Children.Add(Ui.Chip($"\"{text}\"", () => this.contacts.SetSearch(null), selected: true, tint: Ui.Blue, symbol: "xmark"));
        if (this.contacts.All!.Any(this.contacts.IsFavourite))
            strip.Children.Add(Ui.Chip("Favourites", () => this.contacts.SetFilter(ContactsService.Favourites), filter == ContactsService.Favourites, Ui.Yellow, "star.fill"));
        foreach (var letter in this.contacts.Letters)
        {
            var key = letter;
            strip.Children.Add(Ui.Chip(letter, () => this.contacts.SetFilter(key), filter == key));
        }

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new ScrollView
                {
                    Orientation = ScrollOrientation.Horizontal,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
                    Content = strip
                }.At(column: 0),
                Ui.SymbolButton("magnifyingglass", search, 13, Ui.Secondary, "Search contacts", Ui.Raised, new Thickness(7, 5)).At(column: 1)
            }
        };
    }

    View Row(Contact contact)
    {
        var subtitle = contact.Organization?.Company is { Length: > 0 } company && company != ContactsService.Name(contact) ? company
            : contact.Phones.FirstOrDefault()?.Number ?? contact.Emails.FirstOrDefault()?.Address ?? "";

        var names = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { Ui.Label(ContactsService.Name(contact), 13, bold: true) } };
        if (subtitle.Length > 0)
            names.Children.Add(Ui.Label(subtitle, 11, color: Ui.Secondary));

        var favourite = this.contacts.IsFavourite(contact);
        var grid = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Avatar(contact, AvatarSize).At(column: 0),
                names.At(column: 1),
                Ui.SymbolButton(favourite ? "star.fill" : "star", () => this.contacts.ToggleFavourite(contact), 12, favourite ? Ui.Yellow : Ui.Tertiary, favourite ? "Remove from favourites" : "Add to favourites").At(column: 2)
            }
        };
        return TabParts.Row(grid, () => this.contacts.Select(contact), $"{ContactsService.Name(contact)}. Opens their details.");
    }

    // ---------------------------------------------------------------------------------------------
    // A contact's page
    // ---------------------------------------------------------------------------------------------

    View Page(Contact contact)
    {
        var page = new VerticalStackLayout { Spacing = 10 };

        var titles = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { Ui.Label(ContactsService.Name(contact), 16, bold: true) } };
        var org = String.Join(" · ", new[] { contact.Organization?.Title, contact.Organization?.Company }.Where(s => !String.IsNullOrWhiteSpace(s)));
        if (org.Length > 0)
            titles.Children.Add(Ui.Label(org, 12, color: Ui.Secondary));

        var favourite = this.contacts.IsFavourite(contact);
        page.Children.Add(new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.SymbolButton("chevron.left", () => this.contacts.Select(null), 14, Ui.Secondary, "Back to contacts", Ui.Raised, new Thickness(7, 5)).At(column: 0),
                Avatar(contact, 44).At(column: 1),
                titles.At(column: 2),
                Ui.SymbolButton(favourite ? "star.fill" : "star", () => this.contacts.ToggleFavourite(contact), 15, favourite ? Ui.Yellow : Ui.Secondary, favourite ? "Remove from favourites" : "Add to favourites").At(column: 3)
            }
        });

        var rows = new VerticalStackLayout { Spacing = 2 };
        foreach (var phone in contact.Phones.Where(p => !String.IsNullOrWhiteSpace(p.Number)))
        {
            var number = phone.Number!;
            var dial = new string(number.Where(c => Char.IsDigit(c) || c == '+').ToArray());
            rows.Children.Add(Detail(Kind(phone.Label, phone.Type.ToString()), number,
                ("phone.fill", "Call", () => TabParts.Open("tel:" + dial)),
                ("message.fill", "Message", () => TabParts.Open("sms:" + dial)),
                ("doc.on.doc", "Copy", () => Copy(number))));
        }
        foreach (var email in contact.Emails.Where(e => !String.IsNullOrWhiteSpace(e.Address)))
        {
            var address = email.Address!;
            rows.Children.Add(Detail(Kind(email.Label, email.Type.ToString()), address,
                ("envelope.fill", "Email", () => TabParts.Open("mailto:" + address)),
                ("doc.on.doc", "Copy", () => Copy(address))));
        }
        var addresses = contact.Addresses
            .Select(a => (Kind: Kind(a.Label, a.Type.ToString()), Lines: String.Join(", ", new[] { a.Street, a.City, a.State, a.PostalCode, a.Country }.Where(s => !String.IsNullOrWhiteSpace(s)))))
            .Where(a => a.Lines.Length > 0);
        foreach (var (kind, lines) in addresses)
        {
            rows.Children.Add(Detail(kind, lines,
                ("map.fill", "Show on a map", () => TabParts.Open("https://maps.apple.com/?q=" + Uri.EscapeDataString(lines))),
                ("doc.on.doc", "Copy", () => Copy(lines))));
        }
        foreach (var site in contact.Websites.Where(w => !String.IsNullOrWhiteSpace(w.Url)))
        {
            var url = site.Url!;
            var full = url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;
            rows.Children.Add(Detail("Website", url, ("arrow.up.right", "Open", () => TabParts.Open(full))));
        }
        foreach (var date in contact.Dates.Where(d => d.Type == ContactDateType.Birthday))
            rows.Children.Add(Detail("Birthday", date.HasYear ? date.Date.ToString("MMMM d, yyyy") : date.Date.ToString("MMMM d")));

        if (rows.Children.Count == 0)
            page.Children.Add(TabParts.Message("Nothing more for this contact."));
        else
            page.Children.Add(Ui.Card(new ScrollView { Content = rows, HeightRequest = Math.Min(ListHeight - 50, rows.Children.Count * 46 + 8) }, new Thickness(6, 6)));
        return page;
    }

    /// <summary>A labelled value - "mobile", the number - with its buttons at the end.</summary>
    static View Detail(string kind, string value, params (string Symbol, string Hint, Action Tapped)[] actions)
    {
        var text = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Label(kind, 10, bold: true, color: Ui.Tertiary), TabParts.Wrapped(Ui.Label(value, 13), 2) }
        };
        var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        foreach (var (symbol, hint, tapped) in actions)
            buttons.Children.Add(Ui.SymbolButton(symbol, tapped, 13, Ui.Blue, hint, Ui.Raised, new Thickness(7, 5)));

        return new Grid
        {
            Padding = new Thickness(8, 5),
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { text.At(column: 0), buttons.At(column: 1) }
        };
    }

    /// <summary>The contact's own label for a value ("work", without the "_$!&lt;…&gt;!$_" Contacts wraps its own in), else its type's name.</summary>
    static string Kind(string? label, string type)
        => (label?.Replace("_$!<", "").Replace(">!$_", "") is { Length: > 0 } l ? l : type).ToUpperInvariant();

    static void Copy(string text) => _ = Clipboard.Default.SetTextAsync(text);

    static View Avatar(Contact contact, double size)
    {
        Image? image = null;
        if (contact.Thumbnail is { Length: > 0 } bytes)
            image = new Image { WidthRequest = size, HeightRequest = size, Aspect = Aspect.AspectFill, Source = TabParts.FromBytes(bytes) };
        return TabParts.Circle(size, Ui.Secondary, ContactsService.Initials(contact), image);
    }
}
