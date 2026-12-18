using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Notcho.Windows;

/// <summary>
/// WMI as far as Notcho uses it (a query, a method on the instances one finds, and an event query watched), over WMI's
/// own COM interfaces as source-generated COM. System.Management can't be used: it's built on the runtime's built-in COM,
/// which NativeAOT doesn't have, so every query threw there. Failures are a <see cref="COMException"/> (an
/// <see cref="UnauthorizedAccessException"/> when access is denied), as <see cref="Marshal.ThrowExceptionForHR(int)"/>
/// gives them. Calls go to the local computer, made on a thread that has COM (the UI thread, or a thread of the
/// watcher's own).
/// </summary>
static partial class Wmi
{
    static readonly Guid WbemLocatorClass = new("4590F811-1D3A-11D0-891F-00AA004B2E24");
    static readonly Guid WbemLocatorId = new("DC12A687-737F-11CF-884D-00AA004B2E24");

    const int ForwardOnly = 0x20;
    const int ReturnImmediately = 0x10;
    const int Infinite = -1;
    const int TimedOut = 0x40004;
    const int AuthnWinNt = 10;
    const int AuthzNone = 0;
    const int AuthnLevelCall = 3;
    const int ImpLevelImpersonate = 3;

    /// <summary>Runs a WQL query on a namespace (<c>root\WMI</c>) and reads the named properties of every object it finds.</summary>
    public static List<Dictionary<string, object?>> Query(string scope, string wql, params string[] properties)
    {
        var services = Connect(scope);
        try
        {
            return QueryOn(services, wql, properties);
        }
        finally
        {
            ComInterop.Release(services);
        }
    }

    /// <summary>
    /// Calls a method of a class on every instance a query finds, its in-parameters set by name (a VARIANT of the type
    /// WMI wants for each: <c>uint32</c> as <see cref="ComInterop.Variant.FromInt32"/>, <c>uint8</c> as
    /// <see cref="ComInterop.Variant.FromByte"/>).
    /// </summary>
    public static void Invoke(string scope, string className, string wql, string method, params (string Name, ComInterop.Variant Value)[] arguments)
    {
        var services = Connect(scope);
        try
        {
            Check(services.GetObject(className, 0, IntPtr.Zero, out var type, IntPtr.Zero));
            try
            {
                Check(type!.GetMethod(method, 0, out var signature, IntPtr.Zero));
                try
                {
                    foreach (var instance in QueryOn(services, wql, ["__PATH"]))
                    {
                        if (instance["__PATH"] is string path)
                            Call(services, path, method, signature, arguments);
                    }
                }
                finally
                {
                    ComInterop.Release(signature);
                }
            }
            finally
            {
                ComInterop.Release(type);
            }
        }
        finally
        {
            ComInterop.Release(services);
        }
    }

    /// <summary>
    /// Watches an event query (<c>SELECT * FROM WmiMonitorBrightnessEvent</c>) on a thread of its own, calling
    /// <paramref name="arrived"/> there for every event, until disposed. Throws, as the query would, when it can't be
    /// watched at all.
    /// </summary>
    public static IDisposable Watch(string scope, string wql, Action arrived)
    {
        var watch = new EventWatch(scope, wql, arrived);
        watch.Start();
        return watch;
    }

    static void Call(IWbemServices services, string path, string method, IWbemClassObject? signature, (string Name, ComInterop.Variant Value)[] arguments)
    {
        IWbemClassObject? parameters = null;
        try
        {
            if (signature != null)
            {
                Check(signature.SpawnInstance(0, out parameters));
                foreach (var (name, value) in arguments)
                {
                    var argument = value;
                    Check(parameters!.Put(name, 0, ref argument, 0));
                }
            }
            Check(services.ExecMethod(path, method, 0, IntPtr.Zero, parameters, IntPtr.Zero, IntPtr.Zero));
        }
        finally
        {
            ComInterop.Release(parameters);
        }
    }

    static List<Dictionary<string, object?>> QueryOn(IWbemServices services, string wql, string[] properties)
    {
        var found = new List<Dictionary<string, object?>>();
        Check(services.ExecQuery("WQL", wql, ForwardOnly | ReturnImmediately, IntPtr.Zero, out var results));
        try
        {
            while (results!.Next(Infinite, 1, out var pointer, out var returned) == 0 && returned == 1)
            {
                var item = ComInterop.Take<IWbemClassObject>(pointer);
                try
                {
                    if (item != null)
                        found.Add(Read(item, properties));
                }
                finally
                {
                    ComInterop.Release(item);
                }
            }
        }
        finally
        {
            ComInterop.Release(results);
        }
        return found;
    }

    static Dictionary<string, object?> Read(IWbemClassObject item, string[] properties)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in properties)
        {
            if (item.Get(property, 0, out var value, IntPtr.Zero, IntPtr.Zero) == 0)
            {
                values[property] = value.Value;
                ComInterop.VariantClear(ref value);
            }
        }
        return values;
    }

    /// <summary>
    /// A connection to a namespace on this computer, impersonating the caller as WMI wants (System.Management did the
    /// same): without it, WMI only identifies the caller and turns most calls away.
    /// </summary>
    static IWbemServices Connect(string scope)
    {
        var locator = ComInterop.Create<IWbemLocator>(WbemLocatorClass, WbemLocatorId);
        try
        {
            Check(locator.ConnectServer(scope, null, null, null, 0, null, IntPtr.Zero, out var pointer));
            var blanket = CoSetProxyBlanket(pointer, AuthnWinNt, AuthzNone, IntPtr.Zero, AuthnLevelCall, ImpLevelImpersonate, IntPtr.Zero, 0);
            if (blanket != 0)
            {
                Marshal.Release(pointer);
                Check(blanket);
            }
            return ComInterop.Take<IWbemServices>(pointer) ?? throw new COMException("WMI gave no namespace.");
        }
        finally
        {
            ComInterop.Release(locator);
        }
    }

    static void Check(int result)
    {
        if (result < 0)
            Marshal.ThrowExceptionForHR(result);
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoSetProxyBlanket(IntPtr proxy, int authnService, int authzService, IntPtr serverPrincipalName, int authnLevel, int impLevel, IntPtr authInfo, int capabilities);

    /// <summary>
    /// An event query read on a thread of its own, in the multithreaded apartment: the connection is made there, as a
    /// WMI proxy is only called from the apartment it was made in. Each read waits a second at most, so a stop is seen.
    /// </summary>
    sealed class EventWatch(string scope, string wql, Action arrived) : IDisposable
    {
        readonly TaskCompletionSource<Exception?> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        volatile bool stopped;

        public void Start()
        {
            var thread = new Thread(this.Run) { IsBackground = true, Name = "Notcho WMI watch" };
            thread.Start();
            if (this.started.Task.GetAwaiter().GetResult() is { } failed)
                throw failed;
        }

        public void Dispose() => this.stopped = true;

        void Run()
        {
            ComInterop.JoinMultithreadedApartment();
            IWbemServices? services = null;
            IEnumWbemClassObject? events = null;
            try
            {
                services = Connect(scope);
                Check(services.ExecNotificationQuery("WQL", wql, ForwardOnly | ReturnImmediately, IntPtr.Zero, out events));
                this.started.SetResult(null);
            }
            catch (Exception ex)
            {
                this.started.SetResult(ex);
                ComInterop.Release(events);
                ComInterop.Release(services);
                return;
            }

            try
            {
                var result = 0;
                while (!this.stopped && (result is 0 or 1 or TimedOut))
                {
                    result = events!.Next(1000, 1, out var pointer, out var returned);
                    if (returned == 1)
                    {
                        ComInterop.Release(ComInterop.Take<IWbemClassObject>(pointer));
                        arrived();
                    }
                }
            }
            catch (Exception)
            {
                // The watch ends with what it was watching (WMI restarted, the computer going to sleep).
            }
            finally
            {
                ComInterop.Release(events);
                ComInterop.Release(services);
            }
        }
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("DC12A687-737F-11CF-884D-00AA004B2E24")]
    internal partial interface IWbemLocator
    {
        /// <summary>The namespace's services, as a pointer this side owns, so its proxy can be given a security blanket first.</summary>
        [PreserveSig]
        int ConnectServer(
            [MarshalAs(UnmanagedType.BStr)] string networkResource,
            [MarshalAs(UnmanagedType.BStr)] string? user,
            [MarshalAs(UnmanagedType.BStr)] string? password,
            [MarshalAs(UnmanagedType.BStr)] string? locale,
            int securityFlags,
            [MarshalAs(UnmanagedType.BStr)] string? authority,
            IntPtr context,
            out IntPtr services);
    }

    /// <summary>IWbemServices in its vtable order; only the methods Notcho calls are typed, the rest keep their slot.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("9556DC99-828C-11CF-A37E-00AA003240C7")]
    internal partial interface IWbemServices
    {
        [PreserveSig] int OpenNamespace();
        [PreserveSig] int CancelAsyncCall();
        [PreserveSig] int QueryObjectSink();

        [PreserveSig]
        int GetObject(
            [MarshalAs(UnmanagedType.BStr)] string path,
            int flags,
            IntPtr context,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWbemClassObject>))] out IWbemClassObject? result,
            IntPtr callResult);

        [PreserveSig] int GetObjectAsync();
        [PreserveSig] int PutClass();
        [PreserveSig] int PutClassAsync();
        [PreserveSig] int DeleteClass();
        [PreserveSig] int DeleteClassAsync();
        [PreserveSig] int CreateClassEnum();
        [PreserveSig] int CreateClassEnumAsync();
        [PreserveSig] int PutInstance();
        [PreserveSig] int PutInstanceAsync();
        [PreserveSig] int DeleteInstance();
        [PreserveSig] int DeleteInstanceAsync();
        [PreserveSig] int CreateInstanceEnum();
        [PreserveSig] int CreateInstanceEnumAsync();

        [PreserveSig]
        int ExecQuery(
            [MarshalAs(UnmanagedType.BStr)] string language,
            [MarshalAs(UnmanagedType.BStr)] string query,
            int flags,
            IntPtr context,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IEnumWbemClassObject>))] out IEnumWbemClassObject? results);

        [PreserveSig] int ExecQueryAsync();

        [PreserveSig]
        int ExecNotificationQuery(
            [MarshalAs(UnmanagedType.BStr)] string language,
            [MarshalAs(UnmanagedType.BStr)] string query,
            int flags,
            IntPtr context,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IEnumWbemClassObject>))] out IEnumWbemClassObject? results);

        [PreserveSig] int ExecNotificationQueryAsync();

        [PreserveSig]
        int ExecMethod(
            [MarshalAs(UnmanagedType.BStr)] string objectPath,
            [MarshalAs(UnmanagedType.BStr)] string method,
            int flags,
            IntPtr context,
            IWbemClassObject? inParameters,
            IntPtr outParameters,
            IntPtr callResult);
    }

    [GeneratedComInterface]
    [Guid("027947E1-D731-11CE-A357-000000000001")]
    internal partial interface IEnumWbemClassObject
    {
        [PreserveSig] int Reset();

        /// <summary>The next object, as a pointer this side owns; <paramref name="returned"/> says whether there was one.</summary>
        [PreserveSig]
        int Next(int timeout, uint count, out IntPtr item, out uint returned);
    }

    /// <summary>IWbemClassObject in its vtable order, as far as <see cref="GetMethod"/>; the slots not called are bare.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("DC12A681-737F-11CF-884D-00AA004B2E24")]
    internal partial interface IWbemClassObject
    {
        [PreserveSig] int GetQualifierSet();

        [PreserveSig]
        int Get(string name, int flags, out ComInterop.Variant value, IntPtr type, IntPtr flavor);

        [PreserveSig]
        int Put(string name, int flags, ref ComInterop.Variant value, int type);

        [PreserveSig] int Delete();
        [PreserveSig] int GetNames();
        [PreserveSig] int BeginEnumeration();
        [PreserveSig] int Next();
        [PreserveSig] int EndEnumeration();
        [PreserveSig] int GetPropertyQualifierSet();
        [PreserveSig] int Clone();
        [PreserveSig] int GetObjectText();
        [PreserveSig] int SpawnDerivedClass();

        [PreserveSig]
        int SpawnInstance(int flags, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWbemClassObject>))] out IWbemClassObject? instance);

        [PreserveSig] int CompareTo();
        [PreserveSig] int GetPropertyOrigin();
        [PreserveSig] int InheritsFrom();

        [PreserveSig]
        int GetMethod(
            string name,
            int flags,
            [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IWbemClassObject>))] out IWbemClassObject? inSignature,
            IntPtr outSignature);
    }
}
