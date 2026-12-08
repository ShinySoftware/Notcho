using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Phones' controllers on Linux: a uinput device each that says it's an Xbox 360 controller (Microsoft's vendor and product
/// ids, the xpad driver's buttons and axes), so SDL, Steam and every game map it as one. Games' rumble comes back as force
/// feedback: the effects a game uploads are kept, and playing one sends its motors to the phone.
/// </summary>
/// <remarks>
/// <para>
/// <c>/dev/uinput</c> belongs to root on most systems unless a udev rule hands it to the person at the computer (Steam
/// installs one). Without it Settings says what to add. 64-bit only: the event and force feedback structs are laid out
/// here as a 64-bit kernel has them.
/// </para>
/// </remarks>
[Singleton]
sealed class LinuxVirtualGamepads(ILogger<LinuxVirtualGamepads> logger, Notcho.Linux.LinuxVirtualGamepadsLocalized l) : IVirtualGamepads
{
    const string Device = "/dev/uinput";

    public VirtualGamepadKind Kind => VirtualGamepadKind.Controller;

    public bool NeedsTrust => false;

    public void RequestTrust() { }

    public string? ProblemLink => null;

    public string? Problem
    {
        get
        {
            if (!Environment.Is64BitProcess)
                return l.Only64Bit;
            if (!File.Exists(Device))
                return l.NoUinput;
            var fd = Uinput.Open(Device, Uinput.ReadWrite | Uinput.NonBlocking);
            if (fd < 0)
                return l.NoAccessFormat(Device);
            Uinput.Close(fd);
            return null;
        }
    }

    public IVirtualGamepad Create(int player, GamepadKeyMap keys)
    {
        if (this.Problem is { } problem)
            throw new InvalidOperationException(problem);
        return new Pad(player, logger);
    }

    /// <summary>One player's uinput controller, and the thread that answers its force feedback.</summary>
    sealed class Pad : IVirtualGamepad
    {
        static readonly (int Button, ushort Code)[] Buttons =
        [
            (GamepadButtons.A, Uinput.BtnSouth), (GamepadButtons.B, Uinput.BtnEast), (GamepadButtons.X, Uinput.BtnNorth), (GamepadButtons.Y, Uinput.BtnWest),
            (GamepadButtons.LeftShoulder, Uinput.BtnTl), (GamepadButtons.RightShoulder, Uinput.BtnTr),
            (GamepadButtons.Back, Uinput.BtnSelect), (GamepadButtons.Start, Uinput.BtnStart), (GamepadButtons.Guide, Uinput.BtnMode),
            (GamepadButtons.LeftStick, Uinput.BtnThumbL), (GamepadButtons.RightStick, Uinput.BtnThumbR)
        ];

        readonly int fd;
        readonly ILogger logger;
        readonly Lock gate = new();
        readonly Dictionary<short, (ushort Strong, ushort Weak)> effects = [];
        readonly Thread feedback;
        volatile bool disposed;
        bool released;

        public Pad(int player, ILogger logger)
        {
            this.logger = logger;
            this.fd = Uinput.Open(Device, Uinput.ReadWrite | Uinput.NonBlocking);
            if (this.fd < 0)
                throw new InvalidOperationException($"Couldn't open {Device}");
            try
            {
                Uinput.Setup(this.fd, $"Notcho Phone Controller {player}");
            }
            catch
            {
                Uinput.Close(this.fd);
                throw;
            }
            this.feedback = new Thread(this.Feedback) { IsBackground = true, Name = $"Controller {player} rumble" };
            this.feedback.Start();
        }

        public bool CanRumble => true;

        public event Action<double, double>? Rumble;

        public void Update(GamepadState state)
        {
            lock (this.gate)
            {
                if (this.disposed)
                    return;
                var events = new List<(ushort Type, ushort Code, int Value)>();
                foreach (var (button, code) in Buttons)
                    events.Add((Uinput.EvKey, code, state.Held(button) ? 1 : 0));
                events.Add((Uinput.EvAbs, Uinput.AbsX, Axis(state.LeftX)));
                events.Add((Uinput.EvAbs, Uinput.AbsY, Axis(state.LeftY)));
                events.Add((Uinput.EvAbs, Uinput.AbsRx, Axis(state.RightX)));
                events.Add((Uinput.EvAbs, Uinput.AbsRy, Axis(state.RightY)));
                events.Add((Uinput.EvAbs, Uinput.AbsZ, (int)Math.Round(state.LeftTrigger * 255)));
                events.Add((Uinput.EvAbs, Uinput.AbsRz, (int)Math.Round(state.RightTrigger * 255)));
                // The d-pad as xpad reports it: a hat, -1 to 1 each way.
                events.Add((Uinput.EvAbs, Uinput.AbsHat0X, state.Held(GamepadButtons.Left) ? -1 : state.Held(GamepadButtons.Right) ? 1 : 0));
                events.Add((Uinput.EvAbs, Uinput.AbsHat0Y, state.Held(GamepadButtons.Up) ? -1 : state.Held(GamepadButtons.Down) ? 1 : 0));
                events.Add((Uinput.EvSyn, Uinput.SynReport, 0));
                Uinput.Write(this.fd, events);
            }
        }

        // Linux's y is down positive, as the phone's is.
        static int Axis(double value) => (int)Math.Round(Math.Clamp(value, -1, 1) * 32767);

        /// <summary>
        /// Answers the kernel's force feedback: effect uploads and erases (which uinput hands to whoever made the device, and
        /// waits on), and plays and stops, which become the phone's rumble.
        /// </summary>
        void Feedback()
        {
            try
            {
                var buffer = new byte[Uinput.EventSize];
                while (!this.disposed)
                {
                    // Woken now and then without anything to read, to notice the controller being unplugged.
                    var readable = Uinput.WaitReadable(this.fd, 200);
                    while (readable && !this.disposed && Uinput.Read(this.fd, buffer) == Uinput.EventSize)
                    {
                        var type = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(16));
                        var code = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(18));
                        var value = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(20));
                        try
                        {
                            this.Handle(type, code, value);
                        }
                        catch (Exception ex)
                        {
                            this.logger.LogWarning(ex, "A controller's force feedback failed");
                        }
                    }
                }
            }
            finally
            {
                // The device and its fd go only once this thread is done with them: closed while it still polled or read,
                // the number could already be some other file's.
                this.Release();
            }
        }

        void Release()
        {
            lock (this.gate)
            {
                this.disposed = true;
                if (this.released)
                    return;
                this.released = true;
            }
            Uinput.Destroy(this.fd);
            Uinput.Close(this.fd);
        }

        void Handle(ushort type, ushort code, int value)
        {
            if (type == Uinput.EvUinput && code == Uinput.UiFfUpload)
            {
                var upload = Uinput.BeginUpload(this.fd, (uint)value);
                lock (this.effects)
                    this.effects[upload.EffectId] = (upload.Strong, upload.Weak);
                Uinput.EndUpload(this.fd, upload.Raw);
            }
            else if (type == Uinput.EvUinput && code == Uinput.UiFfErase)
            {
                var erase = Uinput.BeginErase(this.fd, (uint)value);
                lock (this.effects)
                    this.effects.Remove((short)erase.EffectId);
                Uinput.EndErase(this.fd, erase.Raw);
            }
            else if (type == Uinput.EvFf)
            {
                (ushort Strong, ushort Weak) motors = default;
                lock (this.effects)
                    this.effects.TryGetValue((short)code, out motors);
                if (value > 0)
                    this.Rumble?.Invoke(motors.Strong / 65535.0, motors.Weak / 65535.0);
                else
                    this.Rumble?.Invoke(0, 0);
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                if (this.disposed)
                    return;
                this.disposed = true;
            }
            // The rumble thread closes the device as it ends (within a poll's 200ms, unless a game's rumble handler holds
            // it up); waited on so it's normally gone by the time this returns, but never from the thread itself.
            if (Thread.CurrentThread != this.feedback)
                this.feedback.Join(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>The uinput interface, as <c>linux/uinput.h</c> and <c>linux/input.h</c> define it on a 64-bit kernel.</summary>
    static class Uinput
    {
        public const int ReadWrite = 2;
        public const int NonBlocking = 0x800;
        public const int EventSize = 24;

        public const ushort EvSyn = 0x00;
        public const ushort EvKey = 0x01;
        public const ushort EvAbs = 0x03;
        public const ushort EvFf = 0x15;
        public const ushort EvUinput = 0x0101;
        public const ushort SynReport = 0;
        public const ushort UiFfUpload = 1;
        public const ushort UiFfErase = 2;

        public const ushort BtnSouth = 0x130;
        public const ushort BtnEast = 0x131;
        public const ushort BtnNorth = 0x133;
        public const ushort BtnWest = 0x134;
        public const ushort BtnTl = 0x136;
        public const ushort BtnTr = 0x137;
        public const ushort BtnSelect = 0x13a;
        public const ushort BtnStart = 0x13b;
        public const ushort BtnMode = 0x13c;
        public const ushort BtnThumbL = 0x13d;
        public const ushort BtnThumbR = 0x13e;

        public const ushort AbsX = 0x00;
        public const ushort AbsY = 0x01;
        public const ushort AbsZ = 0x02;
        public const ushort AbsRx = 0x03;
        public const ushort AbsRy = 0x04;
        public const ushort AbsRz = 0x05;
        public const ushort AbsHat0X = 0x10;
        public const ushort AbsHat0Y = 0x11;
        const ushort FfRumble = 0x50;

        // _IO/_IOW/_IOWR('U', nr, size), the generic encoding x86_64 and arm64 share.
        const uint UiDevCreate = 0x5501;
        const uint UiDevDestroy = 0x5502;
        const uint UiDevSetup = 0x405C5503;
        const uint UiAbsSetup = 0x401C5504;
        const uint UiSetEvBit = 0x40045564;
        const uint UiSetKeyBit = 0x40045565;
        const uint UiSetAbsBit = 0x40045567;
        const uint UiSetFfBit = 0x4004556B;
        // struct uinput_ff_upload { u32 request_id; s32 retval; struct ff_effect effect, old; }: ff_effect is 48 bytes and
        // 8-aligned (its union holds a pointer), so 4 + 4 + 48 + 48 = 104 (0x68), which the ioctl numbers encode.
        const uint UiBeginFfUpload = 0xC06855C8;
        const uint UiEndFfUpload = 0x406855C9;
        const uint UiBeginFfErase = 0xC00C55CA;
        const uint UiEndFfErase = 0x400C55CB;
        const int UploadSize = 104;
        const int EraseSize = 12;

        public static int Open(string path, int flags) => open(path, flags);

        public static void Close(int fd) => close(fd);

        /// <summary>Declares an Xbox 360 controller's buttons, axes and rumble, then creates the device.</summary>
        public static void Setup(int fd, string name)
        {
            Check(ioctl(fd, UiSetEvBit, EvKey));
            Check(ioctl(fd, UiSetEvBit, EvAbs));
            Check(ioctl(fd, UiSetEvBit, EvFf));
            foreach (var key in new[] { BtnSouth, BtnEast, BtnNorth, BtnWest, BtnTl, BtnTr, BtnSelect, BtnStart, BtnMode, BtnThumbL, BtnThumbR })
                Check(ioctl(fd, UiSetKeyBit, key));
            Check(ioctl(fd, UiSetFfBit, FfRumble));
            foreach (var axis in new[] { AbsX, AbsY, AbsRx, AbsRy })
                AbsSetup(fd, axis, -32768, 32767, 16, 128);
            AbsSetup(fd, AbsZ, 0, 255, 0, 0);
            AbsSetup(fd, AbsRz, 0, 255, 0, 0);
            AbsSetup(fd, AbsHat0X, -1, 1, 0, 0);
            AbsSetup(fd, AbsHat0Y, -1, 1, 0, 0);

            // struct uinput_setup { struct input_id { u16 bustype, vendor, product, version }; char name[80]; u32 ff_effects_max; }
            var setup = new byte[92];
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(0), 0x03);    // BUS_USB
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(2), 0x045e);  // Microsoft
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(4), 0x028e);  // Xbox 360 Controller
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(6), 0x0110);
            var bytes = Encoding.ASCII.GetBytes(name);
            bytes.AsSpan(0, Math.Min(bytes.Length, 79)).CopyTo(setup.AsSpan(8));
            BinaryPrimitives.WriteUInt32LittleEndian(setup.AsSpan(88), 16);
            Check(ioctl(fd, UiDevSetup, setup));
            Check(ioctl(fd, UiDevCreate, 0));
        }

        public static void Destroy(int fd) => ioctl(fd, UiDevDestroy, 0);

        static void AbsSetup(int fd, ushort code, int min, int max, int fuzz, int flat)
        {
            // struct uinput_abs_setup { u16 code; (2 bytes padding) struct input_absinfo { s32 value, minimum, maximum, fuzz, flat, resolution; } }
            var setup = new byte[28];
            BinaryPrimitives.WriteUInt16LittleEndian(setup.AsSpan(0), code);
            BinaryPrimitives.WriteInt32LittleEndian(setup.AsSpan(8), min);
            BinaryPrimitives.WriteInt32LittleEndian(setup.AsSpan(12), max);
            BinaryPrimitives.WriteInt32LittleEndian(setup.AsSpan(16), fuzz);
            BinaryPrimitives.WriteInt32LittleEndian(setup.AsSpan(20), flat);
            Check(ioctl(fd, UiAbsSetup, setup));
        }

        /// <summary>Events as struct input_event: a timeval the kernel fills in, then type, code and value.</summary>
        public static void Write(int fd, IReadOnlyList<(ushort Type, ushort Code, int Value)> events)
        {
            var buffer = new byte[EventSize * events.Count];
            for (var i = 0; i < events.Count; i++)
            {
                var at = buffer.AsSpan(i * EventSize);
                BinaryPrimitives.WriteUInt16LittleEndian(at[16..], events[i].Type);
                BinaryPrimitives.WriteUInt16LittleEndian(at[18..], events[i].Code);
                BinaryPrimitives.WriteInt32LittleEndian(at[20..], events[i].Value);
            }
            write(fd, buffer, buffer.Length);
        }

        public static int Read(int fd, byte[] buffer) => (int)read(fd, buffer, buffer.Length);

        /// <summary>Whether there's something to read within the time; false on a timeout or an error.</summary>
        public static bool WaitReadable(int fd, int milliseconds)
        {
            // struct pollfd { int fd; short events; short revents; }
            var poll = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(poll, fd);
            BinaryPrimitives.WriteInt16LittleEndian(poll.AsSpan(4), 1); // POLLIN
            return Poll(poll, 1, milliseconds) > 0;
        }

        /// <summary>
        /// An effect a game uploads: its id, and its motors when it's a rumble (struct uinput_ff_upload, whose ff_effect starts
        /// at 8: id at 2 into it, and a rumble's strong and weak magnitudes at 16 and 18 into it).
        /// </summary>
        public static (byte[] Raw, short EffectId, ushort Strong, ushort Weak) BeginUpload(int fd, uint request)
        {
            var upload = new byte[UploadSize];
            BinaryPrimitives.WriteUInt32LittleEndian(upload, request);
            Check(ioctl(fd, UiBeginFfUpload, upload));
            var type = BinaryPrimitives.ReadUInt16LittleEndian(upload.AsSpan(8));
            var id = BinaryPrimitives.ReadInt16LittleEndian(upload.AsSpan(10));
            var rumble = type == FfRumble;
            var strong = rumble ? BinaryPrimitives.ReadUInt16LittleEndian(upload.AsSpan(24)) : (ushort)0;
            var weak = rumble ? BinaryPrimitives.ReadUInt16LittleEndian(upload.AsSpan(26)) : (ushort)0;
            BinaryPrimitives.WriteInt32LittleEndian(upload.AsSpan(4), 0); // retval: accepted
            return (upload, id, strong, weak);
        }

        public static void EndUpload(int fd, byte[] upload) => Check(ioctl(fd, UiEndFfUpload, upload));

        public static (byte[] Raw, uint EffectId) BeginErase(int fd, uint request)
        {
            var erase = new byte[EraseSize];
            BinaryPrimitives.WriteUInt32LittleEndian(erase, request);
            Check(ioctl(fd, UiBeginFfErase, erase));
            BinaryPrimitives.WriteInt32LittleEndian(erase.AsSpan(4), 0);
            return (erase, BinaryPrimitives.ReadUInt32LittleEndian(erase.AsSpan(8)));
        }

        public static void EndErase(int fd, byte[] erase) => Check(ioctl(fd, UiEndFfErase, erase));

        static void Check(int result)
        {
            if (result < 0)
                throw new IOException($"uinput: error {Marshal.GetLastPInvokeError()}");
        }

        [DllImport("libc", SetLastError = true)]
        static extern int open(string path, int flags);

        [DllImport("libc")]
        static extern int close(int fd);

        [DllImport("libc", SetLastError = true)]
        static extern int ioctl(int fd, nuint request, nint value);

        [DllImport("libc", SetLastError = true)]
        static extern int ioctl(int fd, nuint request, byte[] value);

        [DllImport("libc", SetLastError = true)]
        static extern nint write(int fd, byte[] buffer, nint count);

        [DllImport("libc", SetLastError = true)]
        static extern nint read(int fd, byte[] buffer, nint count);

        [DllImport("libc", EntryPoint = "poll", SetLastError = true)]
        static extern int Poll(byte[] fds, nuint count, int timeout);
    }
}
