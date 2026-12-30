using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Notcho.Windows;

/// <summary>
/// The open-source Virtual Display Driver (VirtualDrivers/Virtual-Display-Driver, MIT, signed through SignPath), which
/// Notcho's virtual displays on Windows are outputs of: where its files are, whether it's installed and set up for
/// Notcho, and installing it. Windows can't add a monitor without an indirect display driver, and installing one needs
/// administrator rights, so <see cref="InstallAsync"/> starts Notcho's own exe again, elevated (one UAC prompt), with
/// <see cref="SetupArgument"/>; <see cref="RunIfAsked"/>, first thing in the app's constructor, does the install in that
/// process and exits before any of the app is made.
/// </summary>
/// <remarks>
/// <para>
/// The release workflow puts a pinned, checksummed copy of the driver's x64 or ARM64 package (<c>MttVDD.inf</c>,
/// <c>.cat</c>, <c>.dll</c> and its <c>vdd_settings.xml</c>) in <see cref="FolderName"/> beside the exe. Installing
/// does what <c>devcon install MttVDD.inf Root\MttVDD</c> does, through SetupAPI: makes the root device node with the
/// driver's hardware id (once), then <c>UpdateDriverForPlugAndPlayDevices</c> stages the package in the driver store and
/// installs it on the node, which (re)starts the driver.
/// </para>
/// <para>
/// The driver reads its settings only as it starts (its pipe's <c>SETDISPLAYCOUNT</c> and <c>RELOAD_DRIVER</c> don't read
/// them again, as of 26.12.3), and every output it has offers every size in them. So it's set up once, before it starts,
/// with <see cref="Outputs"/> outputs and the Display tab's sizes at 60 Hz, and from then on a virtual display is one of
/// its outputs put on the desktop or taken off it, at a size, through Windows' own display settings: no administrator
/// rights, and no other virtual display blinks. Those settings replace whatever the driver had.
/// </para>
/// </remarks>
static class WindowsVirtualDisplayDriver
{
    /// <summary>What the elevated start is given, followed by the file to write a failure's reason to.</summary>
    public const string SetupArgument = "--notcho-virtual-display-setup";

    /// <summary>The folder beside the exe that the driver's package is in.</summary>
    public const string FolderName = "VirtualDisplayDriver";

    /// <summary>The root device's hardware id, from the driver's .inf.</summary>
    public const string HardwareId = @"Root\MttVDD";

    /// <summary>The adapter's name, from the driver's .inf: how its outputs are told apart from the graphics card's.</summary>
    public const string AdapterName = "Virtual Display Driver";

    /// <summary>How many outputs it's set up with: as many virtual displays as there can be.</summary>
    public const int Outputs = 4;

    /// <summary>The refresh rate each size is offered at.</summary>
    public const int RefreshRate = 60;

    /// <summary>The sizes it's set up to offer: the Display tab's (<c>VirtualDisplayPlan.Sizes</c>, which a head can't see).</summary>
    public static readonly (int Width, int Height)[] Sizes = [(1280, 720), (1920, 1080), (2560, 1440), (3840, 2160)];

    const string RegistryKey = @"SOFTWARE\MikeTheTech\VirtualDisplayDriver";
    const string DefaultSettingsFolder = @"C:\VirtualDisplayDriver";
    const string SettingsFile = "vdd_settings.xml";
    const string InfFile = "MttVDD.inf";

    /// <summary>The driver's package beside the exe; null when this build doesn't have it (a developer's build).</summary>
    public static string? Inf
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, FolderName, InfFile);
            return File.Exists(path) ? path : null;
        }
    }

    /// <summary>Where the driver reads its settings: its registry override, or its own default.</summary>
    public static string SettingsFolder()
    {
        using var key = Registry.LocalMachine.OpenSubKey(RegistryKey);
        return key?.GetValue("VDDPATH") is string path && !String.IsNullOrWhiteSpace(path) ? path : DefaultSettingsFolder;
    }

    /// <summary>The driver's settings have as many outputs and every size Notcho needs (what <see cref="WriteSettings"/> writes).</summary>
    public static bool IsSetUp()
    {
        try
        {
            var path = Path.Combine(SettingsFolder(), SettingsFile);
            if (!File.Exists(path))
                return false;
            var root = XDocument.Load(path).Root;
            var count = int.TryParse(root?.Element("monitors")?.Element("count")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var offered = root?.Element("resolutions")?.Elements("resolution")
                .Select(r => (Width: (string?)r.Element("width"), Height: (string?)r.Element("height")))
                .ToHashSet() ?? [];
            var all = Sizes.All(s => offered.Contains((s.Width.ToString(CultureInfo.InvariantCulture), s.Height.ToString(CultureInfo.InvariantCulture))));
            return count >= Outputs && all;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Installs and sets up the driver in an elevated copy of Notcho. Cancelled when the person turns down the UAC
    /// prompt; throws with the reason when the install fails.
    /// </summary>
    /// <param name="failed">What to say for a failure with no reason of its own, by its exit code.</param>
    /// <param name="untrusted">What to say when Windows wouldn't trust the driver's signature (<see cref="UntrustedSignature"/>).</param>
    public static async Task InstallAsync(Func<int, string> failed, string untrusted)
    {
        var result = Path.Combine(Path.GetTempPath(), $"notcho-vdd-{Guid.NewGuid():N}.txt");
        var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("Notcho's exe wasn't found."))
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        info.ArgumentList.Add(SetupArgument);
        info.ArgumentList.Add(result);

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            throw new OperationCanceledException();
        }
        if (process == null)
            throw new InvalidOperationException(failed(-1));

        using (process)
        {
            await process.WaitForExitAsync();
            if (process.ExitCode == 0)
                return;
            if (process.ExitCode == UntrustedSignature)
            {
                File.Delete(result);
                throw new InvalidOperationException(untrusted);
            }
            var reason = File.Exists(result) ? await File.ReadAllTextAsync(result) : null;
            File.Delete(result);
            throw new InvalidOperationException(String.IsNullOrWhiteSpace(reason)
                ? failed(process.ExitCode)
                : reason);
        }
    }

    /// <summary>
    /// In the elevated copy <see cref="InstallAsync"/> started: installs the driver and exits with 0, or with a code and
    /// the reason written to the file it was given. Any other start returns at once and the app carries on.
    /// </summary>
    public static void RunIfAsked()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Length != 3 || args[1] != SetupArgument)
            return;
        Environment.Exit(Install(args[2]));
    }

    static int Install(string resultPath)
    {
        try
        {
            var inf = Inf ?? throw new FileNotFoundException("The driver's package isn't beside Notcho.", Path.Combine(AppContext.BaseDirectory, FolderName, InfFile));
            // Before the driver starts, so it starts with Notcho's outputs and sizes.
            WriteSettings(Path.Combine(Path.GetDirectoryName(inf)!, SettingsFile), SettingsFolder());
            var made = MakeDeviceIfMissing(inf);
            if (!UpdateDriverForPlugAndPlayDevices(IntPtr.Zero, HardwareId, inf, InstallFlagForce, out _))
            {
                var code = Marshal.GetLastWin32Error();
                // A device node with no driver would be a broken device in Device Manager.
                if (made)
                    RemoveDevices();
                // The driver store turned the package down for its signature: said as such by the app, in its words.
                if (code == UntrustedSignature || code == UntrustedSignatureShort)
                    return UntrustedSignature;
                throw new Win32Exception(code);
            }
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(resultPath, ex.Message);
            }
            catch
            {
                // The exit code is all there is then.
            }
            return ex.HResult != 0 ? ex.HResult : 1;
        }
    }

    /// <summary>
    /// The driver's own settings file with Notcho's outputs and sizes in it, at 60 Hz only (the driver offers every
    /// rate it lists with every size), written where the driver reads it.
    /// </summary>
    static void WriteSettings(string bundled, string folder)
    {
        var document = XDocument.Load(bundled);
        var root = document.Root ?? throw new InvalidDataException("The driver's settings are empty.");

        var monitors = root.Element("monitors") ?? new XElement("monitors");
        if (monitors.Parent == null)
            root.AddFirst(monitors);
        monitors.SetElementValue("count", Outputs.ToString(CultureInfo.InvariantCulture));

        var global = root.Element("global");
        if (global != null)
            global.ReplaceNodes(new XElement("g_refresh_rate", RefreshRate));

        var resolutions = root.Element("resolutions") ?? new XElement("resolutions");
        if (resolutions.Parent == null)
            monitors.AddAfterSelf(resolutions);
        resolutions.ReplaceNodes(Sizes.Select(s => new XElement("resolution",
            new XElement("width", s.Width),
            new XElement("height", s.Height),
            new XElement("refresh_rate", RefreshRate))));

        Directory.CreateDirectory(folder);
        document.Save(Path.Combine(folder, SettingsFile));
    }

    /// <summary>Makes the root device node the driver installs on, unless one is there already. True when it made one.</summary>
    static bool MakeDeviceIfMissing(string inf)
    {
        if (DeviceExists())
            return false;

        var className = new char[MaxClassName];
        if (!SetupDiGetINFClass(inf, out var classId, className, className.Length, out _))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var set = SetupDiCreateDeviceInfoList(ref classId, IntPtr.Zero);
        if (set == InvalidHandle)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var device = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
            var name = new string(className).TrimEnd('\0');
            if (!SetupDiCreateDeviceInfo(set, name, ref classId, null, IntPtr.Zero, GenerateId, ref device))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            // REG_MULTI_SZ: the id, then an empty string to end the list.
            var ids = System.Text.Encoding.Unicode.GetBytes(HardwareId + "\0\0");
            if (!SetupDiSetDeviceRegistryProperty(set, ref device, PropertyHardwareId, ids, (uint)ids.Length))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!SetupDiCallClassInstaller(RegisterDevice, set, ref device))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return true;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    static bool DeviceExists() => Devices((_, _) => { }) > 0;

    static void RemoveDevices() => Devices((set, device) => SetupDiCallClassInstaller(Remove, set, ref device));

    /// <summary>Calls <paramref name="each"/> for every device with the driver's hardware id; returns how many there were.</summary>
    static int Devices(Action<IntPtr, DeviceInfoData> each)
    {
        var set = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, AllClasses);
        if (set == InvalidHandle)
            return 0;
        var found = 0;
        try
        {
            var buffer = new byte[2048];
            var device = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref device); i++)
            {
                if (SetupDiGetDeviceRegistryProperty(set, ref device, PropertyHardwareId, out _, buffer, (uint)buffer.Length, out var size)
                    && System.Text.Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(size, (uint)buffer.Length))
                        .Split('\0')
                        .Any(id => String.Equals(id, HardwareId, StringComparison.OrdinalIgnoreCase)))
                {
                    found++;
                    each(set, device);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return found;
    }

    const int ErrorCancelled = 1223;

    /// <summary>
    /// CERT_E_UNTRUSTEDROOT, the elevated copy's exit code when Windows wouldn't trust the driver's signature: Windows on
    /// ARM takes only drivers Microsoft has signed (the driver's makers sign it through SignPath), and a Windows with its
    /// code integrity policy may refuse it too.
    /// </summary>
    public const int UntrustedSignature = unchecked((int)0x800B0109);

    /// <summary>The same, as <c>UpdateDriverForPlugAndPlayDevices</c> leaves it in the last error: only its low bits.</summary>
    const int UntrustedSignatureShort = 0x109;
    const int MaxClassName = 32;
    const uint GenerateId = 0x1;
    const uint AllClasses = 0x4;
    const uint PropertyHardwareId = 0x1;
    const uint RegisterDevice = 0x19;
    const uint Remove = 0x5;
    const uint InstallFlagForce = 0x1;
    static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>SP_DEVINFO_DATA.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetINFClassW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiGetINFClass(string infName, out Guid classGuid, [Out] char[] className, int classNameSize, out int requiredSize);

    [DllImport("setupapi.dll", SetLastError = true)]
    static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid classGuid, IntPtr window);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiCreateDeviceInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiCreateDeviceInfo(IntPtr set, string name, ref Guid classGuid, string? description, IntPtr window, uint flags, ref DeviceInfoData device);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiSetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiSetDeviceRegistryProperty(IntPtr set, ref DeviceInfoData device, uint property, byte[] buffer, uint size);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref DeviceInfoData device, uint property, out uint type, byte[] buffer, uint size, out uint required);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiCallClassInstaller(uint function, IntPtr set, ref DeviceInfoData device);

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr window, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref DeviceInfoData device);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("newdev.dll", EntryPoint = "UpdateDriverForPlugAndPlayDevicesW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr window, string hardwareId, string infPath, uint flags, [MarshalAs(UnmanagedType.Bool)] out bool rebootRequired);
}
