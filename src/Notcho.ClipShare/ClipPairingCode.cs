using System.Security.Cryptography;

namespace Notcho.ClipShare;

/// <summary>
/// The 6-digit code another Notcho pairs with, shown only while this one is asked to pair. It lasts
/// <see cref="Lifetime"/>, is used up by a pairing, and is replaced after <see cref="MaxFailures"/> wrong tries (each
/// try is one guess: SRP gives nothing to guess at offline).
/// </summary>
public sealed class ClipPairingCode : IDisposable
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public const int MaxFailures = 5;
    public const int Digits = 6;

    readonly TimeProvider time;
    readonly Lock gate = new();
    ITimer? expiry;
    int failures;

    public ClipPairingCode(TimeProvider time) => this.time = time;

    /// <summary>The code now; null while not pairing.</summary>
    public string? Code { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>The code appeared, changed or went. May be raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Shows a fresh code, until <see cref="Stop"/> or it runs out.</summary>
    public void Start()
    {
        lock (this.gate)
        {
            this.Code = RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, Digits)).ToString(new string('0', Digits));
            this.ExpiresAt = this.time.GetUtcNow() + Lifetime;
            this.failures = 0;
            this.expiry?.Dispose();
            this.expiry = this.time.CreateTimer(_ => this.Stop(), null, Lifetime, Timeout.InfiniteTimeSpan);
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop()
    {
        lock (this.gate)
        {
            if (this.Code == null)
                return;
            this.expiry?.Dispose();
            this.expiry = null;
            this.Code = null;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The code to check a try against, or null when there isn't one (or it has run out).</summary>
    public string? Current()
    {
        lock (this.gate)
            return this.Code != null && this.time.GetUtcNow() < this.ExpiresAt ? this.Code : null;
    }

    /// <summary>A pairing went through: the code is used up.</summary>
    public void Used() => this.Stop();

    /// <summary>A wrong try. Too many in a row and a new code takes its place.</summary>
    public void Failed()
    {
        bool replace;
        lock (this.gate)
        {
            this.failures++;
            replace = this.Code != null && this.failures >= MaxFailures;
        }
        if (replace)
            this.Start();
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.expiry?.Dispose();
            this.expiry = null;
        }
    }
}
