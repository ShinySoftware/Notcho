using System.Runtime.InteropServices;
using Shiny;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Dictated text into the app in front: pasted (the clipboard written with the format clipboard managers and Windows'
/// own history skip, Ctrl+V sent, and the text that was there put back) or typed through <see cref="IRemoteInput"/>.
/// </summary>
[Singleton]
sealed class WindowsTextInserter : ITextInserter
{
    const uint CF_UNICODETEXT = 13;
    const uint GMEM_MOVEABLE = 0x0002;
    static readonly TimeSpan PasteSettle = TimeSpan.FromMilliseconds(500);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll")]
    static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("user32.dll")]
    static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll")]
    static extern bool GlobalUnlock(IntPtr memory);

    static readonly uint ExcludeFromMonitors = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    static readonly uint ExcludeFromHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    readonly IRemoteInput input;

    public WindowsTextInserter(IRemoteInput input) => this.input = input;

    public bool IsTrusted => true;

    public async Task<InsertResult> InsertAsync(string text, InsertMethod method, bool restoreClipboard)
    {
        if (method == InsertMethod.Type)
        {
            await Task.Run(() => this.input.Text(text)).ConfigureAwait(true);
            return InsertResult.Inserted;
        }

        var saved = restoreClipboard ? ReadText() : null;
        if (!Write(text, transient: true))
            return InsertResult.LeftOnClipboard;
        var written = GetClipboardSequenceNumber();

        this.input.Key(InputKeys.Find("KeyV")!, new[] { InputModifiers.Control });
        await Task.Delay(PasteSettle).ConfigureAwait(true);

        if (saved != null && GetClipboardSequenceNumber() == written)
            Write(saved, transient: false);
        return InsertResult.Inserted;
    }

    public void Copy(string text) => Write(text, transient: false);

    [DllImport("user32.dll")]
    static extern bool MessageBeep(uint type);

    /// <summary>The system's Asterisk sound to start, its default beep when the text has gone in.</summary>
    public void PlayCue(bool start) => MessageBeep(start ? 0x40u : 0x0u);

    static string? ReadText()
    {
        if (!OpenClipboard(IntPtr.Zero))
            return null;
        try
        {
            var handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
                return null;
            var pointer = GlobalLock(handle);
            try
            {
                return pointer == IntPtr.Zero ? null : Marshal.PtrToStringUni(pointer);
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>Puts text on the clipboard; transient, it also says to keep it out of clipboard managers and history.</summary>
    static bool Write(string text, bool transient)
    {
        if (!OpenClipboard(IntPtr.Zero))
            return false;
        try
        {
            EmptyClipboard();
            SetClipboardData(CF_UNICODETEXT, Global(text + "\0"));
            if (transient)
            {
                SetClipboardData(ExcludeFromMonitors, Global("\0"));
                // A DWORD 0: not in Windows' clipboard history (Win+V).
                var none = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)4);
                var pointer = GlobalLock(none);
                Marshal.WriteInt32(pointer, 0);
                GlobalUnlock(none);
                SetClipboardData(ExcludeFromHistory, none);
            }
            return true;
        }
        finally
        {
            CloseClipboard();
        }
    }

    static IntPtr Global(string text)
    {
        var bytes = (text.Length) * 2;
        var memory = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
        var pointer = GlobalLock(memory);
        Marshal.Copy(text.ToCharArray(), 0, pointer, text.Length);
        GlobalUnlock(memory);
        return memory;
    }
}
