using System.Runtime.InteropServices;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The text picked in the app in front, through UI Automation: the focused element (IUIAutomation::GetFocusedElement),
/// passed over when it's a password field (its IsPassword), and its TextPattern's selection
/// (IUIAutomationTextPattern::GetSelection, the first range's GetText). Nothing is copied, so the clipboard and the app are
/// left alone. Called through the vtables' slots, as NativeAOT has no built-in COM, on a thread of its own in the
/// multithreaded apartment, given <see cref="Budget"/> so an app that hangs can't hold a press up. An app without a
/// TextPattern (some older ones) has nothing picked as far as this knows. Untried on a PC.
/// </summary>
[Singleton]
sealed unsafe partial class WindowsSelectedText : ISelectedText
{
    static readonly Guid AutomationClass = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    static readonly Guid AutomationInterface = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    static readonly Guid TextPatternInterface = new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");
    static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    const int TextPattern = 10014;
    const int IsPassword = 30019;

    /// <summary>The most text read from a selection: more than a rewrite takes, so a longer one is told it's too long.</summary>
    const int MostRead = 20000;

    // Slots, counting IUnknown's three (UIAutomationClient.h).
    const int GetFocusedElement = 8;
    const int GetCurrentPropertyValue = 10;
    const int GetCurrentPatternAs = 14;
    const int GetSelection = 5;
    const int RangesLength = 3;
    const int RangesElement = 4;
    const int RangeGetText = 12;

    public bool IsSupported => true;

    public bool IsTrusted => true;

    public Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(ReadNow());
            }
            catch (Exception)
            {
                // An app that can't say: nothing picked, as far as this knows.
                done.TrySetResult(null);
            }
        })
        {
            IsBackground = true,
            Name = "Notcho selected text"
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return done.Task.WaitAsync(Budget, cancellationToken).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : null, TaskScheduler.Default);
    }

    static string? ReadNow()
    {
        ComInterop.JoinMultithreadedApartment();
        var automation = IntPtr.Zero;
        var element = IntPtr.Zero;
        var pattern = IntPtr.Zero;
        var ranges = IntPtr.Zero;
        var range = IntPtr.Zero;
        try
        {
            var classId = AutomationClass;
            var interfaceId = AutomationInterface;
            if (CoCreateInstance(&classId, IntPtr.Zero, ComInterop.ClsCtxAll, &interfaceId, &automation) < 0 || automation == IntPtr.Zero)
                return null;
            if (Call(automation, GetFocusedElement, &element) < 0 || element == IntPtr.Zero)
                return null;
            if (Current(element, IsPassword) is true)
                return null;
            var textInterface = TextPatternInterface;
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, Guid*, IntPtr*, int>)Slot(element, GetCurrentPatternAs))(element, TextPattern, &textInterface, &pattern) < 0 || pattern == IntPtr.Zero)
                return null;
            if (Call(pattern, GetSelection, &ranges) < 0 || ranges == IntPtr.Zero)
                return null;
            var count = 0;
            if (Call(ranges, RangesLength, &count) < 0 || count < 1)
                return null;
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(ranges, RangesElement))(ranges, 0, &range) < 0 || range == IntPtr.Zero)
                return null;
            var text = IntPtr.Zero;
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(range, RangeGetText))(range, MostRead, &text) < 0 || text == IntPtr.Zero)
                return null;
            try
            {
                var picked = Marshal.PtrToStringBSTR(text);
                return string.IsNullOrEmpty(picked) ? null : picked;
            }
            finally
            {
                Marshal.FreeBSTR(text);
            }
        }
        finally
        {
            Release(range);
            Release(ranges);
            Release(pattern);
            Release(element);
            Release(automation);
        }
    }

    /// <summary>A property as it is now, as .NET sees it; null for anything else.</summary>
    static object? Current(IntPtr element, int property)
    {
        var value = default(ComInterop.Variant);
        if (((delegate* unmanaged[Stdcall]<IntPtr, int, ComInterop.Variant*, int>)Slot(element, GetCurrentPropertyValue))(element, property, &value) < 0)
            return null;
        try
        {
            return value.Value;
        }
        finally
        {
            ComInterop.VariantClear(ref value);
        }
    }

    static void Release(IntPtr instance)
    {
        if (instance != IntPtr.Zero)
            Marshal.Release(instance);
    }

    static IntPtr Slot(IntPtr instance, int slot) => (*(IntPtr**)instance)[slot];

    static int Call<T>(IntPtr instance, int slot, T* result) where T : unmanaged
        => ((delegate* unmanaged[Stdcall]<IntPtr, T*, int>)Slot(instance, slot))(instance, result);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* classId, IntPtr outer, int context, Guid* interfaceId, IntPtr* instance);
}
