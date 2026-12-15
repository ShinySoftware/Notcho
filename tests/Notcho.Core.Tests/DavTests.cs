using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Services;
using Shiny;
using Shiny.Calendar;
using Shiny.Contacts;
using Shiny.Net.HttpServer.CalDav;
using Shiny.Net.HttpServer.Testing;
using Contact = Shiny.Contacts.Contact;

namespace Notcho.Core.Tests;

/// <summary>ContactDAV and CalendarDAV: the vCard and iCalendar both ways, the names objects go by, and a phone's sync end to end.</summary>
public class DavTests
{
    /// <summary>
    /// ContactDAV and CalendarDAV are each their own chip's, served through the one server the DAV library runs: the
    /// Calendar chip and the Contacts chip each register what they share, and both need the library running.
    /// </summary>
    [Fact]
    public void CalendarAndContactsEachShareThroughTheOneServer()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();

        Assert.Equal(2, builder.Services.Count(d => d.ServiceType == typeof(IDavShare)));
        using var provider = builder.Services.BuildServiceProvider();
        var chips = provider.GetServices<ChipDescriptor>().ToList();
        Assert.Contains(DavLibrary.ChipId, chips.Single(c => c.Id == "calendar").Requires);
        Assert.Contains(DavLibrary.ChipId, chips.Single(c => c.Id == "contacts").Requires);
        Assert.Empty(chips.Single(c => c.Id == DavLibrary.ChipId).SettingsPages);
    }

    [Fact]
    public void ContactRoundTripsThroughAVCard()
    {
        var contact = new Contact
        {
            Id = "A1B2:ABPerson",
            GivenName = "Ada",
            FamilyName = "Lovelace",
            Nickname = "Countess; of Lovelace",
            Organization = new ContactOrganization("Analytical Engines", "Mathematician", "R&D"),
            Phones = [new("+44 20 1234 5678", Shiny.Contacts.PhoneType.Mobile, null!), new("+44 20 0000 0000", Shiny.Contacts.PhoneType.FaxWork, null!)],
            Emails = [new("ada@example.com", Shiny.Contacts.EmailType.Work, null!)],
            Addresses = [new("12 St James's Square", "London", "", "SW1Y 4JH", "UK", Shiny.Contacts.AddressType.Home, null!)],
            Dates = [new(new DateOnly(1, 12, 10), ContactDateType.Birthday, null!)],
            Websites = [new("https://example.com/ada", null!)],
            Note = "First line\nSecond, with a comma"
        };

        var text = VCard.Write(contact, "uid-1");
        Assert.Contains("BDAY;X-APPLE-OMIT-YEAR=1604:1604-12-10", text);
        Assert.All(text.Split("\r\n"), line => Assert.True(Encoding.UTF8.GetByteCount(line) <= 75, line));

        var back = VCard.Read(ContentComponent.Parse(text), new Contact());
        Assert.Equal("Ada", back.GivenName);
        Assert.Equal("Lovelace", back.FamilyName);
        Assert.Equal("Countess; of Lovelace", back.Nickname);
        Assert.NotNull(back.Organization);
        Assert.Equal("Analytical Engines", back.Organization.Company);
        Assert.Equal("R&D", back.Organization.Department);
        Assert.Equal("Mathematician", back.Organization.Title);
        Assert.Equal([Shiny.Contacts.PhoneType.Mobile, Shiny.Contacts.PhoneType.FaxWork], back.Phones.Select(p => p.Type));
        Assert.Equal("ada@example.com", back.Emails.Single().Address);
        Assert.Equal(Shiny.Contacts.EmailType.Work, back.Emails.Single().Type);
        Assert.Equal("London", back.Addresses.Single().City);
        Assert.Equal("SW1Y 4JH", back.Addresses.Single().PostalCode);
        var birthday = back.Dates.Single();
        Assert.False(birthday.HasYear);
        Assert.Equal((12, 10), (birthday.Date.Month, birthday.Date.Day));
        Assert.Equal("First line\nSecond, with a comma", back.Note);
    }

    [Fact]
    public void AnEditFromAPhoneKeepsWhatAVCardCantCarry()
    {
        var existing = new Contact
        {
            Id = "1",
            GivenName = "Old",
            Relationships = [new("Grace", RelationshipType.Friend, null!)],
            Dates = [new(new DateOnly(2001, 1, 1), ContactDateType.Other, "Met")]
        };
        var card = ContentComponent.Parse("BEGIN:VCARD\r\nVERSION:3.0\r\nUID:x\r\nN:Lovelace;Ada;;;\r\nFN:Ada Lovelace\r\nBDAY:1815-12-10\r\nEND:VCARD\r\n");

        var edited = VCard.Read(card, existing);

        Assert.Equal("Ada", edited.GivenName);
        Assert.Equal("Grace", edited.Relationships.Single().Name);
        Assert.Contains(edited.Dates, d => d.Type == ContactDateType.Other);
        Assert.Contains(edited.Dates, d => d.Type == ContactDateType.Birthday && d.Date == new DateOnly(1815, 12, 10));
    }

    [Fact]
    public void TimedEventRoundTripsInUtc()
    {
        var start = new DateTimeOffset(2026, 3, 4, 9, 30, 0, TimeSpan.FromHours(-5));
        var e = new CalendarEvent("Stand-up, daily", start, start.AddMinutes(15))
        {
            Id = "E1|1700000000000",
            Location = "Room 4",
            Reminders = [new EventReminder(TimeSpan.FromMinutes(10))],
            Availability = EventAvailability.Free
        };

        var text = ICal.Write(e, "uid-e1");
        Assert.Contains("DTSTART:20260304T143000Z", text);
        Assert.Contains("TRIGGER:-PT10M", text);
        Assert.Contains("TRANSP:TRANSPARENT", text);

        var vevent = ICal.MainEvent(ContentComponent.Parse(text))!;
        var back = ICal.Read(vevent, new CalendarEvent());
        Assert.Equal("Stand-up, daily", back.Title);
        Assert.Equal(start, back.Start);
        Assert.Equal(start.AddMinutes(15), back.End);
        Assert.Equal(TimeSpan.FromMinutes(10), back.Reminders.Single().Offset);
        Assert.Equal(EventAvailability.Free, back.Availability);
        Assert.False(ICal.Repeats(vevent));
    }

    [Fact]
    public void AllDayEventsEndTheDayAfterInICalendar()
    {
        var day = new DateTimeOffset(new DateTime(2026, 7, 1), TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 7, 1)));
        var e = new CalendarEvent("Holiday", day, day.AddDays(2).AddSeconds(-1)) { Id = "H", IsAllDay = true };

        var text = ICal.Write(e, "H");
        Assert.Contains("DTSTART;VALUE=DATE:20260701", text);
        Assert.Contains("DTEND;VALUE=DATE:20260703", text);

        var back = ICal.Read(ICal.MainEvent(ContentComponent.Parse(text))!, new CalendarEvent());
        Assert.True(back.IsAllDay);
        Assert.Equal(day, back.Start);
        Assert.Equal(day.AddDays(2).AddSeconds(-1), back.End);
    }

    [Fact]
    public void ReadsZonesDurationsAndRepeats()
    {
        var text = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:z\r\nDTSTAMP:20260101T000000Z\r\nDTSTART;TZID=Europe/London:20260601T100000\r\nDURATION:PT1H30M\r\nRRULE:FREQ=WEEKLY\r\nSUMMARY:Zoned\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        var vevent = ICal.MainEvent(ContentComponent.Parse(text))!;
        var e = ICal.Read(vevent, new CalendarEvent());

        Assert.Equal(new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero), e.Start.ToUniversalTime());
        Assert.Equal(TimeSpan.FromMinutes(90), e.End - e.Start);
        Assert.True(ICal.Repeats(vevent));
        Assert.Equal(TimeSpan.FromDays(-14), ICal.Duration("-P2W"));
        Assert.Equal(TimeSpan.FromMinutes(-15), ICal.Duration("-PT15M"));
        Assert.Null(ICal.Duration("soon"));
    }

    [Theory]
    [InlineData("A1B2-C3:ABPerson")]
    [InlineData("E1|1700000000000")]
    [InlineData("x/y+z==")]
    public void ObjectNamesRoundTripTheDeviceId(string id)
    {
        var name = DavText.NameFor(id, ".ics");
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain(':', name);
        Assert.DoesNotContain('|', name);
        Assert.Equal(id, DavText.IdFrom(name, ".ics"));
        Assert.Null(DavText.IdFrom(name, ".vcf"));
    }

    [Fact]
    public void DeviceUserNamesAndPasswords()
    {
        Assert.Equal("allan-s-iphone", DavService.UserName("Allan's iPhone", new HashSet<string>()));
        Assert.Equal("allan-s-iphone-2", DavService.UserName("Allan's iPhone", new HashSet<string> { "allan-s-iphone" }));
        Assert.Equal("device", DavService.UserName("✨", new HashSet<string>()));

        var password = DavService.NewPassword();
        Assert.Matches("^[a-z2-9]{4}-[a-z2-9]{4}-[a-z2-9]{4}-[a-z2-9]{4}$", password);
        // Typed on a phone without the dashes, or in capitals, it's the same password.
        Assert.Equal(DavService.Hash(password), DavService.Hash(password.Replace("-", "").ToUpperInvariant()));
        Assert.NotEqual(DavService.Hash(password), DavService.Hash(DavService.NewPassword()));
    }

    [Fact]
    public async Task APhoneListsAddsAndDeletesContacts()
    {
        var device = new MemoryContacts();
        device.Contacts.Add(new Contact { Id = "C1:ABPerson", GivenName = "Grace", FamilyName = "Hopper" });
        var settings = new DavSettings();
        settings.Bind(new MemorySettings());
        var store = new DavContactsStore(device, settings, new DavNameMap(settings), "Contacts on test", NullLogger.Instance);

        await using var app = TestHttpServer.Create(server => server.MapCalDav("/dav", o =>
        {
            o.AddressBookStore = store;
            o.DefaultPrincipal = "notcho";
            o.PrincipalResolver = _ => "notcho";
        }));
        var client = app.Client;
        var book = await AddressBookAsync(client);

        var listing = await Send(client, "PROPFIND", book, "<?xml version=\"1.0\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:getetag/></d:prop></d:propfind>", depth: "1");
        Assert.Equal((HttpStatusCode)207, listing.Status);
        var grace = DavText.NameFor("C1:ABPerson", ".vcf");
        Assert.Contains(grace, listing.Body);

        // A phone adds a contact under a name of its own: it's made on the device and found again by that name.
        var put = new HttpRequestMessage(HttpMethod.Put, book + "phone-made.vcf")
        {
            Content = new StringContent("BEGIN:VCARD\r\nVERSION:3.0\r\nUID:phone-uid\r\nN:Lamarr;Hedy;;;\r\nFN:Hedy Lamarr\r\nEND:VCARD\r\n", Encoding.UTF8, "text/vcard")
        };
        put.Headers.TryAddWithoutValidation("If-None-Match", "*");
        var created = await client.SendAsync(put, TestContext.Current.CancellationToken);
        Assert.True(created.IsSuccessStatusCode, $"{created.StatusCode}");
        Assert.Contains(device.Contacts, c => c.GivenName == "Hedy");

        var card = await client.GetStringAsync(book + "phone-made.vcf", TestContext.Current.CancellationToken);
        Assert.Contains("UID:phone-uid", card);
        Assert.Contains("FN:Hedy Lamarr", card);

        var deleted = await client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, book + grace), TestContext.Current.CancellationToken);
        Assert.True(deleted.IsSuccessStatusCode, $"{deleted.StatusCode}");
        Assert.DoesNotContain(device.Contacts, c => c.GivenName == "Grace");
    }

    [Fact]
    public async Task ChangesAreRefusedWhenTheyArentAllowed()
    {
        var device = new MemoryContacts();
        var settings = new DavSettings();
        settings.Bind(new MemorySettings());
        settings.DavAllowChanges = false;
        var store = new DavContactsStore(device, settings, new DavNameMap(settings), "Contacts", NullLogger.Instance);
        await using var app = TestHttpServer.Create(server => server.MapCalDav("/dav", o =>
        {
            o.AddressBookStore = store;
            o.DefaultPrincipal = "notcho";
            o.PrincipalResolver = _ => "notcho";
        }));

        var book = await AddressBookAsync(app.Client);
        var put = await app.Client.PutAsync(book + "x.vcf",
            new StringContent("BEGIN:VCARD\r\nVERSION:3.0\r\nUID:x\r\nFN:X\r\nN:X;;;;\r\nEND:VCARD\r\n", Encoding.UTF8, "text/vcard"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        Assert.Empty(device.Contacts);
    }

    /// <summary>
    /// The address book found the way a phone finds it: the principal from the mount, its address book home, and the one
    /// address book in that.
    /// </summary>
    static async Task<string> AddressBookAsync(HttpClient client)
    {
        var principal = await Send(client, "PROPFIND", "/dav/", "<?xml version=\"1.0\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:current-user-principal/></d:prop></d:propfind>", depth: "0");
        var principalUrl = Href(principal.Body, "current-user-principal");
        var home = await Send(client, "PROPFIND", principalUrl, "<?xml version=\"1.0\"?><d:propfind xmlns:d=\"DAV:\" xmlns:c=\"urn:ietf:params:xml:ns:carddav\"><d:prop><c:addressbook-home-set/></d:prop></d:propfind>", depth: "0");
        var homeUrl = Href(home.Body, "addressbook-home-set");
        return homeUrl.TrimEnd('/') + "/" + DavContactsStore.CollectionId + "/";
    }

    static string Href(string xml, string property)
    {
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var element = doc.Descendants().First(e => e.Name.LocalName == property);
        return element.Descendants().First(e => e.Name.LocalName == "href").Value;
    }

    static async Task<(HttpStatusCode Status, string Body)> Send(HttpClient client, string method, string path, string body, string depth)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };
        request.Headers.TryAddWithoutValidation("Depth", depth);
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    sealed class MemorySettings : IChipSettingsBackend
    {
        readonly Dictionary<string, JsonNode?> values = [];

        public JsonNode? Get(string key) => this.values.TryGetValue(key, out var value) ? value?.DeepClone() : null;

        public void Set(string key, JsonNode? value) => this.values[key] = value;

        public void Note(string key, SettingKind kind) { }
    }

    sealed class MemoryContacts : IContactStore
    {
        public List<Contact> Contacts { get; } = [];

        public event EventHandler? Changed;

        public AccessState GetCurrentAccess() => AccessState.Available;

        public Task<AccessState> RequestAccess(CancellationToken ct = default) => Task.FromResult(AccessState.Available);

        public Task<IReadOnlyList<Contact>> GetAll(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Contact>>(this.Contacts.ToList());

        public Task<Contact?> GetById(string contactId, CancellationToken ct = default) => Task.FromResult(this.Contacts.FirstOrDefault(c => c.Id == contactId));

        public ContactQuery Query() => throw new NotSupportedException();

        public Task<string> Create(Contact contact, CancellationToken ct = default)
        {
            contact.Id = Guid.NewGuid().ToString();
            this.Contacts.Add(contact);
            this.Changed?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(contact.Id);
        }

        public Task Update(Contact contact, CancellationToken ct = default)
        {
            this.Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task Delete(string contactId, CancellationToken ct = default)
        {
            this.Contacts.RemoveAll(c => c.Id == contactId);
            this.Changed?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }
    }
}
