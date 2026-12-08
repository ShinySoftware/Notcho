using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck;
using Notcho.Deck.Server;
using Notcho.Platform;

namespace Notcho.Services.Deck;

/// <summary>
/// Paired phones as game controllers, over the head's <see cref="IVirtualGamepads"/>: player 1 to 4, each the lowest free
/// when its phone opens the Gamepad page, plugged in while the switch in Settings is on and the computer can make one.
/// Pairing is all a phone needs otherwise: a controller can only press its own buttons (or, on a Mac, the keys its
/// player's map names), never type.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class DeckGamepads : IDeckGamepads
{
    readonly IVirtualGamepads? platform;
    readonly DeckSettings settings;
    readonly IDispatcher dispatcher;
    readonly ILogger<DeckGamepads> logger;
    readonly DeckGamepadsLocalized l;
    readonly Lock gate = new();
    readonly Dictionary<int, Player> players = [];
    volatile bool enabled;

    public DeckGamepads(IEnumerable<IVirtualGamepads> platforms, DeckSettings settings, IDispatcher dispatcher, ILogger<DeckGamepads> logger, Notcho.Services.Deck.DeckGamepadsLocalized l)
    {
        this.platform = platforms.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.l = l;
        this.enabled = settings.DeckGamepadsEnabled;
        settings.Changed += (_, key) =>
        {
            if (key != nameof(DeckSettings.DeckGamepadsEnabled))
                return;
            this.enabled = settings.DeckGamepadsEnabled;
            this.AccessChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>This head can make controllers at all.</summary>
    public bool IsAvailable => this.platform != null;

    public VirtualGamepadKind? PlatformKind => this.platform?.Kind;

    /// <summary>Why no controller can be made now; null when one can.</summary>
    public string? Problem => this.platform?.Problem;

    public string? ProblemLink => this.platform?.ProblemLink;

    public bool NeedsTrust => this.platform?.NeedsTrust == true;

    public void RequestTrust() => this.platform?.RequestTrust();

    public string Kind => this.platform?.Kind == VirtualGamepadKind.Keys ? "keys" : "xbox";

    public string Full => this.l.Full;

    public string PageName => this.l.PageName;

    public event EventHandler? AccessChanged;

    /// <summary>Someone joined or left: Settings shows who's which player. On the main thread.</summary>
    public event EventHandler? PlayersChanged;

    /// <summary>The phones playing now, by device id and player number.</summary>
    public IReadOnlyList<(int Player, string DeviceId)> Players
    {
        get
        {
            lock (this.gate)
                return this.players.OrderBy(p => p.Key).Select(p => (p.Key, p.Value.DeviceId)).ToList();
        }
    }

    public GamepadAccess Access
    {
        get
        {
            if (this.platform == null)
                return GamepadAccess.Unavailable;
            if (!this.enabled)
                return GamepadAccess.Off;
            if (this.platform.NeedsTrust)
                return GamepadAccess.NeedsPermission;
            return this.platform.Problem == null ? GamepadAccess.Allowed : GamepadAccess.Unavailable;
        }
    }

    public string Explain(GamepadAccess access) => access switch
    {
        GamepadAccess.Off => this.l.Off,
        GamepadAccess.NeedsPermission => this.l.NeedsPermission,
        GamepadAccess.Unavailable => this.platform?.Problem ?? this.l.Unavailable,
        _ => ""
    };

    /// <summary>Asks again whether the system allows key presses, and tells waiting phones if that changed.</summary>
    public void CheckAccess() => this.AccessChanged?.Invoke(this, EventArgs.Empty);

    public IDeckGamepad? Join(string deviceId)
    {
        if (this.platform is not { } platform || this.Access != GamepadAccess.Allowed)
            return null;
        Player player;
        lock (this.gate)
        {
            var number = Enumerable.Range(1, GamepadRoutes.MaxPlayers).FirstOrDefault(n => !this.players.ContainsKey(n));
            if (number == 0)
                return null;
            IVirtualGamepad pad;
            try
            {
                pad = platform.Create(number, GamepadKeyMap.Parse(this.settings.GamepadKeys(number)));
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Couldn't make a controller for player {Player}", number);
                return null;
            }
            player = new Player(this, number, deviceId, pad);
            this.players[number] = player;
        }
        this.logger.LogInformation("A phone is player {Player}", player.Number);
        this.dispatcher.Dispatch(() => this.PlayersChanged?.Invoke(this, EventArgs.Empty));
        return player;
    }

    void Leave(Player player)
    {
        lock (this.gate)
        {
            if (!this.players.TryGetValue(player.Number, out var current) || current != player)
                return;
            this.players.Remove(player.Number);
        }
        this.dispatcher.Dispatch(() => this.PlayersChanged?.Invoke(this, EventArgs.Empty));
        // A phone turned away because four were playing can come in now. Off this thread: a leaving controller is unplugged
        // under its socket's lock, and every socket is looked at again.
        ThreadPool.QueueUserWorkItem(_ => this.AccessChanged?.Invoke(this, EventArgs.Empty));
    }

    sealed class Player(DeckGamepads owner, int number, string deviceId, IVirtualGamepad pad) : IDeckGamepad
    {
        int disposed;

        public int Number { get; } = number;

        public string DeviceId { get; } = deviceId;

        int IDeckGamepad.Player => this.Number;

        public bool CanRumble => pad.CanRumble;

        public void Update(GamepadState state)
        {
            if (Volatile.Read(ref this.disposed) == 0)
                pad.Update(state);
        }

        public event Action<double, double>? Rumble
        {
            add => pad.Rumble += value;
            remove => pad.Rumble -= value;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.disposed, 1) != 0)
                return;
            try
            {
                pad.Update(GamepadState.Idle);
            }
            finally
            {
                pad.Dispose();
                owner.Leave(this);
            }
        }
    }
}
