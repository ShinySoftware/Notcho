using Notcho.Services;
using Shiny.Contacts;
using Shiny.Net.HttpServer.CalDav;
using Shiny.Calendar;
using Contact = Shiny.Contacts.Contact;

namespace Notcho.Core.Tests;

/// <summary>ContactDAV and CalendarDAV at the edges: a leap-day birthday with no year, a photo by link, an empty time zone.</summary>
public class DavEdgeTests
{
    [Theory]
    [InlineData("BDAY;X-APPLE-OMIT-YEAR=1604:1604-02-29")]
    [InlineData("BDAY:--0229")]
    public void ALeapDayBirthdayWithNoYearIsKept(string line)
    {
        var card = ContentComponent.Parse($"BEGIN:VCARD\r\nVERSION:3.0\r\nUID:x\r\nN:Lovelace;Ada;;;\r\nFN:Ada Lovelace\r\n{line}\r\nEND:VCARD\r\n");

        var contact = VCard.Read(card, new Contact());

        var birthday = contact.Dates.Single(d => d.Type == ContactDateType.Birthday);
        Assert.Equal(2, birthday.Date.Month);
        Assert.Equal(29, birthday.Date.Day);
        Assert.False(birthday.HasYear);

        // And written back the way it came, still with no year.
        var text = VCard.Write(contact, "x");
        Assert.Contains("1604-02-29", text);
        Assert.Contains("X-APPLE-OMIT-YEAR=1604", text);
    }

    [Fact]
    public void APhotoByLinkLeavesTheContactsPhotoAlone()
    {
        var photo = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };
        var existing = new Contact { Id = "1", GivenName = "Ada", Photo = photo };
        var card = ContentComponent.Parse("BEGIN:VCARD\r\nVERSION:3.0\r\nUID:x\r\nN:Lovelace;Ada;;;\r\nFN:Ada Lovelace\r\nPHOTO;VALUE=uri:https://example.com/ada.jpg\r\nEND:VCARD\r\n");

        var edited = VCard.Read(card, existing);

        Assert.Equal(photo, edited.Photo);
    }

    [Fact]
    public void AnEmptyTimeZoneIsTheComputersOwn()
    {
        var text = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:e\r\nSUMMARY:Lunch\r\nDTSTART;TZID=\"\":20260701T120000\r\nDTEND;TZID=\"\":20260701T130000\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";

        var e = ICal.Read(ICal.MainEvent(ContentComponent.Parse(text))!, new CalendarEvent());

        var noon = new DateTime(2026, 7, 1, 12, 0, 0);
        Assert.Equal(new DateTimeOffset(noon, TimeZoneInfo.Local.GetUtcOffset(noon)), e.Start);
    }
}
