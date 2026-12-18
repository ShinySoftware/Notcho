using System.Buffers;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// The Microphone page's module (<c>/api/p/microphone</c>): a paired phone's microphone heard by Dictation, the
/// Assistant's voice or live captions, whichever the phone picks, for a computer without a microphone or someone walking
/// about while they present. While it's attached, the listening every feature shares hears it, so whatever else listens
/// hears the phone too. Behind the <c>microphone</c> grant (<see cref="MicrophoneGrant"/>), off for a new phone, since what's said is
/// typed on the computer.
/// </summary>
/// <remarks>
/// <para>
/// A socket rather than a hub: the audio is a steady stream of frames one way, a fifth of a second each, sent by the page's
/// script straight from the browser's audio thread, in order down one connection; and however the socket ends (the phone
/// slept, walked out of range, was revoked), <see cref="RunAsync"/>'s <c>finally</c> lets go at once. The server's HTTP
/// fallback carries the same frames where a WebSocket won't open.
/// </para>
/// <para>
/// The phone's button down attaches it as the microphone (<see cref="PhoneMicrophone.TryBegin"/>, which starts the
/// listening again on the phone if anything's listening) before the input is started
/// (<see cref="IVoiceInput.StartRemotelyAsync"/>; Dictation and the Assistant's voice take their turn through
/// <see cref="VoiceInputs"/>), so nothing said while it starts is lost. Up ends the audio, then stops the input, which uses what it heard: Dictation
/// types it. The phone stays attached until the input stops listening, so the Assistant reading its reply listens for
/// the phone, not the computer's microphone. A phone that goes mid-word, or sends nothing for <see cref="QuietFor"/>
/// (the HTTP fallback notices a phone gone only slowly), is stopped the same way.
/// </para>
/// </remarks>
public sealed class MicrophoneModule : IDeckSocketModule
{
    /// <summary>No audio for this long while talking: the phone is taken to have gone.</summary>
    public static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(2);

    /// <summary>How long an input started from the phone has to begin listening before it's taken to have stopped.</summary>
    public static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(2);

    /// <summary>How often each phone's status, the quiet and the input are looked at again.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(500);

    static readonly DeckSocketOptions SocketOptions = new() { MaxFrame = MicrophoneRoutes.MaxFrame, Outbox = 8 };

    readonly PhoneMicrophone phone;
    readonly IReadOnlyList<IVoiceInput> inputs;
    readonly Func<SpeechEngine?> engine;
    readonly string pageName;
    readonly string needsModel;
    readonly TimeProvider time;
    readonly ILogger logger;

    public MicrophoneModule(SpeechToText speech, IEnumerable<IVoiceInput> inputs, MicrophoneModuleLocalized l, TimeProvider time, ILogger<MicrophoneModule> logger)
        : this(speech.Phone, inputs, () => speech.PhoneEngine, l.Microphone, l.NeedsModel, time, logger)
    {
    }

    /// <summary>Over any inputs and engine rule: the tests' fakes, with their clock.</summary>
    internal MicrophoneModule(PhoneMicrophone phone, IEnumerable<IVoiceInput> inputs, Func<SpeechEngine?> engine, string pageName, string needsModel, TimeProvider time, ILogger logger)
    {
        this.phone = phone;
        this.inputs = inputs.Where(i => i.CanStartRemotely).OrderBy(i => i.RemoteOrder).ToList();
        this.engine = engine;
        this.pageName = pageName;
        this.needsModel = needsModel;
        this.time = time;
        this.logger = logger;
    }

    public string Id => MicrophoneRoutes.Module;

    public DeckPageInfo Info => new(this.pageName, "mic");

    /// <summary>Wherever there's something to talk to (Dictation, the Assistant's voice, live captions). Turned off, the page stays and says so.</summary>
    public bool IsShown => this.inputs.Count > 0;

    /// <summary>Never raised: which features can be talked to doesn't change while Notcho runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public string? Grant => MicrophoneGrant.GrantId;

    public DeckSocketOptions Socket => SocketOptions;

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        var connection = new Connection(peer);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(closed);
        var watching = this.WatchAsync(connection, stop.Token);
        try
        {
            await this.SendStatusAsync(connection);
            await foreach (var frame in peer.ReceiveAsync(MicrophoneJson.Default.MicrophoneFrame))
            {
                await connection.Gate.WaitAsync(CancellationToken.None);
                try
                {
                    await this.OnFrameAsync(connection, frame);
                }
                finally
                {
                    connection.Gate.Release();
                }
            }
        }
        finally
        {
            stop.Cancel();
            try
            {
                await watching;
            }
            catch (OperationCanceledException)
            {
                // Stopped with the phone.
            }
            await this.LeaveAsync(connection);
        }
    }

    /// <summary>
    /// The phone's socket ended, however it did: gone mid-word, what was heard is used, as letting go does, and it's no
    /// longer the microphone.
    /// </summary>
    internal async Task LeaveAsync(Connection connection)
    {
        await this.StopTalkingAsync(connection, null);
        connection.Input = null;
        this.phone.Detach(connection.Peer.DeviceId);
    }

    /// <summary>One frame from the phone, under its gate: for <see cref="RunAsync"/>, and the tests.</summary>
    internal async Task OnFrameAsync(Connection connection, MicrophoneFrame frame)
    {
        switch (frame.T)
        {
            case MicrophoneMessages.Start:
                await this.StartTalkingAsync(connection, frame.Input);
                break;
            case MicrophoneMessages.Audio:
                this.Hear(connection, frame.Audio);
                break;
            case MicrophoneMessages.Stop:
                await this.StopTalkingAsync(connection, null);
                break;
        }
    }

    /// <summary>The button went down: the phone attached as the microphone, then the input started.</summary>
    async Task StartTalkingAsync(Connection connection, string? inputId)
    {
        if (connection.Talking)
            return;
        var input = this.inputs.FirstOrDefault(i => i.Id == inputId);
        if (input == null || this.Problem(input) != null)
        {
            await this.SendStatusAsync(connection);
            await Send(connection, new MicrophoneFrame(MicrophoneMessages.Stopped, Input: inputId, Why: MicrophoneStops.NotReady));
            return;
        }
        if (!this.phone.TryBegin(connection.Peer.DeviceId))
        {
            await Send(connection, new MicrophoneFrame(MicrophoneMessages.Stopped, Input: inputId, Why: MicrophoneStops.Busy));
            return;
        }

        connection.Input = input;
        connection.Talking = true;
        connection.StartedAt = connection.LastAudio = this.time.GetUtcNow();
        try
        {
            await input.StartRemotelyAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "{Input} couldn't start from a phone", input.Id);
            connection.Talking = false;
            this.phone.EndTalk(connection.Peer.DeviceId);
            this.phone.Detach(connection.Peer.DeviceId);
            connection.Input = null;
            await Send(connection, new MicrophoneFrame(MicrophoneMessages.Stopped, Input: inputId, Why: MicrophoneStops.Failed));
            return;
        }
        await Send(connection, new MicrophoneFrame(MicrophoneMessages.Talking, Input: input.Id));
    }

    /// <summary>A fifth of a second of audio, decoded straight into a rented buffer and passed to the microphone.</summary>
    void Hear(Connection connection, string? audio)
    {
        if (!connection.Talking || String.IsNullOrEmpty(audio))
            return;
        var buffer = ArrayPool<byte>.Shared.Rent(audio.Length / 4 * 3 + 3);
        try
        {
            if (Convert.TryFromBase64String(audio, buffer, out var length))
                this.phone.Write(connection.Peer.DeviceId, buffer.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        connection.LastAudio = this.time.GetUtcNow();
    }

    /// <summary>
    /// Talking ends: the audio first (so the recognizer has the last words), then the input, which uses what it heard.
    /// With a reason, the phone is told it stopped from this side.
    /// </summary>
    async Task StopTalkingAsync(Connection connection, string? why)
    {
        if (!connection.Talking)
            return;
        connection.Talking = false;
        this.phone.EndTalk(connection.Peer.DeviceId);
        var input = connection.Input;
        try
        {
            if (input != null)
                await input.StopRemotelyAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "{Input} couldn't stop for a phone", input?.Id);
        }
        if (why != null)
            await Send(connection, new MicrophoneFrame(MicrophoneMessages.Stopped, Input: input?.Id, Why: why));
    }

    /// <summary>
    /// Every <see cref="CheckEvery"/>: the status sent again when it's changed; a phone gone quiet, or an input that
    /// stopped listening on the computer, stopped; and the phone let go of as the microphone once the input it started is
    /// done with it.
    /// </summary>
    async Task WatchAsync(Connection connection, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(CheckEvery, this.time, ct);
            await connection.Gate.WaitAsync(ct);
            try
            {
                await this.CheckAsync(connection);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this.logger.LogDebug(ex, "Checking a phone's microphone");
            }
            finally
            {
                connection.Gate.Release();
            }
        }
    }

    /// <summary>One look at a phone (under its gate, as its frames are handled): for <see cref="WatchAsync"/>, and the tests.</summary>
    internal async Task CheckAsync(Connection connection)
    {
        await this.SendStatusAsync(connection);
        var now = this.time.GetUtcNow();
        if (connection.Talking && now - connection.LastAudio >= QuietFor)
            await this.StopTalkingAsync(connection, MicrophoneStops.Quiet);
        else if (connection.Talking && now - connection.StartedAt >= StartGrace && connection.Input is { IsListening: false })
            await this.StopTalkingAsync(connection, MicrophoneStops.Ended);

        if (!connection.Talking && connection.Input is { IsListening: false })
        {
            connection.Input = null;
            this.phone.Detach(connection.Peer.DeviceId);
        }
    }

    /// <summary>Why <paramref name="input"/> can't hear a phone now: its own reason, else no model; null when it can.</summary>
    string? Problem(IVoiceInput input) => input.RemoteProblem ?? (this.engine() == null ? this.needsModel : null);

    /// <summary>What the phone can talk to, sent when it differs from what it was last sent.</summary>
    async Task SendStatusAsync(Connection connection)
    {
        var engine = this.engine();
        var inputs = this.inputs.Select(i => (Input: i, Problem: this.Problem(i))).Select(p => new MicrophoneInput(p.Input.Id, p.Input.Name, p.Problem == null, p.Problem)).ToList();
        var key = String.Join('|', inputs.Select(i => $"{i.Id}:{i.Name}:{i.Message}")) + engine;
        if (key == connection.Told)
            return;
        connection.Told = key;
        var frame = new MicrophoneFrame(MicrophoneMessages.Status, Inputs: inputs, Engine: engine?.ToString().ToLowerInvariant(), Message: engine == null ? this.needsModel : null);
        await Send(connection, frame);
    }

    static ValueTask Send(Connection connection, MicrophoneFrame frame) => connection.Peer.SendAsync(frame, MicrophoneJson.Default.MicrophoneFrame);

    /// <summary>One phone on the page. Its frames and its checks take turns (<see cref="Gate"/>).</summary>
    internal sealed class Connection(IDeckPeer peer)
    {
        public IDeckPeer Peer { get; } = peer;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>The input it started last, until it's done with the phone.</summary>
        public IVoiceInput? Input { get; set; }

        public bool Talking { get; set; }

        public DateTimeOffset StartedAt { get; set; }

        public DateTimeOffset LastAudio { get; set; }

        /// <summary>The status the phone was sent last, as a key.</summary>
        public string? Told { get; set; }
    }
}
