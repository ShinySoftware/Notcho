using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Contacts;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.CalDav;
using Shiny.Net.HttpServer.Security;
using Notcho.Deck.Server;
using DeviceCalendars = Shiny.Calendar.ICalendarStore;

namespace Notcho.Services;

/// <summary>
/// ContactDAV and CalendarDAV: this computer's contacts (CardDAV) and calendars (CalDAV) on a port of their own, over HTTPS
/// with the computer's certificate (the one Remote and Share use), for the Contacts and Calendar apps on a phone, macOS,
/// Thunderbird or DAVx5. On whenever either is switched on, from launch: a phone syncs in the background, whenever it
/// likes.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each device signs in with a password of its own.</b> A DAV client can't type a pairing code: it asks for a user name
/// and a password, and sends them on every request. "Add a device" in Settings makes a user name and a long random password,
/// shown once; only its SHA-256 is kept, in the secure store, and removing the device takes the password away.
/// </para>
/// <para>
/// <b>Never plain HTTP.</b> The password goes with every request, so with no certificate there's no server: Settings says
/// why. Every device sees the same contacts and calendars, this computer's: there's one principal, not one per device.
/// </para>
/// </remarks>
[Singleton]
public sealed class DavService : IDisposable
{
    /// <summary>The one principal in every URL: whoever signs in sees this computer's contacts and calendars.</summary>
    const string Principal = "notcho";
    const string PasswordAlphabet = "abcdefghijkmnpqrstuvwxyz23456789";
    /// <summary>Each device's password hash is kept under this and its id: this computer's alone, never backed up.</summary>
    public const string SecretPrefix = "dav.device.";
    static readonly TimeSpan SeenEvery = TimeSpan.FromMinutes(5);

    readonly DavSettings settings;
    readonly Secrets secrets;
    readonly IContactStore? contacts;
    readonly DeviceCalendars calendars;
    readonly IComputerCertificate? certificate;
    readonly IDispatcher dispatcher;
    readonly ILogger<DavService> logger;
    readonly DavServiceLocalized l;
    readonly DavNameMap names;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    HttpServer? server;
    // The stores the running server was given: each listens to the device's contacts or calendars, so they're let go with it.
    DavContactsStore? contactsStore;
    DavCalendarStore? calendarStore;

    public DavService(DavSettings settings, Secrets secrets, DeviceCalendars calendars, IEnumerable<IComputerCertificate> certificates, IDispatcher dispatcher, ILogger<DavService> logger, Notcho.Services.DavServiceLocalized l, IContactStore? contacts = null)
    {
        this.settings = settings;
        this.secrets = secrets;
        this.contacts = contacts;
        this.calendars = calendars;
        this.certificate = certificates.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.l = l;
        this.names = new DavNameMap(settings);
        settings.Changed += (_, key) =>
        {
            if (key is nameof(DavSettings.DavContacts) or nameof(DavSettings.DavCalendars) or nameof(DavSettings.DavPort))
                _ = this.ApplyAsync();
        };
    }

    /// <summary>Started, stopped, failed, or the devices changed. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>This computer has contacts a phone could be given (macOS).</summary>
    public bool CanShareContacts => this.contacts != null && this.contacts.GetCurrentAccess() != AccessState.NotSupported;

    /// <summary>This computer has calendars a phone could be given (macOS, Windows).</summary>
    public bool CanShareCalendars => this.calendars.GetCurrentAccess() != AccessState.NotSupported;

    public bool ContactsAllowed => this.contacts?.GetCurrentAccess() == AccessState.Available;

    public bool CalendarsAllowed => this.calendars.GetCurrentAccess() == AccessState.Available;

    public bool IsRunning => this.server?.IsRunning == true;

    /// <summary>Why it isn't serving when it should be; null when all is well.</summary>
    public string? Error { get; private set; }

    public int Port => (int)this.settings.DavPort;

    /// <summary>What a phone's account is pointed at: this computer's address and the port, while it's serving.</summary>
    public string? ServerAddress
    {
        get
        {
            if (!this.IsRunning)
                return null;
            var address = DeckNetwork.LanAddresses().FirstOrDefault()?.Address.ToString() ?? "localhost";
            return $"{address}:{this.Port}";
        }
    }

    /// <summary>The same by this computer's name on the network, which survives its address changing.</summary>
    public string LocalName => $"{Dns.GetHostName().Split('.')[0]}.local:{this.Port}";

    public IReadOnlyList<DavDevice> Devices => this.settings.DavDevices.Select(DavDevice.Decode).OfType<DavDevice>().ToList();

    /// <summary>At launch, and whenever a switch or the port changes: serving if either is on, not if neither is.</summary>
    public async Task ApplyAsync()
    {
        await this.lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await this.StopServerAsync().ConfigureAwait(false);
            var wanted = (this.settings.DavContacts && this.CanShareContacts) || (this.settings.DavCalendars && this.CanShareCalendars);
            this.Error = null;
            if (wanted)
                await this.StartServerAsync().ConfigureAwait(false);
        }
        finally
        {
            this.lifecycle.Release();
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        }
    }

    public Task StopAsync() => this.StopServerAsync();

    async Task StartServerAsync()
    {
        if (this.certificate?.Ensure() is not { } cert)
        {
            this.Error = this.l.NoCertificate;
            return;
        }

        var builder = HttpServer.CreateBuilder();
        builder.Options.Endpoints.Clear();
        builder.Options.ListenHttps(IPAddress.Any, this.Port, cert);
        builder.Options.HideExceptionDetails = true;
        builder.AddAuthentication().AddBasic(o =>
        {
            o.Realm = "Notcho";
            o.ValidateAsync = this.ValidateAsync;
        });
        builder.AddAuthorization(_ => { });
        var http = builder.Build();
        // Reached by IP, by this computer's .local name, or on loopback.
        http.UseHostFiltering(o => o.AllowedHosts.Add("*.local"));
        http.UseAuthentication();
        http.UseAuthorization();
        var computer = Dns.GetHostName().Split('.')[0];
        var contactsStore = this.settings.DavContacts && this.contacts is { } store && this.CanShareContacts
            ? new DavContactsStore(store, this.settings, this.names, this.l.ContactsOnFormat(computer), this.logger)
            : null;
        var calendarStore = this.settings.DavCalendars && this.CanShareCalendars
            ? new DavCalendarStore(this.calendars, this.settings, this.names, this.logger)
            : null;
        http.MapCalDav("/dav", o =>
        {
            o.PrincipalResolver = _ => Principal;
            o.AddressBookStore = contactsStore;
            o.CalendarStore = calendarStore;
        }).RequireAuthorization();

        try
        {
            await http.StartAsync().ConfigureAwait(false);
            this.server = http;
            this.contactsStore = contactsStore;
            this.calendarStore = calendarStore;
            this.logger.LogInformation("CardDAV/CalDAV serving on port {Port}", this.Port);
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "CardDAV/CalDAV couldn't start on port {Port}", this.Port);
            this.Error = this.l.CouldntStartFormat(this.Port, ex.Message);
            await http.DisposeAsync().ConfigureAwait(false);
            contactsStore?.Dispose();
            calendarStore?.Dispose();
        }
    }

    async Task StopServerAsync()
    {
        if (this.server is not { } server)
            return;
        this.server = null;
        var contactsStore = this.contactsStore;
        var calendarStore = this.calendarStore;
        this.contactsStore = null;
        this.calendarStore = null;
        try
        {
            await server.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            await server.DisposeAsync().ConfigureAwait(false);
            contactsStore?.Dispose();
            calendarStore?.Dispose();
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Devices
    // ---------------------------------------------------------------------------------------------

    /// <summary>A new device: its user name and its password, which is shown this once and never again.</summary>
    public (DavDevice Device, string Password) AddDevice(string name)
    {
        name = String.IsNullOrWhiteSpace(name) ? this.l.ADevice : name.Trim();
        var devices = this.Devices.ToList();
        var user = UserName(name, devices.Select(d => d.UserName).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var password = NewPassword();
        var now = DateTimeOffset.UtcNow;
        var device = new DavDevice(Guid.NewGuid().ToString("N"), name, user, now, now);
        this.secrets.Set(SecretPrefix + device.Id, Hash(password));
        devices.Add(device);
        this.settings.DavDevices = devices.Select(d => d.Encode()).ToList();
        this.Changed?.Invoke(this, EventArgs.Empty);
        return (device, password);
    }

    public void RemoveDevice(string id)
    {
        this.secrets.Set(SecretPrefix + id, null);
        this.settings.DavDevices = this.Devices.Where(d => d.Id != id).Select(d => d.Encode()).ToList();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Basic credentials against the devices: the user name finds one, the password's hash must match its own.</summary>
    ValueTask<ClaimsPrincipal?> ValidateAsync(string user, string password, CancellationToken cancellationToken)
    {
        var device = this.Devices.FirstOrDefault(d => String.Equals(d.UserName, user, StringComparison.OrdinalIgnoreCase));
        var stored = device == null ? null : this.secrets.Get(SecretPrefix + device.Id);
        var given = Hash(password.Replace("-", "").Replace(" ", "").ToLowerInvariant());
        var ok = device != null && stored != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(stored), Encoding.ASCII.GetBytes(given));
        if (!ok)
        {
            this.logger.LogWarning("CardDAV/CalDAV: a sign-in as {User} was refused", user);
            return ValueTask.FromResult<ClaimsPrincipal?>(null);
        }
        this.Seen(device!);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, device!.UserName)], "Basic");
        return ValueTask.FromResult<ClaimsPrincipal?>(new ClaimsPrincipal(identity));
    }

    /// <summary>A device seen now, written down at most every few minutes: a phone syncing sends many requests.</summary>
    void Seen(DavDevice device)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - device.LastSeen < SeenEvery)
            return;
        // Written on the main thread, like Settings' own adds and removes: this runs on the server's, where two requests at
        // once would write over each other and settings would say they changed off the main thread. Checked again there, so
        // a burst of requests writes once.
        this.dispatcher.Dispatch(() =>
        {
            var current = this.Devices.FirstOrDefault(d => d.Id == device.Id);
            if (current == null || now - current.LastSeen < SeenEvery)
                return;
            this.settings.DavDevices = this.Devices.Select(d => d.Id == device.Id ? d with { LastSeen = now } : d).Select(d => d.Encode()).ToList();
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>"allans-iphone": the name in lower case, letters and digits only, made unique.</summary>
    internal static string UserName(string name, IReadOnlySet<string> taken)
    {
        var slug = new string(name.ToLowerInvariant().Select(c => Char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        while (slug.Contains("--"))
            slug = slug.Replace("--", "-");
        slug = slug.Trim('-');
        if (slug.Length == 0)
            slug = "device";
        if (slug.Length > 24)
            slug = slug[..24].TrimEnd('-');
        var user = slug;
        for (var n = 2; taken.Contains(user); n++)
            user = $"{slug}-{n}";
        return user;
    }

    /// <summary>Four groups of four, like an app-specific password: "k7qm-3xpa-…". About 80 bits, typed on a phone once.</summary>
    internal static string NewPassword()
    {
        var chars = Enumerable.Range(0, 16).Select(_ => PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)]).ToArray();
        return String.Join("-", Enumerable.Range(0, 4).Select(i => new string(chars, i * 4, 4)));
    }

    /// <summary>The SHA-256 of a password without its dashes, in hex: the password is random enough that nothing slower is needed.</summary>
    internal static string Hash(string password)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password.Replace("-", "").ToLowerInvariant())));

    public void Dispose() => _ = this.StopServerAsync();
}
