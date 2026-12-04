using System.Diagnostics;

namespace Notcho.AirPlay;

/// <summary>
/// The FairPlay steps of a connection: answering the two <c>/fp-setup</c> requests and unwrapping the stream
/// key SETUP sends. Done by a separate program (notcho-fairplay, built from playfair, which is GPL) that this
/// talks to over its standard input and output.
/// </summary>
public interface IFairPlay
{
    /// <summary>The reply to the first, 16-byte <c>/fp-setup</c>: 142 bytes.</summary>
    Task<byte[]> SetupAsync(byte[] request, CancellationToken ct = default);

    /// <summary>The reply to the second, 164-byte <c>/fp-setup</c>: 32 bytes.</summary>
    Task<byte[]> HandshakeAsync(byte[] request, CancellationToken ct = default);

    /// <summary>The 16-byte AES key inside SETUP's 72-byte <c>ekey</c>, using the handshake's 164 bytes.</summary>
    Task<byte[]> DecryptAsync(byte[] handshake, byte[] ekey, CancellationToken ct = default);
}

/// <summary>
/// notcho-fairplay, run once and kept: requests go to it one at a time. Started again after anything goes wrong
/// in the middle of a request (it died, hung, or the device hung up while it was being asked), as what it sends
/// next would otherwise be read as the answer to the next request.
/// </summary>
public sealed class FairPlayProcess : IFairPlay, IDisposable
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    readonly string path;
    readonly SemaphoreSlim gate = new(1, 1);
    Process? process;

    public FairPlayProcess(string path) => this.path = path;

    /// <summary>The helper is where it should be.</summary>
    public bool IsAvailable => File.Exists(this.path);

    public Task<byte[]> SetupAsync(byte[] request, CancellationToken ct = default) => this.CallAsync(1, request, ct);

    public Task<byte[]> HandshakeAsync(byte[] request, CancellationToken ct = default) => this.CallAsync(2, request, ct);

    public Task<byte[]> DecryptAsync(byte[] handshake, byte[] ekey, CancellationToken ct = default) => this.CallAsync(3, [.. handshake, .. ekey], ct);

    async Task<byte[]> CallAsync(byte op, byte[] payload, CancellationToken ct)
    {
        await this.gate.WaitAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        byte[] head;
        byte[] reply;
        try
        {
            var helper = this.Running();
            var input = helper.StandardInput.BaseStream;
            await input.WriteAsync(new[] { op, (byte)(payload.Length >> 8), (byte)payload.Length }, timeout.Token);
            await input.WriteAsync(payload, timeout.Token);
            await input.FlushAsync(timeout.Token);

            var output = helper.StandardOutput.BaseStream;
            head = new byte[3];
            await output.ReadExactlyAsync(head, timeout.Token);
            reply = new byte[(head[1] << 8) | head[2]];
            await output.ReadExactlyAsync(reply, timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Given up on part way through: whatever's left of the reply would be taken for the next one's.
            this.Kill();
            throw;
        }
        catch (Exception ex)
        {
            // It died, hung, or was never started properly: the next call starts it afresh.
            this.Kill();
            throw new IOException("The FairPlay helper stopped.", ex);
        }
        finally
        {
            this.gate.Release();
        }

        if (head[0] != 0)
            throw new InvalidDataException($"FairPlay refused request {op} ({payload.Length} bytes, status {head[0]}).");
        return reply;
    }

    Process Running()
    {
        if (this.process is { HasExited: false } running)
            return running;

        this.Kill();
        if (!this.IsAvailable)
            throw new FileNotFoundException("The FairPlay helper isn't in the app.", this.path);

        var start = new ProcessStartInfo(this.path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        this.process = Process.Start(start) ?? throw new IOException("The FairPlay helper didn't start.");
        return this.process;
    }

    void Kill()
    {
        try
        {
            if (this.process is { HasExited: false } running)
                running.Kill();
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        this.process?.Dispose();
        this.process = null;
    }

    public void Dispose()
    {
        this.Kill();
        this.gate.Dispose();
    }
}
