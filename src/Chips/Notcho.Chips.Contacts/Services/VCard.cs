using System.Globalization;
using System.Text;
using Shiny.Contacts;
using Shiny.Net.HttpServer.CalDav;
using Contact = Shiny.Contacts.Contact;
using ContactEmail = Shiny.Contacts.ContactEmail;
using ContactPhone = Shiny.Contacts.ContactPhone;
using EmailType = Shiny.Contacts.EmailType;
using AddressType = Shiny.Contacts.AddressType;
using PhoneType = Shiny.Contacts.PhoneType;

namespace Notcho.Services;

/// <summary>
/// A device contact as a vCard 3.0, the version iOS and macOS Contacts write, and a vCard a client sent back onto a
/// contact. Only what Shiny.Contacts holds goes either way: names, the organisation, phones, emails, addresses, the
/// birthday and anniversary, websites, the note and the photo. Relationships aren't in the vCard, so an edit from a phone
/// leaves the ones the contact has alone.
/// </summary>
static class VCard
{
    public const string Extension = ".vcf";

    public static string Write(Contact contact, string uid)
    {
        var text = new StringBuilder();
        text.Append("BEGIN:VCARD\r\nVERSION:3.0\r\nPRODID:-//Notcho//CardDAV//EN\r\n");
        DavText.Line(text, "UID", uid);
        DavText.Line(text, "FN", FullName(contact));
        DavText.Raw(text, "N", DavText.Structured(contact.FamilyName, contact.GivenName, contact.MiddleName, contact.NamePrefix, contact.NameSuffix));
        DavText.Line(text, "NICKNAME", contact.Nickname);
        if (contact.Organization is { } org && (!String.IsNullOrEmpty(org.Company) || !String.IsNullOrEmpty(org.Department)))
            DavText.Raw(text, "ORG", DavText.Structured(org.Company, org.Department));
        DavText.Line(text, "TITLE", contact.Organization?.Title);
        foreach (var phone in contact.Phones.Where(p => !String.IsNullOrWhiteSpace(p.Number)))
            DavText.Line(text, "TEL", phone.Number, "TYPE=" + PhoneTypes(phone.Type));
        foreach (var email in contact.Emails.Where(e => !String.IsNullOrWhiteSpace(e.Address)))
            DavText.Line(text, "EMAIL", email.Address, "TYPE=INTERNET," + PlaceType(email.Type == EmailType.Home ? AddressType.Home : email.Type == EmailType.Work ? AddressType.Work : AddressType.Other));
        foreach (var address in contact.Addresses)
            DavText.Raw(text, "ADR", DavText.Structured("", "", address.Street, address.City, address.State, address.PostalCode, address.Country), "TYPE=" + PlaceType(address.Type));
        foreach (var date in contact.Dates.Where(d => d.Type is ContactDateType.Birthday or ContactDateType.Anniversary))
        {
            var name = date.Type == ContactDateType.Birthday ? "BDAY" : "X-ANNIVERSARY";
            // A date with no year the way Apple writes it: year 1604, flagged to be left out.
            if (date.HasYear)
                DavText.Raw(text, name, date.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), name == "BDAY" ? "VALUE=date" : null);
            else
                DavText.Raw(text, name, "1604-" + date.Date.ToString("MM-dd", CultureInfo.InvariantCulture), "X-APPLE-OMIT-YEAR=1604");
        }
        foreach (var site in contact.Websites.Where(w => !String.IsNullOrWhiteSpace(w.Url)))
            DavText.Line(text, "URL", site.Url);
        DavText.Line(text, "NOTE", contact.Note);
        if (contact.Photo is { Length: > 0 } photo)
            DavText.Raw(text, "PHOTO", Convert.ToBase64String(photo), "ENCODING=b;TYPE=" + (IsPng(photo) ? "PNG" : "JPEG"));
        text.Append("END:VCARD\r\n");
        return text.ToString();
    }

    /// <summary>
    /// What a client sent, onto <paramref name="contact"/> (a new one, or the device's copy): every field the vCard can carry is
    /// replaced, and relationships and other kinds of date are kept.
    /// </summary>
    public static Contact Read(ContentComponent card, Contact contact)
    {
        var n = DavText.Parts(card.GetProperty("N")?.Value);
        contact.FamilyName = DavText.Part(n, 0);
        contact.GivenName = DavText.Part(n, 1);
        contact.MiddleName = DavText.Part(n, 2);
        contact.NamePrefix = DavText.Part(n, 3);
        contact.NameSuffix = DavText.Part(n, 4);
        contact.Nickname = Text(card, "NICKNAME");
        var fn = Text(card, "FN");
        // A card with no N (a company) still has a name to show.
        if (contact.GivenName == null && contact.FamilyName == null)
            contact.DisplayName = fn!;

        var org = DavText.Parts(card.GetProperty("ORG")?.Value);
        var title = Text(card, "TITLE");
        contact.Organization = DavText.Part(org, 0) == null && DavText.Part(org, 1) == null && title == null
            ? null!
            : new ContactOrganization(DavText.Part(org, 0)!, title!, DavText.Part(org, 1)!);

        contact.Phones = card.GetProperties("TEL").Select(p => new ContactPhone(p.GetText(), ToPhoneType(DavText.Types(p)), null!)).Where(p => p.Number.Length > 0).ToList();
        contact.Emails = card.GetProperties("EMAIL").Select(p => new ContactEmail(p.GetText(), ToEmailType(DavText.Types(p)), null!)).Where(e => e.Address.Length > 0).ToList();
        contact.Addresses = card.GetProperties("ADR").Select(p =>
        {
            var a = DavText.Parts(p.Value);
            return new ContactAddress(Joined(DavText.Part(a, 1), DavText.Part(a, 2))!, DavText.Part(a, 3)!, DavText.Part(a, 4)!, DavText.Part(a, 5)!, DavText.Part(a, 6)!, ToAddressType(DavText.Types(p)), null!);
        }).ToList();

        var dates = contact.Dates.Where(d => d.Type is not (ContactDateType.Birthday or ContactDateType.Anniversary)).ToList();
        if (Date(card.GetProperty("BDAY")) is { } birthday)
            dates.Add(new ContactDate(birthday, ContactDateType.Birthday, null!));
        if (Date(card.GetProperty("X-ANNIVERSARY") ?? card.GetProperty("ANNIVERSARY")) is { } anniversary)
            dates.Add(new ContactDate(anniversary, ContactDateType.Anniversary, null!));
        contact.Dates = dates;

        contact.Websites = card.GetProperties("URL").Select(p => new ContactWebsite(p.GetText(), null!)).Where(w => w.Url.Length > 0).ToList();
        contact.Note = Text(card, "NOTE");
        // A photo given only by link isn't fetched, so it leaves the one the contact has alone rather than wiping it.
        var photo = card.GetProperty("PHOTO");
        if (photo == null || !IsLink(photo))
            contact.Photo = Photo(photo)!;
        return contact;
    }

    static string? FullName(Contact c)
    {
        if (!String.IsNullOrWhiteSpace(c.DisplayName))
            return c.DisplayName;
        var name = String.Join(" ", new[] { c.NamePrefix, c.GivenName, c.MiddleName, c.FamilyName, c.NameSuffix }.Where(p => !String.IsNullOrWhiteSpace(p)));
        return name.Length > 0 ? name : c.Organization?.Company ?? c.Emails.FirstOrDefault()?.Address ?? c.Phones.FirstOrDefault()?.Number ?? "";
    }

    static string? Text(ContentComponent card, string name) => card.GetProperty(name)?.GetText() is { Length: > 0 } text ? text : null;

    static string? Joined(string? a, string? b) => a == null ? b : b == null ? a : a + "\n" + b;

    static string PhoneTypes(PhoneType type) => type switch
    {
        Shiny.Contacts.PhoneType.Mobile => "CELL,VOICE",
        Shiny.Contacts.PhoneType.Home => "HOME,VOICE",
        Shiny.Contacts.PhoneType.Work => "WORK,VOICE",
        Shiny.Contacts.PhoneType.FaxWork => "WORK,FAX",
        Shiny.Contacts.PhoneType.FaxHome => "HOME,FAX",
        Shiny.Contacts.PhoneType.Pager => "PAGER",
        _ => "VOICE"
    };

    static string PlaceType(AddressType type) => type switch
    {
        Shiny.Contacts.AddressType.Home => "HOME",
        Shiny.Contacts.AddressType.Work => "WORK",
        _ => "OTHER"
    };

    static PhoneType ToPhoneType(HashSet<string> types)
    {
        if (types.Contains("FAX"))
            return types.Contains("HOME") ? Shiny.Contacts.PhoneType.FaxHome : Shiny.Contacts.PhoneType.FaxWork;
        if (types.Contains("CELL") || types.Contains("IPHONE"))
            return Shiny.Contacts.PhoneType.Mobile;
        if (types.Contains("PAGER"))
            return Shiny.Contacts.PhoneType.Pager;
        if (types.Contains("HOME"))
            return Shiny.Contacts.PhoneType.Home;
        return types.Contains("WORK") ? Shiny.Contacts.PhoneType.Work : Shiny.Contacts.PhoneType.Other;
    }

    static EmailType ToEmailType(HashSet<string> types)
        => types.Contains("HOME") ? Shiny.Contacts.EmailType.Home : types.Contains("WORK") ? Shiny.Contacts.EmailType.Work : Shiny.Contacts.EmailType.Other;

    static AddressType ToAddressType(HashSet<string> types)
        => types.Contains("HOME") ? Shiny.Contacts.AddressType.Home : types.Contains("WORK") ? Shiny.Contacts.AddressType.Work : Shiny.Contacts.AddressType.Other;

    /// <summary>
    /// "1980-05-01", "19800501", "--0501", or Apple's 1604 for a date with no year: kept as year 1, or year 4 for 29 February
    /// (year 1 has none), which is how Shiny.Contacts marks a date with no year.
    /// </summary>
    static DateOnly? Date(ContentProperty? property)
    {
        var value = property?.Value?.Trim();
        if (String.IsNullOrEmpty(value))
            return null;
        if (value.Length >= 10 && value[10..].StartsWith('T'))
            value = value[..10];
        else if (value.Length > 8 && value[8] == 'T')
            value = value[..8];

        var noYear = property!.GetParameter("X-APPLE-OMIT-YEAR") != null || value.StartsWith("--", StringComparison.Ordinal);
        var digits = value.TrimStart('-').Replace("-", "");
        if (noYear && digits.Length >= 4)
        {
            var md = digits[^4..];
            var year = md == "0229" ? "0004" : "0001";
            return DateOnly.TryParseExact(year + md, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        }
        return DateOnly.TryParseExact(digits, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>A photo sent inline, as vCard 3.0 base64 or a vCard 4.0 data URI; a photo given only by link isn't fetched.</summary>
    static byte[]? Photo(ContentProperty? property)
    {
        var value = property?.Value;
        if (String.IsNullOrEmpty(value))
            return null;
        var comma = value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? value.IndexOf(',') : -1;
        var b64 = comma >= 0 ? value[(comma + 1)..] : value;
        try
        {
            return Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>A PHOTO by URL: vCard 3.0's VALUE=uri, or a vCard 4.0 value that's a link rather than a data URI.</summary>
    static bool IsLink(ContentProperty property)
    {
        var value = property.Value?.Trim() ?? "";
        var uri = String.Equals(property.GetParameter("VALUE"), "uri", StringComparison.OrdinalIgnoreCase);
        var link = value.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        return link || (uri && !value.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
    }

    static bool IsPng(byte[] bytes) => bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
}
