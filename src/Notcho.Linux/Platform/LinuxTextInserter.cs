using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Dictated text into the app in front: pasted (put on the clipboard, Ctrl+V pressed, and the text that was there put
/// back) or typed key by key. Keys go through XTest on X11 (<see cref="X11Typing"/>) and the desktop portal's RemoteDesktop
/// under Wayland (<see cref="PortalTyping"/>, the desktop's dialog the first time). Where the keys can't be pressed (the
/// dialog turned down, or no way at all) the text is left on the clipboard. Like the global key, registered by MauiProgram
/// only where <see cref="Detect"/> finds a way.
/// </summary>
/// <remarks>
/// The clipboard is GTK's, so it's written on the main thread. Linux has no marker clipboard managers agree to skip, so
/// it's only kept out of Notcho's own Clipboard tab (written as a secret is, <see cref="IClipboardWatcher.SetText"/>).
/// Only text is put back, as on Windows; a picture or files that were on the clipboard aren't.
/// </remarks>
sealed class LinuxTextInserter : ITextInserter
{
    /// <summary>How long the app in front is given to read the clipboard before what was there goes back.</summary>
    static readonly TimeSpan PasteSettle = TimeSpan.FromMilliseconds(500);

    readonly IClipboardWatcher clipboard;
    readonly ILogger logger;
    readonly PortalTyping? portal;

    public LinuxTextInserter(LinuxInputBackend backend, uint portalVersion, IClipboardWatcher clipboard, ILogger<LinuxTextInserter> logger)
    {
        this.clipboard = clipboard;
        this.logger = logger;
        this.portal = backend == LinuxInputBackend.Portal ? new PortalTyping(logger, portalVersion) : null;
    }

    /// <summary>
    /// The way this session can press keys in other apps, and the RemoteDesktop portal's version under Wayland (0 on X11):
    /// X11 with XTest, or a desktop portal with RemoteDesktop; <see cref="LinuxInputBackend.None"/> otherwise.
    /// </summary>
    public static (LinuxInputBackend Backend, uint PortalVersion) Detect()
    {
        var kind = LinuxKeys.Backend(
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
            Environment.GetEnvironmentVariable("DISPLAY"));
        if (kind == LinuxInputBackend.X11)
            return (Xlib.HasTest() ? LinuxInputBackend.X11 : LinuxInputBackend.None, 0);
        var version = kind == LinuxInputBackend.Portal ? InputPortal.Version(InputPortal.RemoteDesktop) : null;
        return version is { } v ? (LinuxInputBackend.Portal, v) : (LinuxInputBackend.None, 0);
    }

    /// <summary>
    /// X11 needs nothing allowed; under Wayland the desktop asks in its own dialog the first time text goes in, so there's
    /// nothing to allow beforehand either.
    /// </summary>
    public bool IsTrusted => true;

    public async Task<InsertResult> InsertAsync(string text, InsertMethod method, bool restoreClipboard)
    {
        if (method == InsertMethod.Type && await this.TypeAsync(text).ConfigureAwait(true))
            return InsertResult.Inserted;

        var saved = restoreClipboard ? await ReadTextAsync().ConfigureAwait(true) : null;
        this.clipboard.SetText(text, concealed: true);
        if (!await this.PasteAsync().ConfigureAwait(true))
            return InsertResult.LeftOnClipboard;
        await Task.Delay(PasteSettle).ConfigureAwait(true);

        // Put back only if nothing else has gone on the clipboard since.
        if (saved != null && await ReadTextAsync().ConfigureAwait(true) == text)
            this.clipboard.SetText(saved, concealed: true);
        return InsertResult.Inserted;
    }

    public void Copy(string text) => this.clipboard.SetText(text);

    /// <summary>Typed key by key; false when it couldn't be (a character on no key of the layout), and it's pasted instead.</summary>
    async Task<bool> TypeAsync(string text)
    {
        // The desktop types only what's on a key of the layout, and drops the rest without saying so: pasted instead.
        if (this.portal != null && X11Typing.OnLayout(text) == false)
        {
            this.logger.LogInformation("Dictation pasted rather than typed: a character isn't on any key of this layout");
            return false;
        }
        if (this.portal != null)
            return await this.portal.TypeAsync(text).ConfigureAwait(true);
        var typed = await Task.Run(() => X11Typing.Type(text)).ConfigureAwait(true);
        if (!typed)
            this.logger.LogInformation("Dictation pasted rather than typed: a character isn't on any key of this layout");
        return typed;
    }

    Task<bool> PasteAsync() => this.portal != null
        ? this.portal.PasteAsync()
        : Task.Run(X11Typing.Paste);

    /// <summary>The clipboard's text now, or null when it has none (a picture, files) or its owner doesn't answer.</summary>
    static async Task<string?> ReadTextAsync()
    {
        if (Gdk.Display.GetDefault() is not { } display)
            return null;
        try
        {
            return await display.GetClipboard().ReadTextAsync().ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Not text, or the app that copied it has gone.
            return null;
        }
    }
}
