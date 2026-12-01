using System.Security.Cryptography;

namespace Notcho.Deck.Server;

/// <summary>
/// The 6-digit code a phone pairs with. A new one each time the server starts, every
/// <see cref="Lifetime"/>, after every successful pairing, and after <see cref="MaxFailures"/> wrong codes
/// in a row. Each code works once.
/// </summary>
public sealed class DeckPairing : IDisposable
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public const int MaxFailures = 10;
    public const int Digits = 6;

    readonly TimeProvider time;
    readonly Lock gate = new();
    ITimer? rotation;
    int failures;

    public DeckPairing(TimeProvider time) => this.time = time;

    /// <summary>The code now; null while the server is off.</summary>
    public string? Code { get; private set; }

    /// <summary>When the code changes by itself.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>The code changed. May be raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts handing out codes: a fresh one now, and every <see cref="Lifetime"/>.</summary>
    public void Start()
    {
        lock (this.gate)
        {
            this.rotation?.Dispose();
            this.rotation = this.time.CreateTimer(_ => this.Rotate(), null, Lifetime, Lifetime);
        }
        this.Rotate();
    }

    public void Stop()
    {
        lock (this.gate)
        {
            this.rotation?.Dispose();
            this.rotation = null;
            this.Code = null;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A new code now; the old one stops working.</summary>
    public void Rotate()
    {
        lock (this.gate)
        {
            this.Code = RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, Digits)).ToString(new string('0', Digits));
            this.ExpiresAt = this.time.GetUtcNow() + Lifetime;
            this.failures = 0;
            this.rotation?.Change(Lifetime, Lifetime);
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Whether <paramref name="code"/> is the code now. A right code is used up (a new one takes its place);
    /// too many wrong ones in a row replace it too.
    /// </summary>
    public bool TryUse(string? code)
    {
        bool rotate;
        bool matched;
        lock (this.gate)
        {
            var current = this.Code;
            var expired = this.time.GetUtcNow() >= this.ExpiresAt;
            var given = (code ?? "").Trim();
            matched = current != null && !expired && given.Length == current.Length &&
                CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(given), System.Text.Encoding.ASCII.GetBytes(current));
            if (!matched)
                this.failures++;
            rotate = current != null && (matched || expired || this.failures >= MaxFailures);
        }
        if (rotate)
            this.Rotate();
        return matched;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.rotation?.Dispose();
            this.rotation = null;
        }
    }
}
