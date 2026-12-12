using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Finding the link to join a meeting by in a calendar event, from invites as the services and Outlook write them: Teams'
/// "Join the meeting now" in angle brackets and behind safe links, Zoom's with a passcode, Meet's in the description.
/// </summary>
public sealed class MeetingLinksTests
{
    const string TeamsJoin = "https://teams.microsoft.com/l/meetup-join/19%3ameeting_NzQ5ZjQ3YWItYTg0ZS00NjM1LTk4OTMtOGM2ZDBkNDVkNGVh%40thread.v2/0?context=%7b%22Tid%22%3a%2272f988bf-86f1-41af-91ab-2d7cd011db47%22%2c%22Oid%22%3a%22a1b2c3d4-0000-4000-8000-000000000001%22%7d";

    [Fact]
    public void Teams_JoinTheMeetingNow_InAnOutlookInvite()
    {
        var notes = $"""
            ________________________________________________________________________________
            Microsoft Teams meeting
            Join on your computer, mobile app or room device
            Join the meeting now<{TeamsJoin}>
            Meeting ID: 245 678 901 234
            Passcode: aB3cD4
            ________________________________
            Need help?<https://aka.ms/JoinTeamsMeeting?omkt=en-US> | System reference<https://teams.microsoft.com/l/meetup-join/system>
            For organizers: Meeting options<https://teams.microsoft.com/meetingOptions/?organizerId=a1b2&tenantId=72f9&threadId=19_meeting&messageId=0&language=en-US>
            ________________________________________________________________________________
            """;

        var link = MeetingLinks.Find(null, "Microsoft Teams Meeting", notes);

        Assert.NotNull(link);
        Assert.Equal(MeetingService.Teams, link.Service);
        Assert.Equal(TeamsJoin, link.Web.AbsoluteUri);
        Assert.Null(link.App);
    }

    [Fact]
    public void Teams_BehindOutlookSafeLinks_IsUnwrapped()
    {
        var safe = "https://nam06.safelinks.protection.outlook.com/?url=" + Uri.EscapeDataString(TeamsJoin) + "&data=05%7C02%7Cme%40example.com%7C1234%7C0%7C638000000000000000&sdata=abcDEF%2B123%3D&reserved=0";
        var notes = $"Microsoft Teams meeting\nJoin the meeting now<{safe}>\nMeeting ID: 245 678 901 234";

        var link = MeetingLinks.Find(notes);

        Assert.NotNull(link);
        Assert.Equal(MeetingService.Teams, link.Service);
        Assert.Equal("teams.microsoft.com", link.Web.Host);
        Assert.StartsWith("/l/meetup-join/19%3ameeting_", link.Web.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Teams_TheShortJoinLink()
    {
        var link = MeetingLinks.Find("Join: https://teams.microsoft.com/meet/24567890123?p=aB3cD4eF5gH6");

        Assert.Equal(MeetingService.Teams, link?.Service);
    }

    [Fact]
    public void Teams_MeetingOptionsAlone_IsNoMeeting()
        => Assert.Null(MeetingLinks.Find("Meeting options<https://teams.microsoft.com/meetingOptions/?organizerId=a1b2>"));

    [Fact]
    public void Zoom_WithAPasscode_OpensTheAppStraightIn()
    {
        var notes = """
            Allan Ritchie is inviting you to a scheduled Zoom meeting.

            Join Zoom Meeting
            https://us02web.zoom.us/j/85012345678?pwd=aBcDeFgHiJkLmNoPqRsTuVwXyZ.1

            Meeting ID: 850 1234 5678
            Passcode: 123456

            ---

            One tap mobile
            +16469313860,,85012345678#,,,,*123456# US

            Find your local number: https://us02web.zoom.us/u/kdEFGhIjK
            """;

        var link = MeetingLinks.Find(null, null, notes);

        Assert.NotNull(link);
        Assert.Equal(MeetingService.Zoom, link.Service);
        Assert.Equal("https://us02web.zoom.us/j/85012345678?pwd=aBcDeFgHiJkLmNoPqRsTuVwXyZ.1", link.Web.AbsoluteUri);
        Assert.Equal("zoommtg://us02web.zoom.us/join?action=join&confno=85012345678&pwd=aBcDeFgHiJkLmNoPqRsTuVwXyZ.1", link.App?.AbsoluteUri);
    }

    [Fact]
    public void Zoom_InWhereItIs_WithoutAPasscode()
    {
        var link = MeetingLinks.Find(null, "https://zoom.us/j/912345678", null);

        Assert.Equal(MeetingService.Zoom, link?.Service);
        Assert.Equal("zoommtg://zoom.us/join?action=join&confno=912345678", link?.App?.AbsoluteUri);
    }

    [Fact]
    public void Zoom_PersonalRoom_IsJoinedInTheBrowser()
    {
        var link = MeetingLinks.Find("https://acme.zoom.us/my/allan.");

        Assert.Equal(MeetingService.Zoom, link?.Service);
        Assert.Equal("https://acme.zoom.us/my/allan", link?.Web.AbsoluteUri);
        Assert.Null(link?.App);
    }

    [Fact]
    public void Zoom_FindYourLocalNumber_IsNoMeeting()
        => Assert.Null(MeetingLinks.Find("Find your local number: https://us02web.zoom.us/u/kdEFGhIjK"));

    [Fact]
    public void Meet_InTheDescription()
    {
        var notes = """
            Join with Google Meet: https://meet.google.com/abc-defg-hij
            Or dial: (US) +1 315-555-0123 PIN: 123456789#
            More phone numbers: https://tel.meet/abc-defg-hij?pin=1234567890123
            Learn more about Meet at: https://support.google.com/a/users/answer/9282720
            """;

        var link = MeetingLinks.Find(null, "", notes);

        Assert.Equal(MeetingService.Meet, link?.Service);
        Assert.Equal("https://meet.google.com/abc-defg-hij", link?.Web.AbsoluteUri);
    }

    [Fact]
    public void Meet_AsHtml_WithItsAmpersandsEscaped()
    {
        var notes = "<p>Notes</p><a href=\"https://meet.google.com/abc-defg-hij?authuser=0&amp;hs=122\" target=\"_blank\">Join</a>";

        var link = MeetingLinks.Find(notes);

        Assert.Equal("https://meet.google.com/abc-defg-hij?authuser=0&hs=122", link?.Web.AbsoluteUri);
    }

    [Fact]
    public void Meet_WrittenWithoutItsScheme_InWhereItIs()
    {
        var link = MeetingLinks.Find(null, "meet.google.com/abc-defg-hij", null);

        Assert.Equal("https://meet.google.com/abc-defg-hij", link?.Web.AbsoluteUri);
    }

    [Fact]
    public void Meet_BehindGooglesRedirect()
    {
        var link = MeetingLinks.Find("https://www.google.com/url?q=https%3A%2F%2Fmeet.google.com%2Fxyz-abcd-efg&sa=D&source=calendar");

        Assert.Equal("https://meet.google.com/xyz-abcd-efg", link?.Web.AbsoluteUri);
    }

    [Theory]
    [InlineData("https://acme.webex.com/acme/j.php?MTID=m0123456789abcdef0123456789abcdef", MeetingService.Webex)]
    [InlineData("https://acme.webex.com/meet/allan", MeetingService.Webex)]
    [InlineData("https://whereby.com/team-standup", MeetingService.Whereby)]
    [InlineData("https://around.co/r/design-review", MeetingService.Around)]
    [InlineData("https://app.slack.com/huddle/T01ABCDEF/C02GHIJKL", MeetingService.Slack)]
    [InlineData("https://meet.jit.si/NotchoPlanning", MeetingService.Jitsi)]
    [InlineData("https://meet.goto.com/123456789", MeetingService.GoTo)]
    [InlineData("https://global.gotomeeting.com/join/123456789", MeetingService.GoTo)]
    [InlineData("https://chime.aws/1234567890", MeetingService.Chime)]
    public void TheOtherServices(string url, MeetingService service)
        => Assert.Equal(service, MeetingLinks.Find($"Join here: {url} (see you there)")?.Service);

    [Theory]
    [InlineData("https://www.webex.com/downloads.html")]
    [InlineData("https://whereby.com/information/tos")]
    [InlineData("https://zoom.us/download")]
    [InlineData("https://meet.google.com/")]
    [InlineData("https://example.com/j/85012345678")]
    [InlineData("Lunch at the usual place")]
    [InlineData("mail allan@zoom.us/j/1 for details")]
    public void LinksThatJoinNoMeeting_AreLeftAlone(string text) => Assert.Null(MeetingLinks.Find(text));

    [Fact]
    public void TheEventsUrl_ComesBeforeWhereItIs_AndItsNotes()
    {
        var link = MeetingLinks.Find("https://meet.google.com/aaa-bbbb-ccc", "https://zoom.us/j/912345678", TeamsJoin);

        Assert.Equal(MeetingService.Meet, link?.Service);
    }

    [Fact]
    public void WithinATextTheFirstMeetingLinkWins()
        => Assert.Equal(MeetingService.Zoom, MeetingLinks.Find("Zoom https://zoom.us/j/912345678 or Meet https://meet.google.com/aaa-bbbb-ccc")?.Service);

    [Fact]
    public void Tidy_ABareLinkReadsAsItsService_APlaceStays()
    {
        var link = MeetingLinks.Find("https://us02web.zoom.us/j/85012345678?pwd=abc");

        Assert.Equal("Zoom", MeetingLinks.Tidy("https://us02web.zoom.us/j/85012345678?pwd=abc", link));
        Assert.Equal("Room 4, https://zoom.us/j/912345678", MeetingLinks.Tidy(" Room 4, https://zoom.us/j/912345678 ", link));
        Assert.Equal("Microsoft Teams Meeting", MeetingLinks.Tidy("Microsoft Teams Meeting", link));
        Assert.Null(MeetingLinks.Tidy("  ", link));
        Assert.Equal("https://example.com", MeetingLinks.Tidy("https://example.com", null));
    }
}
