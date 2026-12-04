using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Shiny.Net.Discovery;

namespace Notcho.AirPlay;

/// <summary>What the receiver offers devices.</summary>
public sealed record AirPlayOptions
{
    /// <summary>The name devices list it under.</summary>
    public required string Name { get; init; }

    /// <summary>The display offered: devices encode their screen at this size.</summary>
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public int MaxFps { get; init; } = 60;

    /// <summary>
    /// The control channel's port, when it's free; any other otherwise (what's advertised is what's bound). Not
    /// 7000 or 5000: macOS's own AirPlay AirPlay holds those.
    /// </summary>
    public int Port { get; init; } = 7100;

    /// <summary>Devices may send H.265 (needed above 1080p); otherwise only H.264.</summary>
    public bool H265 { get; init; }

    /// <summary>A device has to type a 4-digit code, shown on this computer (see <see cref="AirPlayReceiver.CodeShown"/>), before it can mirror.</summary>
    public bool RequireCode { get; init; }
}

/// <summary>
/// Advertises the receiver on the network and takes devices' connections, one <see cref="AirPlayConnection"/>
/// each. Disposing stops advertising and drops every connection.
/// </summary>
public sealed class AirPlayReceiver : IAsyncDisposable
{
    readonly AirPlayIdentity identity;
    readonly IMdnsManager mdns;
    readonly ILogger logger;
    readonly IFairPlay fairPlay;
    readonly CodeGate codes = new();
    readonly CancellationTokenSource stop = new();
    readonly List<IMdnsPublication> publications = [];
    readonly List<AirPlayConnection> connections = [];
    TcpListener? listener;
    Task? accepting;

    public AirPlayReceiver(AirPlayIdentity identity, IMdnsManager mdns, IFairPlay fairPlay, AirPlayOptions options, ILogger logger)
    {
        this.identity = identity;
        this.mdns = mdns;
        this.fairPlay = fairPlay;
        this.codes.Shown += (_, shown) => this.CodeShown?.Invoke(this, shown);
        this.Options = options;
        this.logger = logger;
    }

    public AirPlayOptions Options { get; }

    /// <summary>The name it's advertised under: the responder renames on a clash ("Notcho (2)").</summary>
    public string? AdvertisedName { get; private set; }

    /// <summary>The control channel's port.</summary>
    public int Port { get; private set; }

    /// <summary>A device connected; it's told apart from the others by its connection.</summary>
    public event EventHandler<AirPlayConnection>? Connected;

    /// <summary>
    /// A device needs the code to connect (with <see cref="AirPlayOptions.RequireCode"/>): show it, until a device
    /// connects or the next code. Null when it no longer needs showing.
    /// </summary>
    public event EventHandler<string?>? CodeShown;

    /// <summary>A device's connection closed.</summary>
    public event EventHandler<AirPlayConnection>? Disconnected;

    public IReadOnlyList<AirPlayConnection> Connections
    {
        get
        {
            lock (this.connections)
                return this.connections.ToList();
        }
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        this.listener = Listen(this.Options.Port);
        this.Port = ((IPEndPoint)this.listener.LocalEndpoint).Port;
        this.logger.LogInformation("AirPlay listening on port {Port}", this.Port);

        var airplay = await this.mdns.Publish(new MdnsServiceRegistration(AirPlayRecords.AirPlayInstance(this.Options.Name), AirPlayRecords.AirPlayService, this.Port)
        {
            TxtRecords = AirPlayRecords.AirPlayTxt(this.identity, this.Options).ToDictionary()
        }, ct);
        this.publications.Add(airplay);
        this.AdvertisedName = airplay.InstanceName;

        var raop = await this.mdns.Publish(new MdnsServiceRegistration(AirPlayRecords.RaopInstance(this.identity, this.AdvertisedName), AirPlayRecords.RaopService, this.Port)
        {
            TxtRecords = AirPlayRecords.RaopTxt(this.identity, this.Options).ToDictionary()
        }, ct);
        this.publications.Add(raop);
        this.logger.LogInformation("AirPlay advertised as {Name} ({Raop})", this.AdvertisedName, raop.InstanceName);

        this.accepting = this.AcceptAsync(this.stop.Token);
    }

    /// <summary>The preferred port, or any free one when something else has it. Both IPv4 and IPv6.</summary>
    static TcpListener Listen(int port)
    {
        try
        {
            return Start(port);
        }
        catch (SocketException)
        {
            return Start(0);
        }

        static TcpListener Start(int port)
        {
            var listener = new TcpListener(IPAddress.IPv6Any, port);
            listener.Server.DualMode = true;
            listener.Start();
            return listener;
        }
    }

    async Task AcceptAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var client = await this.NextClientAsync(ct);
            if (client != null)
            {
                var connection = new AirPlayConnection(client, this.identity, this.Options, this.fairPlay, this.codes, this.AdvertisedName ?? this.Options.Name, this.logger);
                lock (this.connections)
                    this.connections.Add(connection);
                this.Connected?.Invoke(this, connection);
                _ = this.RunAsync(connection, ct);
            }
        }
    }

    /// <summary>The next device to connect; null when accepting failed or the receiver stopped.</summary>
    async Task<TcpClient?> NextClientAsync(CancellationToken ct)
    {
        try
        {
            return await this.listener!.AcceptTcpClientAsync(ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return null;
        }
        catch (SocketException ex)
        {
            this.logger.LogWarning(ex, "AirPlay couldn't accept a connection");
            return null;
        }
    }

    async Task RunAsync(AirPlayConnection connection, CancellationToken ct)
    {
        try
        {
            await connection.RunAsync(ct);
        }
        finally
        {
            lock (this.connections)
                this.connections.Remove(connection);
            await connection.DisposeAsync();
            this.Disconnected?.Invoke(this, connection);
        }
    }

    public async ValueTask DisposeAsync()
    {
        this.stop.Cancel();
        foreach (var publication in this.publications)
            await publication.DisposeAsync();
        this.publications.Clear();
        this.listener?.Stop();
        if (this.accepting != null)
            await this.accepting;
        foreach (var connection in this.Connections)
            await connection.DisposeAsync();
        this.stop.Dispose();
    }
}
