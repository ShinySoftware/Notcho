using Notcho.Chips;
using Notcho.Views;
using Shiny;
using Shiny.Contacts;
using Contact = Shiny.Contacts.Contact;

namespace Notcho.Services;

/// <summary>A birthday as Today keeps it: whose, and when (the year only when it's known).</summary>
public sealed record BirthdayOf(string Name, int Month, int Day, int? Year)
{
    /// <summary>Whether it falls on <paramref name="day"/>; a 29 February birthday is the 28th in other years.</summary>
    public bool IsOn(DateOnly day)
        => day.Month == this.Month && (day.Day == this.Day || (this.Month == 2 && this.Day == 29 && day.Day == 28 && !DateTime.IsLeapYear(day.Year)));
}

/// <summary>
/// Whose birthday it is today and tomorrow, for Today. Its own short list of names and birthdays, read from the contacts at
/// most every six hours while Today asks: the Contacts tab reads everyone only while it shows, and lets them go after.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class ContactsToday : ITodaySource
{
    static readonly TimeSpan ReadEvery = TimeSpan.FromHours(6);

    readonly ContactsService contacts;
    readonly TimeProvider time;
    readonly ContactsTodayLocalized l;
    readonly IContactStore? store;
    IReadOnlyList<BirthdayOf> birthdays = [];
    DateTimeOffset readAt = DateTimeOffset.MinValue;
    bool reading;

    public ContactsToday(ContactsService contacts, TimeProvider time, Notcho.Services.ContactsTodayLocalized l, IContactStore? store = null)
    {
        this.contacts = contacts;
        this.time = time;
        this.l = l;
        this.store = store;
    }

    public string Id => "contacts";

    public int Order => 30;

    public bool IsAvailable => this.store != null && this.contacts.IsAuthorized;

    public event EventHandler? Changed;

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
        => new[] { today, today.AddDays(1) }.SelectMany(day => this.birthdays.Where(b => b.IsOn(day)).Select(b =>
            new TodayEntry($"birthday:{day:O}:{b.Name}", TodayKind.Birthday, this.l.BirthdayFormat(b.Name), day, "gift.fill", Ui.Pink)
            {
                Detail = b.Year is { } year && year > 1604 && year < day.Year ? this.l.TurnsFormat(day.Year - year) : null,
                Tab = "Contacts"
            }));

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (this.reading || !this.IsAvailable || this.time.GetUtcNow() - this.readAt < ReadEvery)
            return;
        this.reading = true;
        try
        {
            var all = await this.store!.GetAll().ConfigureAwait(true);
            this.birthdays = Birthdays(all);
            this.readAt = this.time.GetUtcNow();
        }
        catch (Exception)
        {
            // Unreadable now: tried again at the next refresh, the last list kept meanwhile.
            this.readAt = this.time.GetUtcNow() - ReadEvery + TimeSpan.FromMinutes(5);
        }
        finally
        {
            this.reading = false;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Every birthday in the contacts, by the name they're shown with.</summary>
    public static IReadOnlyList<BirthdayOf> Birthdays(IEnumerable<Contact> all)
        => all.SelectMany(c => c.Dates
                .Where(d => d.Type == ContactDateType.Birthday)
                .Select(d => new BirthdayOf(ContactsService.Name(c), d.Date.Month, d.Date.Day, d.HasYear ? d.Date.Year : null)))
            .Where(b => b.Name.Length > 0)
            .ToList();
}
