using System.Runtime.InteropServices;
using AppKit;
using Foundation;
using Shiny;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Dictated text into the app in front: pasted (the pasteboard written as transient, so clipboard managers skip it,
/// ⌘V posted, and what was there put back) or typed through <see cref="IRemoteInput"/>. Where macOS's Secure Keyboard
/// Entry is on (a password field, a terminal that asks for it) no app can type, so the text is left on the pasteboard.
/// </summary>
[Singleton]
sealed class MacTextInserter : ITextInserter
{
    const string TransientType = "org.nspasteboard.TransientType";
    /// <summary>How long the app in front is given to read the pasteboard before what was there goes back.</summary>
    static readonly TimeSpan PasteSettle = TimeSpan.FromMilliseconds(500);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool IsSecureEventInputEnabled();

    readonly IRemoteInput input;

    public MacTextInserter(IRemoteInput input) => this.input = input;

    public bool IsTrusted => this.input.IsTrusted;

    public async Task<InsertResult> InsertAsync(string text, InsertMethod method, bool restoreClipboard)
    {
        if (!this.input.IsTrusted || IsSecureEventInputEnabled())
        {
            this.Copy(text);
            return InsertResult.LeftOnClipboard;
        }

        if (method == InsertMethod.Type)
        {
            await Task.Run(() => this.input.Text(text)).ConfigureAwait(true);
            return InsertResult.Inserted;
        }

        var board = NSPasteboard.GeneralPasteboard;
        var saved = restoreClipboard ? Save(board) : null;
        board.ClearContents();
        board.DeclareTypes([NSPasteboardType.String.GetConstant()!, TransientType], null);
        board.SetStringForType(text, NSPasteboardType.String.GetConstant()!);
        board.SetStringForType("", TransientType);
        var written = board.ChangeCount;

        this.input.Key(InputKeys.Find("KeyV")!, [InputModifiers.Meta]);
        await Task.Delay(PasteSettle).ConfigureAwait(true);

        // Put back only if nothing else has written to the pasteboard since.
        if (saved != null && board.ChangeCount == written)
            Restore(board, saved);
        // The copies made in Save hold every type of every item (an image's TIFF can be large).
        foreach (var data in (saved ?? []).SelectMany(types => types.Values))
            data.Dispose();
        return InsertResult.Inserted;
    }

    public void Copy(string text)
    {
        var board = NSPasteboard.GeneralPasteboard;
        board.ClearContents();
        board.SetStringForType(text, NSPasteboardType.String.GetConstant()!);
    }

    public void PlayCue(bool start) => NSSound.FromName(start ? "Tink" : "Pop")?.Play();

    /// <summary>Every item on the pasteboard, every type of each.</summary>
    static List<Dictionary<string, NSData>> Save(NSPasteboard board)
        => (board.PasteboardItems ?? [])
            .Select(item => item.Types.Select(type => (Type: type, Data: item.GetDataForType(type))).Where(t => t.Data != null).ToDictionary(t => t.Type, t => t.Data!))
            .Where(item => item.Count > 0)
            .ToList();

    static void Restore(NSPasteboard board, List<Dictionary<string, NSData>> saved)
    {
        board.ClearContents();
        if (saved.Count == 0)
            return;
        using var marker = new NSData();
        var items = saved.Select(types =>
        {
            var item = new NSPasteboardItem();
            foreach (var (type, data) in types)
                item.SetDataForType(data, type);
            // Transient: what goes back isn't a new copy, so the clipboard history (and its share
            // peers) and other clipboard managers don't take it as one.
            item.SetDataForType(marker, TransientType);
            return item;
        }).ToArray();
        board.WriteObjects(items);
        foreach (var item in items)
            item.Dispose();
    }
}
