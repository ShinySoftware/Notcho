using Shiny;
using Notcho.Platform;
using Clipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using DataPackage = global::Windows.ApplicationModel.DataTransfer.DataPackage;
using ClipboardContentOptions = global::Windows.ApplicationModel.DataTransfer.ClipboardContentOptions;
using StandardDataFormats = global::Windows.ApplicationModel.DataTransfer.StandardDataFormats;

namespace Notcho.Windows;

/// <summary>The Windows clipboard, which says when it changes.</summary>
[Singleton]
sealed class WindowsClipboardWatcher(IDispatcher dispatcher) : IClipboardWatcher
{
    /// <summary>
    /// Formats a copy carries to keep itself out of clipboard managers and history: what password
    /// managers set. Files copied in Explorer are left to the file tray.
    /// </summary>
    static readonly string[] Skipped =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
        StandardDataFormats.StorageItems
    ];

    bool started;

    public event EventHandler<string>? TextCopied;

    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        // Raised on the thread that subscribed: this is called from the UI thread at startup.
        Clipboard.ContentChanged += (_, _) => _ = this.ReadAsync();
    }

    async Task ReadAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text) || content.AvailableFormats.Any(f => Skipped.Contains(f)))
                return;

            var text = await content.GetTextAsync();
            if (!String.IsNullOrEmpty(text))
                dispatcher.Dispatch(() => this.TextCopied?.Invoke(this, text));
        }
        catch (Exception)
        {
            // Another app holds the clipboard open; the copy is missed, which is no worse than not watching.
        }
    }

    public void SetText(string text, bool concealed = false)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            if (concealed)
            {
                // Kept out of other clipboard managers (and this one) by the format, and out of Win+V's
                // history and cloud sync by the options.
                package.SetData(Skipped[0], "");
                Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
            }
            else
            {
                Clipboard.SetContent(package);
            }
            Clipboard.Flush();
        }
        catch (Exception)
        {
            // Held open by another app for the moment.
        }
    }
}
