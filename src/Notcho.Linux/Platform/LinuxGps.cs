using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Locations;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// Where the computer is, from GeoClue, the desktop's location service: near enough for the weather, from Wi-Fi or the
/// internet address. Only while asked; nothing is followed in the background.
/// </summary>
/// <remarks>
/// In place of Shiny.Gps.Linux's, which up to 7.3.1 writes its D-Bus arguments through a copy of the writer (see
/// <see cref="DBus.BodyWriter"/>) and so is disconnected by the bus before it can ask. Back to AddLinuxGps once that's fixed.
/// </remarks>
/// <param name="desktopId">The app's .desktop name, which GeoClue wants to know who's asking.</param>
sealed class LinuxGps(string desktopId, ILogger<LinuxGps> logger) : IGpsManager
{
    const string Service = "org.freedesktop.GeoClue2";
    const string ManagerPath = "/org/freedesktop/GeoClue2/Manager";
    const string ManagerInterface = "org.freedesktop.GeoClue2.Manager";
    const string ClientInterface = "org.freedesktop.GeoClue2.Client";
    const string LocationInterface = "org.freedesktop.GeoClue2.Location";
    /// <summary>GeoClue's "street" level. Where there's only an internet address to go by, it answers with the city.</summary>
    const uint Street = 6;

    readonly SemaphoreSlim gate = new(1, 1);
    AccessState status = AccessState.Unknown;
    GpsReading? lastReading;
    IDisposable? watch;
    string? client;

    public event EventHandler<GpsReading>? GpsReadingReceived;

    public GpsRequest? CurrentListener { get; private set; }

    /// <summary>What's been learned so far: GeoClue can't be asked without starting to locate.</summary>
    public AccessState GetCurrentStatus(GpsRequest request) => this.status;

    public Task<GpsReading?> GetLastReading(TimeSpan? timeout = null) => Task.FromResult(this.lastReading);

    /// <summary>Starts and stops locating, which is when GeoClue asks the desktop whether it may.</summary>
    public async Task<AccessState> RequestAccess(GpsRequest request)
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.client == null)
            {
                var connection = DBusConnection.System;
                var asking = await NewClientAsync(connection).ConfigureAwait(false);
                try
                {
                    await this.StartAsync(connection, asking).ConfigureAwait(false);
                    this.status = AccessState.Available;
                }
                finally
                {
                    await this.EndAsync(connection, asking).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            this.Learn(ex);
        }
        finally
        {
            this.gate.Release();
        }
        return this.status;
    }

    public async Task StartListener(GpsRequest request)
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        string? listening = null;
        try
        {
            if (this.client != null)
                throw new InvalidOperationException("There is already an active GPS listener");

            var connection = DBusConnection.System;
            listening = await NewClientAsync(connection).ConfigureAwait(false);
            // Before it starts: a place GeoClue already knows is sent straight away.
            this.watch = await connection.WatchSignalAsync(
                Service, listening, ClientInterface, "LocationUpdated",
                static (Message message, object? _) =>
                {
                    var reader = message.GetBodyReader();
                    reader.ReadObjectPathAsString();
                    return reader.ReadObjectPathAsString();
                },
                (Notification<string> n) =>
                {
                    if (n.HasValue)
                        _ = this.ReadAsync(connection, n.Value);
                },
                ObserverFlags.None,
                emitOnCapturedContext: false
            ).ConfigureAwait(false);
            await this.StartAsync(connection, listening).ConfigureAwait(false);
            this.client = listening;
            this.status = AccessState.Available;
            this.CurrentListener = request;
        }
        catch (Exception ex)
        {
            if (this.client == null)
            {
                this.watch?.Dispose();
                this.watch = null;
                this.Learn(ex);
                if (listening != null)
                    await this.EndAsync(DBusConnection.System, listening).ConfigureAwait(false);
            }
            throw;
        }
        finally
        {
            this.gate.Release();
        }
    }

    public async Task StopListener()
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            this.watch?.Dispose();
            this.watch = null;
            this.CurrentListener = null;
            if (this.client is { } listening)
            {
                this.client = null;
                await this.EndAsync(DBusConnection.System, listening).ConfigureAwait(false);
            }
        }
        finally
        {
            this.gate.Release();
        }
    }

    async Task ReadAsync(DBusConnection connection, string location)
    {
        try
        {
            var values = await DBus.GetAll(connection, Service, location, LocationInterface).ConfigureAwait(false);
            double Value(string name) => values[name].Unwrap().GetDouble();

            var reading = new GpsReading(new Position(Value("Latitude"), Value("Longitude")), Value("Accuracy"), DateTimeOffset.UtcNow, -1, 0, 0, -1, 0);
            this.lastReading = reading;
            this.GpsReadingReceived?.Invoke(this, reading);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't read the location GeoClue found");
        }
    }

    static Task<string> NewClientAsync(DBusConnection connection)
        => connection.CallMethodAsync(
            DBus.Call(connection, Service, ManagerPath, ManagerInterface, "GetClient"),
            static (Message reply, object? _) => reply.GetBodyReader().ReadObjectPathAsString()
        );

    /// <summary>Says who's asking and how near is near enough, and starts locating.</summary>
    async Task StartAsync(DBusConnection connection, string client)
    {
        await DBus.Set(connection, Service, client, ClientInterface, "DesktopId", (ref w) => w.WriteVariantString(desktopId)).ConfigureAwait(false);
        await DBus.Set(connection, Service, client, ClientInterface, "RequestedAccuracyLevel", (ref w) => w.WriteVariantUInt32(Street)).ConfigureAwait(false);
        await connection.CallMethodAsync(DBus.Call(connection, Service, client, ClientInterface, "Start")).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops locating and gives the client back. A client keeps to the desktop that was there when it was made: one used
    /// again after that desktop's agent went is refused for good, so each use has its own.
    /// </summary>
    async Task EndAsync(DBusConnection connection, string client)
    {
        try
        {
            await connection.CallMethodAsync(DBus.Call(connection, Service, ManagerPath, ManagerInterface, "DeleteClient", "o", (ref w) => w.WriteObjectPath(client))).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Couldn't give the GeoClue client back");
        }
    }

    /// <summary>
    /// What a failure says about access: turned down, no GeoClue here, or nothing at all. An old no isn't kept then, as
    /// it's not what's wrong now; an old yes is.
    /// </summary>
    void Learn(Exception ex)
    {
        this.status = (ex as DBusErrorReplyException)?.ErrorName switch
        {
            "org.freedesktop.DBus.Error.AccessDenied" => AccessState.Denied,
            "org.freedesktop.DBus.Error.ServiceUnknown" or "org.freedesktop.DBus.Error.NameHasNoOwner" => AccessState.NotSupported,
            _ => this.status == AccessState.Available ? AccessState.Available : AccessState.Unknown
        };
        logger.LogWarning(ex, "GeoClue didn't let Notcho locate");
    }
}
