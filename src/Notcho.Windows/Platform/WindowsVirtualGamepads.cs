using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Exceptions;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using Notcho.Deck;
using Notcho.Platform;
using IVirtualGamepad = Notcho.Platform.IVirtualGamepad;

namespace Notcho.Windows;

/// <summary>
/// Phones' controllers on Windows: an Xbox 360 controller each, plugged into the ViGEmBus driver, which every game (XInput,
/// DirectInput, Steam) sees as the real thing. The driver is installed once, separately; until it is, Settings says so and
/// links to it. A game's rumble comes back through the driver and on to the phone.
/// </summary>
/// <remarks>
/// One <see cref="ViGEmClient"/> (one handle to the bus) for every controller, made the first time it's needed. ViGEmBus is
/// x64 and x86 only: on an ARM PC there's no driver to talk to.
/// </remarks>
[Singleton]
sealed class WindowsVirtualGamepads(ILogger<WindowsVirtualGamepads> logger, Notcho.Windows.WindowsVirtualGamepadsLocalized l) : IVirtualGamepads, IDisposable
{
    const string DriverPage = "https://github.com/nefarius/ViGEmBus/releases/latest";

    readonly Lock gate = new();
    ViGEmClient? client;
    string? problem;
    bool tried;

    public VirtualGamepadKind Kind => VirtualGamepadKind.Controller;

    public bool NeedsTrust => false;

    public void RequestTrust() { }

    public string? Problem
    {
        get
        {
            lock (this.gate)
            {
                this.Connect();
                return this.problem;
            }
        }
    }

    public string? ProblemLink => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? null : DriverPage;

    public IVirtualGamepad Create(int player, GamepadKeyMap keys)
    {
        lock (this.gate)
        {
            this.Connect();
            if (this.client is not { } bus)
                throw new InvalidOperationException(this.problem);
            var controller = bus.CreateXbox360Controller();
            try
            {
                controller.AutoSubmitReport = false;
                controller.Connect();
            }
            catch
            {
                // Not plugged in: the target the bus allocated for it is freed all the same.
                (controller as IDisposable)?.Dispose();
                throw;
            }
            return new Pad(controller);
        }
    }

    /// <summary>
    /// Opens the bus, once; a failure is remembered as the problem, and tried again only when asked again after it (Settings'
    /// "Check again", or the next phone), so a driver installed while Notcho runs is found.
    /// </summary>
    void Connect()
    {
        if (this.client != null)
            return;
        if (this.tried && this.problem != null)
        {
            this.tried = false;
            return;
        }
        this.tried = true;
        if (RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            this.problem = l.NoArm;
            return;
        }
        this.OpenBus();
    }

    /// <summary>
    /// Everything that needs the ViGEm library, on its own and never inlined: .NET loads a library to compile a method that uses
    /// it, and this one unpacks its files as it loads. In with the rest, an ARM PC did all that to be told there's no driver for
    /// it, with Settings' Deck page waiting on it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    void OpenBus()
    {
        try
        {
            this.client = new ViGEmClient();
            this.problem = null;
        }
        catch (VigemBusNotFoundException)
        {
            this.problem = l.InstallDriver;
        }
        catch (Exception ex) when (ex is VigemBusAccessFailedException or VigemBusInvalidHandleException or DllNotFoundException or BadImageFormatException or TypeInitializationException)
        {
            logger.LogWarning(ex, "Couldn't open ViGEmBus");
            this.problem = l.CouldntOpenFormat(ex.Message);
        }
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.client?.Dispose();
            this.client = null;
        }
    }

    /// <summary>One player's Xbox 360 controller: the whole report set from each state and sent at once.</summary>
    sealed class Pad : IVirtualGamepad
    {
        static readonly (int Button, Xbox360Button Xbox)[] Buttons =
        [
            (GamepadButtons.A, Xbox360Button.A), (GamepadButtons.B, Xbox360Button.B), (GamepadButtons.X, Xbox360Button.X), (GamepadButtons.Y, Xbox360Button.Y),
            (GamepadButtons.LeftShoulder, Xbox360Button.LeftShoulder), (GamepadButtons.RightShoulder, Xbox360Button.RightShoulder),
            (GamepadButtons.Back, Xbox360Button.Back), (GamepadButtons.Start, Xbox360Button.Start), (GamepadButtons.Guide, Xbox360Button.Guide),
            (GamepadButtons.LeftStick, Xbox360Button.LeftThumb), (GamepadButtons.RightStick, Xbox360Button.RightThumb),
            (GamepadButtons.Up, Xbox360Button.Up), (GamepadButtons.Down, Xbox360Button.Down), (GamepadButtons.Left, Xbox360Button.Left), (GamepadButtons.Right, Xbox360Button.Right)
        ];

        readonly IXbox360Controller controller;
        readonly Lock gate = new();
        bool disposed;

        public Pad(IXbox360Controller controller)
        {
            this.controller = controller;
            controller.FeedbackReceived += this.OnFeedback;
        }

        public bool CanRumble => true;

        public event Action<double, double>? Rumble;

        public void Update(GamepadState state)
        {
            lock (this.gate)
            {
                if (this.disposed)
                    return;
                foreach (var (button, xbox) in Buttons)
                    this.controller.SetButtonState(xbox, state.Held(button));
                // The phone's y is down positive, as a page is; an Xbox stick's is up positive.
                this.controller.SetAxisValue(Xbox360Axis.LeftThumbX, Axis(state.LeftX));
                this.controller.SetAxisValue(Xbox360Axis.LeftThumbY, Axis(-state.LeftY));
                this.controller.SetAxisValue(Xbox360Axis.RightThumbX, Axis(state.RightX));
                this.controller.SetAxisValue(Xbox360Axis.RightThumbY, Axis(-state.RightY));
                this.controller.SetSliderValue(Xbox360Slider.LeftTrigger, (byte)Math.Round(state.LeftTrigger * 255));
                this.controller.SetSliderValue(Xbox360Slider.RightTrigger, (byte)Math.Round(state.RightTrigger * 255));
                this.controller.SubmitReport();
            }
        }

        static short Axis(double value) => (short)Math.Round(Math.Clamp(value, -1, 1) * Int16.MaxValue);

        void OnFeedback(object sender, Xbox360FeedbackReceivedEventArgs e) => this.Rumble?.Invoke(e.LargeMotor / 255.0, e.SmallMotor / 255.0);

        public void Dispose()
        {
            lock (this.gate)
            {
                if (this.disposed)
                    return;
                this.disposed = true;
                this.controller.FeedbackReceived -= this.OnFeedback;
                try
                {
                    this.controller.Disconnect();
                }
                catch (Exception)
                {
                    // Unplugged already, or the bus went away.
                }
                try
                {
                    // Unplugging only takes it off the bus: the target (its driver-side allocation and the notification
                    // thread that brings rumble) is freed by disposing it. The interface doesn't say it's IDisposable;
                    // the target behind it is.
                    (this.controller as IDisposable)?.Dispose();
                }
                catch (Exception)
                {
                    // The bus went away first: nothing more can be let go of.
                }
            }
        }
    }
}
